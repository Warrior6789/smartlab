using System.Net;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.External.Email;
using SmartLab.BLL.External.Security;
using SmartLab.BLL.Interfaces.AuditLogs;
using SmartLab.BLL.Interfaces.Identity;
using SmartLab.BLL.Interfaces.Notifications;
using SmartLab.BLL.Mappings.Identity;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Identity;

public class UserService : IUserService
{
    private readonly IUnitOfWork _uow;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IEmailSender _email;
    private readonly IActiveUserChecker _sessionChecker;
    private readonly IAuditLogger _auditLogger;
    private readonly IChangeBroadcaster _changes;

    public UserService(
        IUnitOfWork uow, IPasswordHasher passwordHasher, IEmailSender email, IActiveUserChecker sessionChecker,
        IAuditLogger auditLogger, IChangeBroadcaster changes)
    {
        _changes = changes;
        _uow = uow;
        _passwordHasher = passwordHasher;
        _email = email;
        _sessionChecker = sessionChecker;
        _auditLogger = auditLogger;
    }

    public async Task<UserDetailResponse> CreateUserAsync(CreateUserRequest request, CancellationToken ct = default)
    {
        var username = request.Username.Trim();
        var email = request.Email.Trim().ToLowerInvariant();
        var isLecturer = request.Role == RoleNames.Lecturer;
        var isStudent = request.Role == RoleNames.Student;
        var instructorCode = isLecturer ? request.InstructorCode!.Trim().ToUpperInvariant() : null;
        var studentCode = isStudent ? request.StudentCode!.Trim().ToUpperInvariant() : null;

        var users = _uow.Repository<User>();
        var errors = new Dictionary<string, string[]>();
        if (await users.QueryNoTracking().AnyAsync(u => u.Username.ToLower() == username.ToLower(), ct))
            errors["username"] = new[] { "Username đã được sử dụng" };
        if (await users.QueryNoTracking().AnyAsync(u => u.Email.ToLower() == email, ct))
            errors["email"] = new[] { "Email đã được sử dụng" };
        if (isLecturer && await _uow.Repository<InstructorProfile>().QueryNoTracking()
                .AnyAsync(i => i.InstructorCode == instructorCode, ct))
            errors["instructorCode"] = new[] { "Mã giảng viên đã tồn tại" };
        if (isStudent && await _uow.Repository<StudentProfile>().QueryNoTracking()
                .AnyAsync(s => s.StudentCode.ToUpper() == studentCode, ct))
            errors["studentCode"] = new[] { "Mã sinh viên đã tồn tại" };
        if (errors.Count > 0)
            throw new ConflictException("Thông tin tài khoản bị trùng", errors);

        var role = await _uow.Repository<Role>().QueryNoTracking()
                       .FirstOrDefaultAsync(r => r.RoleName == request.Role, ct)
                   ?? throw new InvalidOperationException($"Role '{request.Role}' chưa được seed trong database");

        var now = DateTime.UtcNow;
        var user = new User
        {
            Username = username,
            Email = email,
            PasswordHash = _passwordHasher.Hash(request.Password),
            FullName = request.FullName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim(),
            IsActive = true,
            MustChangePassword = true,
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.UserRoles.Add(new UserRole { RoleId = role.RoleId, AssignedAt = now });

        if (isLecturer)
        {
            user.InstructorProfile = new InstructorProfile
            {
                InstructorCode = instructorCode!,
                AcademicTitle = string.IsNullOrWhiteSpace(request.AcademicTitle) ? null : request.AcademicTitle.Trim(),
            };
        }

        if (isStudent)
        {
            user.StudentProfile = new StudentProfile
            {
                StudentCode = studentCode!,
                Major = string.IsNullOrWhiteSpace(request.Major) ? null : request.Major.Trim(),
                Cohort = string.IsNullOrWhiteSpace(request.Cohort) ? null : request.Cohort.Trim(),
            };
        }

        await using var tx = await _uow.BeginTransactionAsync(ct);

        if (isStudent && request.ClassId is { } classId)
        {
            await EnrollNewStudentAsync(user.StudentProfile!, classId, now, ct);
        }

        try
        {
            await users.AddAsync(user, ct);
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Username, email, mã giảng viên hoặc mã sinh viên đã được sử dụng");
        }

        await _auditLogger.AddAsync(AuditActions.CreateUser, nameof(User), user.UserId.ToString(),
            newValue: new
            {
                user.Username,
                user.Email,
                user.FullName,
                request.Role,
                InstructorCode = instructorCode,
                StudentCode = studentCode,
                ClassId = isStudent ? request.ClassId : null,
            },
            ct: ct);
        await _uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var body =
            $"<p>Xin chào <b>{WebUtility.HtmlEncode(user.FullName)}</b>,</p>" +
            "<p>Quản trị viên đã tạo tài khoản SmartLab cho bạn:</p>" +
            $"<p>Tên đăng nhập: <b>{WebUtility.HtmlEncode(user.Username)}</b><br/>" +
            $"Mật khẩu: <b>{WebUtility.HtmlEncode(request.Password)}</b></p>" +
            "<p>Bạn sẽ được yêu cầu đổi mật khẩu ở lần đăng nhập đầu tiên.</p>";
        await _email.SendAsync(user.Email, "SmartLab - Tài khoản mới", body, ct);

        await _changes.AccountChangedAsync(user.UserId);
        return await GetUserByIdAsync(user.UserId, ct);
    }

    private async Task EnrollNewStudentAsync(StudentProfile profile, Guid classId, DateTime now, CancellationToken ct)
    {
        var locked = await _uow.Repository<Class>().Query()
            .Where(c => c.ClassId == classId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.MaxStudents, c => c.MaxStudents), ct);
        if (locked == 0)
            throw new NotFoundException("Không tìm thấy lớp học");

        var classEntity = await _uow.Repository<Class>().QueryNoTracking()
            .Where(c => c.ClassId == classId)
            .Select(c => new { c.ClassId, c.MaxStudents, SemesterIsActive = c.Semester.IsActive })
            .FirstAsync(ct);
        if (!classEntity.SemesterIsActive)
            throw new ConflictException("Học kỳ của lớp không còn hoạt động");

        var studying = await _uow.Repository<ClassStudent>().QueryNoTracking()
            .CountAsync(cs => cs.ClassId == classId && cs.Status == ClassStudentStatuses.Studying, ct);
        if (studying >= classEntity.MaxStudents)
            throw new ConflictException($"Lớp đã đủ {classEntity.MaxStudents} sinh viên");

        profile.ClassStudents.Add(new ClassStudent
        {
            ClassId = classId,
            EnrolledAt = now,
            Status = ClassStudentStatuses.Studying,
        });
    }

