using SmartLab.BLL.Interfaces.Notifications;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.ClassSetupDTO;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.Interfaces.Academic;
using SmartLab.BLL.Interfaces.AuditLogs;
using SmartLab.BLL.Interfaces.Borrowing;
using SmartLab.BLL.Mappings.Academic;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Academic;

public class ClassService : IClassService
{
    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly IBorrowNotifier _borrowNotifier;
    private readonly INotificationSender _notifications;
    private readonly IAuditLogger _auditLogger;

    public ClassService(
        IUnitOfWork uow, ICurrentUserService currentUser, IBorrowNotifier borrowNotifier, INotificationSender notifications,
        IAuditLogger auditLogger)
    {
        _uow = uow;
        _currentUser = currentUser;
        _borrowNotifier = borrowNotifier;
        _notifications = notifications;
        _auditLogger = auditLogger;
    }

    private IQueryable<Class> QueryWithIncludes(bool tracking = false)
    {
        var repo = _uow.Repository<Class>();
        var q = tracking ? repo.Query() : repo.QueryNoTracking();
        return q
            .Include(c => c.Course)
            .Include(c => c.Semester)
            .Include(c => c.Instructor).ThenInclude(i => i!.User)
            .Include(c => c.ClassStudents)
            .AsSplitQuery();
    }

    public async Task<ClassResponse> CreateAsync(CreateClassRequest request, CancellationToken ct = default)
    {
        var course = await _uow.Repository<Course>().QueryNoTracking()
            .Where(c => c.CourseId == request.CourseId)
            .Select(c => new { c.CourseCode, c.IsActive })
            .FirstOrDefaultAsync(ct);
        if (course == null)
            throw new NotFoundException("Môn học", request.CourseId);
        if (!course.IsActive)
            throw new BadRequestException("Môn học đang tạm khóa, không thể mở lớp mới.");
        var courseCode = course.CourseCode;

        var semester = await _uow.Repository<Semester>().QueryNoTracking()
            .Where(s => s.SemesterId == request.SemesterId)
            .Select(s => new { s.SemesterCode, s.StartDate, s.EndDate, s.IsActive })
            .FirstOrDefaultAsync(ct);
        if (semester == null)
            throw new NotFoundException("Kỳ học", request.SemesterId);
        if (!semester.IsActive)
            throw new BadRequestException($"Học kỳ {semester.SemesterCode} đang bị khóa, không thể mở lớp mới.");

        var todayVn = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));
        if (semester.EndDate < todayVn)
            throw new BadRequestException($"Học kỳ {semester.SemesterCode} đã kết thúc, không thể mở lớp mới.");

        var openBeforeDays = Math.Max(0, await SmartLab.BLL.Services.Settings.SystemSettingValues.GetIntAsync(
            _uow, SystemSettingKeys.ClassOpenDaysBeforeSemesterStart, ct) ?? 7);
        var earliestOpenDate = semester.StartDate.AddDays(-openBeforeDays);
        if (todayVn < earliestOpenDate)
        {
            var msg = openBeforeDays == 0
                ? $"Học kỳ {semester.SemesterCode} chưa bắt đầu, chỉ được mở lớp từ ngày {earliestOpenDate:dd/MM/yyyy}."
                : $"Chỉ được mở lớp trong vòng {openBeforeDays} ngày trước khi học kỳ {semester.SemesterCode} bắt đầu (từ {earliestOpenDate:dd/MM/yyyy}).";
            throw new BadRequestException(msg);
        }

        var semesterCode = semester.SemesterCode;

        var classCode = request.ClassCode?.Trim() ?? string.Empty;
        if (classCode.Length == 0)
            classCode = await NextClassCodeAsync(request.SemesterId, courseCode, semesterCode, ct);
        else
            EnsureCodeMatchesCourse(classCode, courseCode);

        if (request.InstructorId.HasValue)
        {
            var instructorExists = await _uow.Repository<InstructorProfile>().QueryNoTracking()
                .AnyAsync(i => i.InstructorProfileId == request.InstructorId.Value, ct);
            if (!instructorExists)
                throw new NotFoundException("Giảng viên", request.InstructorId.Value);
        }

        var duplicate = await _uow.Repository<Class>().QueryNoTracking()
            .AnyAsync(c => c.SemesterId == request.SemesterId
                        && c.ClassCode.ToUpper() == classCode.ToUpper(), ct);
        if (duplicate)
            throw new ConflictException($"Mã lớp '{classCode}' đã tồn tại trong kỳ học này.");

        int maxStudents;
        if (request.MaxStudents.HasValue)
        {
            maxStudents = request.MaxStudents.Value;
            await ClassSizeRules.EnsureWithinLimitAsync(_uow, maxStudents, ct);
        }
        else
        {
            maxStudents = await ClassSizeRules.GetDefaultMaxStudentsAsync(_uow, ct);
        }

        var entity = new Class
        {
            ClassCode = classCode,
            CourseId = request.CourseId,
            SemesterId = request.SemesterId,
            InstructorId = request.InstructorId,
            MaxStudents = maxStudents,
            CreatedAt = DateTime.UtcNow,
        };

        await _uow.Repository<Class>().AddAsync(entity, ct);
        await _auditLogger.AddAsync(AuditActions.CreateClass, nameof(Class), entity.ClassId.ToString(),
            newValue: new { entity.ClassCode, CourseCode = courseCode, SemesterCode = semesterCode, entity.MaxStudents }, ct: ct);
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException($"Mã lớp '{classCode}' đã tồn tại trong kỳ học này.");
        }

        await ClassLecturerNotice.SendAsync(_uow, _notifications, entity.ClassId, null, entity.InstructorId, ct);

        var created = await QueryWithIncludes()
            .FirstAsync(c => c.ClassId == entity.ClassId, ct);
        return ClassSetupMappings.ToResponse(created);
    }

    public async Task<List<ClassResponse>> GetAllAsync(Guid? semesterId = null, CancellationToken ct = default)
    {
        var query = QueryWithIncludes();
        if (semesterId.HasValue)
            query = query.Where(c => c.SemesterId == semesterId.Value);

        var list = await query.OrderBy(c => c.ClassCode).ToListAsync(ct);
        return list.Select(ClassSetupMappings.ToResponse).ToList();
    }

    public async Task<List<ClassResponse>> GetMyClassesAsync(Guid? semesterId = null, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var query = QueryWithIncludes()
            .Where(c => (c.Instructor != null && c.Instructor.UserId == userId)
                        || c.ClassStudents.Any(cs => cs.Student.UserId == userId
                                                     && cs.Status == ClassStudentStatuses.Studying));
        if (semesterId.HasValue)
            query = query.Where(c => c.SemesterId == semesterId.Value);

        var list = await query
            .OrderByDescending(c => c.Semester.StartDate)
            .ThenBy(c => c.ClassCode)
            .ToListAsync(ct);
        return list.Select(ClassSetupMappings.ToResponse).ToList();
    }

    public async Task<ClassResponse> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await QueryWithIncludes()
            .FirstOrDefaultAsync(c => c.ClassId == id, ct)
            ?? throw new NotFoundException("Lớp học", id);
        return ClassSetupMappings.ToResponse(entity);
    }

    public async Task<List<ClassStudentResponse>> GetStudentsAsync(Guid classId, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var cls = await _uow.Repository<Class>().QueryNoTracking()
            .Where(c => c.ClassId == classId)
            .Select(c => new { InstructorUserId = c.Instructor != null ? (Guid?)c.Instructor.UserId : null })
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Lớp học", classId);

        if (cls.InstructorUserId != userId && !_currentUser.HasPermission(PermissionCodes.AcademicManage))
            throw new ForbiddenException("Bạn chỉ xem được danh sách sinh viên của lớp mình phụ trách");

        var students = await _uow.Repository<ClassStudent>().QueryNoTracking()
            .Where(cs => cs.ClassId == classId)
            .Select(cs => new
            {
                cs.StudentId,
                cs.Student.UserId,
                cs.Student.StudentCode,
                cs.Student.User.FullName,
                cs.Student.User.Email,
                cs.Student.User.AvatarUrl,
                cs.Student.User.IsActive,
                ActivationPending = !cs.Student.User.IsActive
                                    && cs.Student.User.VerificationCodes.Any(c => c.Purpose == VerificationPurposes.EmailVerification && c.UsedAt == null),
                cs.Student.Major,
                cs.Student.Cohort,
                cs.Status,
                cs.EnrolledAt,
            })
            .ToListAsync(ct);

        var memberships = await _uow.Repository<TeamMember>().QueryNoTracking()
            .Where(m => m.Team.ClassId == classId && m.Status == TeamMemberStatuses.Accepted)
            .Select(m => new { m.StudentId, m.TeamId, m.Team.TeamName, m.Team.LeaderId })
            .ToListAsync(ct);
        var teamOf = memberships
            .GroupBy(m => m.StudentId)
            .ToDictionary(g => g.Key, g => g.First());

        return students
            .Select(s =>
            {
                teamOf.TryGetValue(s.StudentId, out var team);
                return new ClassStudentResponse
                {
                    StudentProfileId = s.StudentId,
                    UserId = s.UserId,
                    StudentCode = s.StudentCode,
                    FullName = s.FullName,
                    Email = s.Email,
                    AvatarUrl = s.AvatarUrl,
                    IsActive = s.IsActive,
                    ActivationPending = s.ActivationPending,
                    Major = s.Major,
                    Cohort = s.Cohort,
                    Status = s.Status,
                    EnrolledAt = s.EnrolledAt,
                    TeamId = team?.TeamId,
                    TeamName = team?.TeamName,
                    IsTeamLeader = team != null && team.LeaderId == s.StudentId,
                };
            })
            .OrderBy(s => s.Status == ClassStudentStatuses.Studying ? 0 : 1)
            .ThenBy(s => s.StudentCode)
            .ToList();
    }

    public async Task<ClassResponse> UpdateAsync(Guid id, UpdateClassRequest request, CancellationToken ct = default)
    {
        var entity = await QueryWithIncludes(tracking: true)
            .FirstOrDefaultAsync(c => c.ClassId == id, ct)
            ?? throw new NotFoundException("Lớp học", id);

        var course = await _uow.Repository<Course>().QueryNoTracking()
            .Where(c => c.CourseId == request.CourseId)
            .Select(c => new { c.CourseCode, c.IsActive })
            .FirstOrDefaultAsync(ct);
        if (course == null)
            throw new NotFoundException("Môn học", request.CourseId);
        if (!course.IsActive && request.CourseId != entity.CourseId)
            throw new BadRequestException("Môn học đang tạm khóa, không thể chuyển lớp sang môn này.");
        var courseCode = course.CourseCode;

        var newCode = request.ClassCode.Trim();
        var courseChanged = request.CourseId != entity.CourseId;
        if (courseChanged)
        {
            var hasTeams = await _uow.Repository<Team>().QueryNoTracking().AnyAsync(t => t.ClassId == id, ct);
            var hasBorrows = await _uow.Repository<BorrowRequest>().QueryNoTracking().AnyAsync(r => r.ClassId == id, ct);
            if (hasTeams || hasBorrows)
                throw new ConflictException(
                    "Lớp đã có nhóm hoặc đơn mượn nên không đổi môn được (đổi môn là đổi phòng lab của lớp). Hãy tạo lớp mới cho môn kia.");
        }

        if (courseChanged || !string.Equals(newCode, entity.ClassCode, StringComparison.OrdinalIgnoreCase))
            EnsureCodeMatchesCourse(newCode, courseCode);

        if (!string.Equals(newCode, entity.ClassCode, StringComparison.OrdinalIgnoreCase))
        {
            var duplicate = await _uow.Repository<Class>().QueryNoTracking()
                .AnyAsync(c => c.SemesterId == entity.SemesterId && c.ClassId != id
                               && c.ClassCode.ToUpper() == newCode.ToUpper(), ct);
            if (duplicate)
                throw new ConflictException($"Mã lớp '{newCode}' đã tồn tại trong kỳ học này.");
        }

        Guid? lecturerUserId = null;
        if (request.InstructorId.HasValue)
        {
            lecturerUserId = await _uow.Repository<InstructorProfile>().QueryNoTracking()
                                 .Where(i => i.InstructorProfileId == request.InstructorId.Value)
                                 .Select(i => (Guid?)i.UserId)
                                 .FirstOrDefaultAsync(ct)
                             ?? throw new NotFoundException("Giảng viên", request.InstructorId.Value);

            if (entity.InstructorId.HasValue && request.InstructorId != entity.InstructorId)
                await ClassLecturerRules.EnsureCanReplaceAsync(_uow, id, ct);
        }

        var studying = entity.ClassStudents.Count(cs => cs.Status == ClassStudentStatuses.Studying);
        if (request.MaxStudents < studying)
            throw new BadRequestException($"Lớp đang có {studying} sinh viên đang học, sĩ số tối đa không được nhỏ hơn.");

        if (request.MaxStudents != entity.MaxStudents)
            await ClassSizeRules.EnsureWithinLimitAsync(_uow, request.MaxStudents, ct);

        var oldValue = new { entity.ClassCode, CourseCode = entity.Course.CourseCode, entity.MaxStudents, entity.InstructorId };
        entity.ClassCode = newCode;
        entity.CourseId = request.CourseId;
        entity.MaxStudents = request.MaxStudents;
        var previousInstructorId = entity.InstructorId;
        if (request.InstructorId.HasValue)
            entity.InstructorId = request.InstructorId;

        await _auditLogger.AddAsync(AuditActions.UpdateClass, nameof(Class), entity.ClassId.ToString(),
            oldValue: oldValue,
            newValue: new { entity.ClassCode, CourseCode = courseCode, entity.MaxStudents, entity.InstructorId }, ct: ct);

        var movedRequestIds = new List<Guid>();
        await using (var tx = await _uow.BeginTransactionAsync(ct))
        {
            await _uow.SaveChangesAsync(ct);
            if (entity.InstructorId != previousInstructorId)
                movedRequestIds = await PendingApprovals.WaitingInClassAsync(_uow, id, ct);
            await tx.CommitAsync(ct);
        }

        foreach (var requestId in movedRequestIds)
            await _borrowNotifier.SubmittedAsync(requestId, ct);
        await ClassLecturerNotice.SendAsync(_uow, _notifications, id, previousInstructorId, entity.InstructorId, ct);

        return ClassSetupMappings.ToResponse(entity);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var entity = await _uow.Repository<Class>().Query()
            .Include(c => c.ClassStudents)
            .FirstOrDefaultAsync(c => c.ClassId == id, ct)
            ?? throw new NotFoundException("Lớp học", id);

        if (entity.ClassStudents.Any())
            throw new ConflictException("Không thể xóa lớp đang có sinh viên đã ghi danh.");

        _uow.Repository<Class>().Remove(entity);
        await _uow.SaveChangesAsync(ct);
    }

    /// <summary>A class code starts with its course code (IOT201_FA26_01), so the list of classes reads right.</summary>
    private static void EnsureCodeMatchesCourse(string classCode, string courseCode)
    {
        if (!classCode.StartsWith(courseCode, StringComparison.OrdinalIgnoreCase))
            throw new BadRequestException($"Mã lớp phải bắt đầu bằng mã môn {courseCode} (ví dụ {courseCode}_FA26_01).");
    }

    /// <summary>Next free code COURSE_SEMESTER_NN in the semester, e.g. IOT201_FA26_01, IOT201_FA26_02.</summary>
    private async Task<string> NextClassCodeAsync(Guid semesterId, string courseCode, string semesterCode, CancellationToken ct)
    {
        var prefix = $"{courseCode}_{semesterCode}_".ToUpper();
        var used = await _uow.Repository<Class>().QueryNoTracking()
            .Where(c => c.SemesterId == semesterId && c.ClassCode.ToUpper().StartsWith(prefix))
            .Select(c => c.ClassCode)
            .ToListAsync(ct);

        var taken = new HashSet<string>(used.Select(c => c.ToUpper()));
        var number = 1;
        while (taken.Contains($"{prefix}{number:D2}"))
            number++;
        return $"{prefix}{number:D2}";
    }
}