    public async Task<UserDetailResponse> AssignRolesAsync(
        Guid userId, AssignRolesRequest request, CancellationToken ct = default)
    {
        var user = await _uow.Repository<User>().Query()
                       .Include(u => u.StudentProfile)
                       .Include(u => u.InstructorProfile)
                       .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                       .AsSplitQuery()
                       .FirstOrDefaultAsync(u => u.UserId == userId, ct)
                   ?? throw new NotFoundException("Không tìm thấy người dùng");

        if (user.UserRoles.Any(ur => ur.Role.RoleName == RoleNames.Admin))
            throw new ForbiddenException("Không thể thay đổi role của tài khoản Admin");

        if (request.Roles.Contains(RoleNames.Lecturer) && user.InstructorProfile is null)
            throw new BadRequestException("User chưa có hồ sơ giảng viên nên không thể gán role Lecturer");

        if (request.Roles.Contains(RoleNames.Student) && user.StudentProfile is null)
            throw new BadRequestException("User chưa có hồ sơ sinh viên nên không thể gán role Student");

        var newRoles = await _uow.Repository<Role>().QueryNoTracking()
            .Where(r => request.Roles.Contains(r.RoleName))
            .ToListAsync(ct);
        if (newRoles.Count != request.Roles.Count)
            throw new InvalidOperationException("Có role chưa được seed trong database");

        var oldRoleNames = user.UserRoles.Select(ur => ur.Role.RoleName).OrderBy(r => r).ToList();
        await _auditLogger.AddAsync(AuditActions.AssignRoles, nameof(User), user.UserId.ToString(),
            new { Roles = oldRoleNames }, new { Roles = request.Roles.OrderBy(r => r).ToList() }, ct: ct);

        var userRoles = _uow.Repository<UserRole>();
        foreach (var old in user.UserRoles.Where(ur => !request.Roles.Contains(ur.Role.RoleName)).ToList())
            userRoles.Remove(old);

        var now = DateTime.UtcNow;
        foreach (var role in newRoles.Where(r => user.UserRoles.All(ur => ur.RoleId != r.RoleId)))
            user.UserRoles.Add(new UserRole { RoleId = role.RoleId, AssignedAt = now });

        user.TokenVersion++;
        user.UpdatedAt = now;
        await _uow.SaveChangesAsync(ct);
        _sessionChecker.Forget(user.UserId);

        await _changes.AccountChangedAsync(user.UserId);
        return await GetUserByIdAsync(user.UserId, ct);
    }

    public async Task<UserDetailResponse> UpdateUserAsync(
        Guid userId, UpdateUserRequest request, CancellationToken ct = default)
    {
        var users = _uow.Repository<User>();
        var user = await users.Query()
                       .Include(u => u.StudentProfile)
                       .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                       .AsSplitQuery()
                       .FirstOrDefaultAsync(u => u.UserId == userId, ct)
                   ?? throw new NotFoundException("Không tìm thấy người dùng");

        var email = request.Email.Trim().ToLowerInvariant();
        if (await users.QueryNoTracking().AnyAsync(u => u.UserId != userId && u.Email.ToLower() == email, ct))
            throw new ConflictException("Email đã được sử dụng");

        string? studentCode = null;
        if (!string.IsNullOrWhiteSpace(request.StudentCode))
        {
            if (user.StudentProfile is null)
                throw new BadRequestException("Tài khoản này không phải sinh viên nên không có mã sinh viên");
            studentCode = request.StudentCode.Trim().ToUpperInvariant();
            var codeTaken = await _uow.Repository<StudentProfile>().QueryNoTracking()
                .AnyAsync(p => p.UserId != userId && p.StudentCode.ToUpper() == studentCode, ct);
            if (codeTaken)
                throw new ConflictException($"Mã sinh viên {studentCode} đã thuộc tài khoản khác");
        }

        var now = DateTime.UtcNow;
        var oldValue = new { user.FullName, user.Email, user.PhoneNumber, user.IsActive, StudentCode = user.StudentProfile?.StudentCode };

        if (request.IsActive.HasValue && user.IsActive != request.IsActive.Value)
        {
            if (!request.IsActive.Value && user.UserRoles.Any(ur => ur.Role.RoleName == RoleNames.Admin))
                throw new ForbiddenException("Không thể khóa tài khoản Admin");

            user.IsActive = request.IsActive.Value;
            if (!user.IsActive)
            {
                user.TokenVersion++;
                _sessionChecker.Forget(user.UserId);
            }
        }

        user.FullName = request.FullName.Trim();
        user.Email = email;
        user.PhoneNumber = string.IsNullOrWhiteSpace(request.PhoneNumber) ? null : request.PhoneNumber.Trim();
        user.UpdatedAt = now;
        if (studentCode is not null && user.StudentProfile!.StudentCode != studentCode)
            user.StudentProfile.StudentCode = studentCode;

        await _auditLogger.AddAsync(AuditActions.UpdateUser, nameof(User), user.UserId.ToString(),
            oldValue, new { user.FullName, user.Email, user.PhoneNumber, user.IsActive, StudentCode = user.StudentProfile?.StudentCode }, ct: ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Email hoặc mã sinh viên đã được sử dụng");
        }

        await _changes.AccountChangedAsync(userId);
        return await GetUserByIdAsync(userId, ct);
    }

    public async Task<ResetUserPasswordResponse> ResetPasswordAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _uow.Repository<User>().Query()
                       .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                       .FirstOrDefaultAsync(u => u.UserId == userId, ct)
                   ?? throw new NotFoundException("Không tìm thấy người dùng");
        if (user.UserRoles.Any(ur => ur.Role.RoleName == RoleNames.Admin))
            throw new ForbiddenException("Không thể reset mật khẩu tài khoản Admin, hãy dùng chức năng đổi mật khẩu");

        var password = PasswordGenerator.Generate();
        user.PasswordHash = _passwordHasher.Hash(password);
        user.MustChangePassword = true;
        user.TokenVersion++;
        user.UpdatedAt = DateTime.UtcNow;
        await _auditLogger.AddAsync(AuditActions.ResetPassword, nameof(User), user.UserId.ToString(), ct: ct);
        await _uow.SaveChangesAsync(ct);
        _sessionChecker.Forget(userId);

        var body =
            $"<p>Xin chào <b>{WebUtility.HtmlEncode(user.FullName)}</b>,</p>" +
            "<p>Quản trị viên đã đặt lại mật khẩu tài khoản SmartLab của bạn:</p>" +
            $"<p>Tên đăng nhập: <b>{WebUtility.HtmlEncode(user.Username)}</b><br/>" +
            $"Mật khẩu mới: <b>{WebUtility.HtmlEncode(password)}</b></p>" +
            "<p>Hãy đổi mật khẩu trong trang cá nhân sau khi đăng nhập.</p>";
        await _email.SendAsync(user.Email, "SmartLab - Mật khẩu mới", body, ct);

        await _changes.AccountChangedAsync(userId);
        return new ResetUserPasswordResponse
        {
            UserId = user.UserId,
            Username = user.Username,
            Email = user.Email,
            TemporaryPassword = password,
        };
    }

    public Task<PagedResult<UserItemResponse>> GetUsersAsync(
        UserQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var users = _uow.Repository<User>().QueryNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            users = users.Where(u => u.Username.ToLower().Contains(keyword)
                                  || u.Email.ToLower().Contains(keyword)
                                  || u.FullName.ToLower().Contains(keyword)
                                  || (u.StudentProfile != null && u.StudentProfile.StudentCode.ToLower().Contains(keyword)));
        }

        if (!string.IsNullOrWhiteSpace(query.Role))
        {
            var role = query.Role.Trim();
            users = users.Where(u => u.UserRoles.Any(ur => ur.Role.RoleName == role));
        }

        if (query.IsActive.HasValue)
            users = users.Where(u => u.IsActive == query.IsActive.Value);

        var result = users
            .OrderByDescending(u => u.CreatedAt).ThenBy(u => u.UserId)
            .Select(u => new UserItemResponse
            {
                UserId = u.UserId,
                Username = u.Username,
                Email = u.Email,
                FullName = u.FullName,
                AvatarUrl = u.AvatarUrl,
                IsActive = u.IsActive,
                StudentCode = u.StudentProfile != null ? u.StudentProfile.StudentCode : null,
                ActivationPending = !u.IsActive && u.VerificationCodes.Any(c => c.Purpose == VerificationPurposes.EmailVerification && c.UsedAt == null),
                LastLoginAt = u.LastLoginAt,
                CreatedAt = u.CreatedAt,
                Roles = u.UserRoles.Select(ur => ur.Role.RoleName).OrderBy(r => r).ToList(),
            });

        return PagedResult<UserItemResponse>.CreateAsync(result, paging, ct);
    }

    public async Task<UserDetailResponse> GetUserByIdAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await _uow.Repository<User>().QueryNoTracking()
                       .Include(u => u.StudentProfile)
                       .Include(u => u.InstructorProfile)
                       .Include(u => u.UserRoles).ThenInclude(ur => ur.Role)
                       .Include(u => u.VerificationCodes
                           .Where(c => c.Purpose == VerificationPurposes.EmailVerification && c.UsedAt == null))
                       .AsSplitQuery()
                       .FirstOrDefaultAsync(u => u.UserId == userId, ct)
                   ?? throw new NotFoundException("Không tìm thấy người dùng");

        return UserMappings.ToDetailResponse(user);
    }
}
