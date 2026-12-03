using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Teamwork;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.Interfaces.Notifications;
using SmartLab.BLL.Interfaces.Teamwork;
using SmartLab.BLL.Mappings.Teamwork;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Teamwork;

public class TeamService : ITeamService
{
    private const string StudyingStatus = "Studying";

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly ITeamNotifier _notifier;
    private readonly IChangeBroadcaster _changes;

    public TeamService(IUnitOfWork uow, ICurrentUserService currentUser, ITeamNotifier notifier, IChangeBroadcaster changes)
    {
        _uow = uow;
        _currentUser = currentUser;
        _notifier = notifier;
        _changes = changes;
    }

    /// <summary>
    /// A class of 30 with teams of at least 4 holds 7 teams at most: once they exist the others must join one of them,
    /// so students cannot each open a team of their own. Called while the class row is held, so two students cannot
    /// pass the check at the same time.
    /// </summary>
    private async Task EnsureRoomForNewTeamAsync(Class cls, CancellationToken ct)
    {
        var studying = await _uow.Repository<ClassStudent>().QueryNoTracking()
            .CountAsync(cs => cs.ClassId == cls.ClassId && cs.Status == StudyingStatus && cs.Student.User.IsActive, ct);
        var maxTeams = TeamSizePlanner.MaxTeams(studying, cls.MinTeamSize!.Value);
        var teams = await _uow.Repository<Team>().QueryNoTracking().CountAsync(t => t.ClassId == cls.ClassId, ct);
        if (teams >= maxTeams)
            throw new ConflictException(
                $"Lớp đã đủ {maxTeams} nhóm, không tạo thêm được. Hãy nhận lời mời vào một nhóm hoặc chờ giảng viên xếp nhóm");
    }

    public async Task<TeamResponse> CreateTeamAsync(
        Guid classId, CreateTeamRequest request, CancellationToken ct = default)
    {
        var student = await GetCurrentStudentAsync(ct);
        await EnsureActiveEnrollmentAsync(classId, student.StudentProfileId, ct);

        var created = await TeamMutationLock.RunForStudentAsync(_uow, classId, student.StudentProfileId, null,
            async (studentLocked, token) =>
            {
                await GetCurrentStudentAsync(token);
                await EnsureActiveEnrollmentAsync(classId, student.StudentProfileId, token);
                EnsureStudentAssociationLocked(studentLocked);
                var cls = await TeamFormationGate.EnsureOpenForStudentsAsync(_uow, classId, token);

                if (await HasActiveTeamAssociationAsync(classId, student.StudentProfileId, null, token))
                    throw new ConflictException("Bạn đã là thành viên, đang có lời mời hoặc đang là trưởng nhóm khác trong lớp này");

                await EnsureRoomForNewTeamAsync(cls, token);

                var teamName = request.TeamName.Trim();
                var normalizedName = teamName.ToLower();
                if (await _uow.Repository<Team>().QueryNoTracking()
                        .AnyAsync(t => t.ClassId == classId && t.TeamName.ToLower() == normalizedName, token))
                    throw new ConflictException("Tên nhóm đã tồn tại trong lớp này");

                var now = DateTime.UtcNow;
                var team = new Team
                {
                    TeamId = Guid.NewGuid(),
                    ClassId = classId,
                    LeaderId = student.StudentProfileId,
                    TeamName = teamName,
                    CreatedAt = now,
                    UpdatedAt = now,
                };
                team.TeamMembers.Add(new TeamMember
                {
                    TeamId = team.TeamId,
                    StudentId = student.StudentProfileId,
                    Status = TeamMemberStatuses.Accepted,
                    InvitedAt = now,
                    RespondedAt = now,
                });

                try
                {
                    await _uow.Repository<Team>().AddAsync(team, token);
                    await _uow.SaveChangesAsync(token);
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                                   { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    throw new ConflictException("Tên nhóm đã tồn tại hoặc thông tin thành viên bị trùng");
                }

                return TeamMappings.ToResponse(await LoadTeamAsync(team.TeamId, token));
            }, ct);

        await _changes.TeamChangedAsync(created.TeamId);
        return created;
    }

    public async Task<TeamResponse> GetMyTeamAsync(Guid classId, CancellationToken ct = default)
    {
        var student = await GetCurrentStudentAsync(ct);
        await EnsureActiveEnrollmentAsync(classId, student.StudentProfileId, ct);

        var teamIds = await _uow.Repository<Team>().QueryNoTracking()
            .Where(t => t.ClassId == classId &&
                        (t.LeaderId == student.StudentProfileId ||
                         t.TeamMembers.Any(tm => tm.StudentId == student.StudentProfileId &&
                                                 tm.Status == TeamMemberStatuses.Accepted)))
            .Select(t => t.TeamId)
            .Take(2)
            .ToListAsync(ct);

        if (teamIds.Count == 0)
            throw new NotFoundException("Bạn chưa thuộc nhóm nào trong lớp này");
        if (teamIds.Count > 1)
            throw new ConflictException("Dữ liệu không nhất quán: sinh viên thuộc nhiều nhóm trong cùng lớp");

        return TeamMappings.ToResponse(await LoadTeamAsync(teamIds[0], ct));
    }

    public async Task<IReadOnlyList<TeamCandidateResponse>> GetCandidatesAsync(
        Guid classId, CancellationToken ct = default)
    {
        var student = await GetCurrentStudentAsync(ct);
        await EnsureActiveEnrollmentAsync(classId, student.StudentProfileId, ct);

        var isLeader = await _uow.Repository<Team>().QueryNoTracking()
            .AnyAsync(t => t.ClassId == classId && t.LeaderId == student.StudentProfileId, ct);
        if (!isLeader)
            throw new ForbiddenException("Chỉ trưởng nhóm trong lớp mới được xem danh sách sinh viên có thể mời");

        var unavailableMemberIds = _uow.Repository<TeamMember>().QueryNoTracking()
            .Where(tm => tm.Team.ClassId == classId &&
                         (tm.Status == TeamMemberStatuses.Accepted ||
                          (tm.Status == TeamMemberStatuses.Pending && tm.Team.LeaderId == student.StudentProfileId)))
            .Select(tm => tm.StudentId);
        var leaderIds = _uow.Repository<Team>().QueryNoTracking()
            .Where(t => t.ClassId == classId)
            .Select(t => t.LeaderId);

        return await _uow.Repository<ClassStudent>().QueryNoTracking()
            .Where(cs => cs.ClassId == classId &&
                         cs.Status == StudyingStatus &&
                         cs.StudentId != student.StudentProfileId &&
                         cs.Student.User.IsActive &&
                         !unavailableMemberIds.Contains(cs.StudentId) &&
                         !leaderIds.Contains(cs.StudentId))
            .OrderBy(cs => cs.Student.StudentCode)
            .Select(cs => new TeamCandidateResponse
            {
                StudentProfileId = cs.StudentId,
                StudentCode = cs.Student.StudentCode,
                FullName = cs.Student.User.FullName,
                Major = cs.Student.Major,
                Cohort = cs.Student.Cohort,
            })
            .ToListAsync(ct);
    }

    public async Task<TeamResponse> GetTeamAsync(Guid teamId, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var team = await LoadTeamAsync(teamId, ct);

        // Read-only access for the lecturer of the team's class and for academic managers (Admin).
        if (_currentUser.HasPermission(PermissionCodes.AcademicManage))
            return TeamMappings.ToResponse(team);

        var instructorUserId = team.Class.InstructorId == null
            ? (Guid?)null
            : await _uow.Repository<InstructorProfile>().QueryNoTracking()
                .Where(i => i.InstructorProfileId == team.Class.InstructorId)
                .Select(i => (Guid?)i.UserId)
                .FirstOrDefaultAsync(ct);
        if (instructorUserId == userId)
            return TeamMappings.ToResponse(team);

        // Students: the leader and the members who accepted.
        var studentProfileId = await _uow.Repository<StudentProfile>().QueryNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => (Guid?)s.StudentProfileId)
            .FirstOrDefaultAsync(ct);
        var canView = studentProfileId != null &&
                      (team.LeaderId == studentProfileId ||
                       team.TeamMembers.Any(tm => tm.StudentId == studentProfileId &&
                                                  tm.Status == TeamMemberStatuses.Accepted));
        if (!canView)
            throw new ForbiddenException("Bạn không phải thành viên đã được chấp nhận của nhóm này");

        return TeamMappings.ToResponse(team);
    }

    public async Task<TeamResponse> InviteMemberAsync(
        Guid teamId, InviteTeamMemberRequest request, CancellationToken ct = default)
    {
        var leader = await GetCurrentStudentAsync(ct);
        var observed = await TeamMutationLock.ReadAsync(_uow, teamId, ct);
        TeamResponse result;
        try
        {
            result = await MutateTeamAsync(observed, async (team, now, studentLocked) =>
            {
                EnsureLeader(team, leader.StudentProfileId);
                await EnsureActiveEnrollmentAsync(team.ClassId, leader.StudentProfileId, ct);
                await EnsureMembershipEditableAsync(teamId, ct);
                if (request.StudentProfileId == leader.StudentProfileId)
                    throw new BadRequestException("Trưởng nhóm đã là thành viên của nhóm");

                var eligible = await _uow.Repository<ClassStudent>().QueryNoTracking()
                    .AnyAsync(cs => cs.ClassId == team.ClassId && cs.StudentId == request.StudentProfileId
                                    && cs.Status == StudyingStatus && cs.Student.User.IsActive, ct);
                if (!eligible)
                    throw new BadRequestException("Sinh viên không tồn tại, không hoạt động hoặc không thuộc lớp này");

                var existing = team.TeamMembers.FirstOrDefault(m => m.StudentId == request.StudentProfileId);
                if (existing?.Status == TeamMemberStatuses.Pending)
                    throw new ConflictException("Sinh viên đã có lời mời đang chờ phản hồi từ nhóm này");
                if (existing?.Status == TeamMemberStatuses.Accepted)
                    throw new ConflictException("Sinh viên đã là thành viên của nhóm này");
                if (await HasActiveTeamAssociationAsync(team.ClassId, request.StudentProfileId, teamId, ct, includePending: false))
                    throw new ConflictException("Sinh viên đã là thành viên hoặc đang là trưởng nhóm khác trong lớp này");
                EnsureStudentAssociationLocked(studentLocked);
                var cls = await TeamFormationGate.EnsureOpenForStudentsAsync(_uow, team.ClassId, ct);
                TeamFormationGate.EnsureRoom(cls,
                    team.TeamMembers.Count(m => m.Status is TeamMemberStatuses.Accepted or TeamMemberStatuses.Pending),
                    "Nhóm đã đủ {0} thành viên (tính cả lời mời đang chờ)");

                if (existing is null)
                    await _uow.Repository<TeamMember>().AddAsync(new TeamMember
                    {
                        TeamId = teamId, StudentId = request.StudentProfileId,
                        Status = TeamMemberStatuses.Pending, InvitedAt = now,
                    }, ct);
                else
                {
                    existing.Status = TeamMemberStatuses.Pending;
                    existing.InvitedAt = now;
                    existing.RespondedAt = null;
                }
            }, ct, request.StudentProfileId);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                           { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Lời mời thành viên đã tồn tại");
        }

        await _changes.TeamChangedAsync(teamId, request.StudentProfileId);
        await _notifier.InvitationSentAsync(teamId, request.StudentProfileId, CancellationToken.None);
        return result;
    }

    public async Task<TeamResponse> RemoveUnacceptedMemberAsync(
        Guid teamId, Guid studentProfileId, CancellationToken ct = default)
    {
        var leader = await GetCurrentStudentAsync(ct);
        var observed = await TeamMutationLock.ReadAsync(_uow, teamId, ct);
        var result = await MutateTeamAsync(observed, (team, _, _) =>
        {
            EnsureLeader(team, leader.StudentProfileId);
            if (studentProfileId == team.LeaderId)
                throw new BadRequestException("Không thể xóa trưởng nhóm");
            var member = team.TeamMembers.FirstOrDefault(m => m.StudentId == studentProfileId)
                ?? throw new NotFoundException("Không tìm thấy lời mời của sinh viên trong nhóm");
            if (member.Status == TeamMemberStatuses.Accepted)
                throw new ConflictException("Không thể xóa thành viên đã chấp nhận lời mời trong phạm vi hiện tại");
            _uow.Repository<TeamMember>().Remove(member);
            return Task.CompletedTask;
        }, ct);
        await _changes.TeamChangedAsync(teamId, studentProfileId);
        return result;
    }

    public async Task<IReadOnlyList<TeamInvitationResponse>> GetMyInvitationsAsync(
        CancellationToken ct = default)
    {
        var student = await GetCurrentStudentAsync(ct);

        var invitations = await _uow.Repository<TeamMember>().QueryNoTracking()
            .Where(tm => tm.StudentId == student.StudentProfileId &&
                         tm.Status == TeamMemberStatuses.Pending &&
                         tm.Team.Class.Semester.IsActive &&
                         tm.Team.Class.ClassStudents.Any(cs => cs.StudentId == student.StudentProfileId &&
                                                              cs.Status == StudyingStatus))
            .Include(tm => tm.Team).ThenInclude(t => t.Class)
            .Include(tm => tm.Team).ThenInclude(t => t.Leader).ThenInclude(s => s.User)
            .OrderByDescending(tm => tm.InvitedAt)
            .AsSplitQuery()
            .ToListAsync(ct);

        return invitations.Select(TeamMappings.ToInvitationResponse).ToList();
    }

    public async Task<TeamResponse> RespondToInvitationAsync(
        Guid teamId, RespondTeamInvitationRequest request, CancellationToken ct = default)
    {
        var student = await GetCurrentStudentAsync(ct);
        var observed = await _uow.Repository<Team>().QueryNoTracking().FirstOrDefaultAsync(t => t.TeamId == teamId, ct)
            ?? throw new NotFoundException("Không tìm thấy lời mời vào nhóm");
        var accepting = request.Decision.Equals(TeamMemberStatuses.Accepted, StringComparison.OrdinalIgnoreCase);
        var otherTeamIds = new List<Guid>();
        var result = await MutateTeamAsync(observed, async (team, now, studentLocked) =>
        {
            var invitation = team.TeamMembers.FirstOrDefault(m => m.StudentId == student.StudentProfileId)
                ?? throw new NotFoundException("Không tìm thấy lời mời vào nhóm");
            if (invitation.Status != TeamMemberStatuses.Pending)
                throw new ConflictException("Lời mời này đã được phản hồi");
            await EnsureActiveEnrollmentAsync(team.ClassId, student.StudentProfileId, ct);
            var decision = request.Decision.Equals(TeamMemberStatuses.Accepted, StringComparison.OrdinalIgnoreCase)
                ? TeamMemberStatuses.Accepted : TeamMemberStatuses.Rejected;
            if (decision == TeamMemberStatuses.Accepted)
            {
                await EnsureMembershipEditableAsync(teamId, ct);
                if (await HasActiveTeamAssociationAsync(team.ClassId, student.StudentProfileId, teamId, ct, includePending: false))
                    throw new ConflictException("Bạn đã là thành viên hoặc đang là trưởng nhóm khác trong lớp này");
                EnsureStudentAssociationLocked(studentLocked);
                var cls = await TeamFormationGate.EnsureOpenForStudentsAsync(_uow, team.ClassId, ct);
                TeamFormationGate.EnsureRoom(cls,
                    team.TeamMembers.Count(m => m.Status == TeamMemberStatuses.Accepted),
                    "Nhóm đã đủ {0} thành viên");
                var otherInvitations = _uow.Repository<TeamMember>().Query()
                    .Where(m => m.StudentId == student.StudentProfileId && m.Team.ClassId == team.ClassId
                                && m.TeamId != teamId && m.Status == TeamMemberStatuses.Pending);
                otherTeamIds = await otherInvitations.Select(m => m.TeamId).ToListAsync(ct);
                await otherInvitations
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, TeamMemberStatuses.Rejected)
                        .SetProperty(m => m.RespondedAt, now), ct);
            }
            invitation.Status = decision;
            invitation.RespondedAt = now;
        }, ct, accepting ? student.StudentProfileId : null);

        await _changes.TeamChangedAsync(teamId);
        foreach (var otherTeamId in otherTeamIds)
            await _changes.TeamChangedAsync(otherTeamId);
        await _notifier.InvitationAnsweredAsync(teamId, student.StudentProfileId, accepting, CancellationToken.None);

        return result;
    }

    public async Task<TeamResponse> LeaveTeamAsync(Guid teamId, CancellationToken ct = default)
    {
        var student = await GetCurrentStudentAsync(ct);
        var observed = await TeamMutationLock.ReadAsync(_uow, teamId, ct);
        var leaderIsAlone = observed.LeaderId == student.StudentProfileId
            && !await _uow.Repository<TeamMember>().QueryNoTracking()
                .AnyAsync(m => m.TeamId == teamId && m.StudentId != student.StudentProfileId
                               && m.Status == TeamMemberStatuses.Accepted, ct);
        if (leaderIsAlone)
            return await DissolveTeamAsync(observed, student.StudentProfileId, ct);

        var result = await MutateTeamAsync(observed, async (team, _, _) =>
        {
            if (team.LeaderId == student.StudentProfileId)
                throw new BadRequestException("Trưởng nhóm phải chuyển quyền cho thành viên khác trước khi rời nhóm");
            var member = team.TeamMembers.FirstOrDefault(m => m.StudentId == student.StudentProfileId
                                                             && m.Status == TeamMemberStatuses.Accepted)
                ?? throw new ForbiddenException("Bạn không phải thành viên đã được chấp nhận của nhóm này");
            await EnsureMembershipEditableAsync(teamId, ct);
            await TeamFormationGate.EnsureOpenForStudentsAsync(_uow, team.ClassId, ct);
            _uow.Repository<TeamMember>().Remove(member);
            TeamLeaderTransfer.CancelIfFor(team, student.StudentProfileId);
        }, ct);
        await _changes.TeamChangedAsync(teamId, student.StudentProfileId);
        return result;
    }

    /// <summary>The leader is the only member left: leaving removes the team and its open invitations.</summary>
    private async Task<TeamResponse> DissolveTeamAsync(Team observed, Guid leaderId, CancellationToken ct)
    {
        var result = await TeamMutationLock.RunAsync(_uow, observed, async token =>
        {
            await EnsureMembershipEditableAsync(observed.TeamId, token);
            await TeamFormationGate.EnsureOpenForStudentsAsync(_uow, observed.ClassId, token);

            var response = TeamMappings.ToResponse(await LoadTeamAsync(observed.TeamId, token));
            var team = await _uow.Repository<Team>().Query()
                .Include(t => t.TeamMembers)
                .SingleAsync(t => t.TeamId == observed.TeamId, token);
            if (team.TeamMembers.Any(m => m.StudentId != leaderId && m.Status == TeamMemberStatuses.Accepted))
                throw new ConflictException(TeamMutationLock.ChangedMessage);

            foreach (var member in team.TeamMembers.ToList())
                _uow.Repository<TeamMember>().Remove(member);
            _uow.Repository<Team>().Remove(team);
            await _uow.SaveChangesAsync(token);
            return response;
        }, ct);

        await _changes.SharedDataChangedAsync(RealtimeEntities.Academic, observed.ClassId);
        return result;
    }

    public async Task<TeamResponse> RemoveMemberAsync(Guid teamId, Guid studentProfileId, CancellationToken ct = default)
    {
        var student = await GetCurrentStudentAsync(ct);
        var observed = await TeamMutationLock.ReadAsync(_uow, teamId, ct);
        var result = await MutateTeamAsync(observed, async (team, _, _) =>
        {
            EnsureLeader(team, student.StudentProfileId);
            if (studentProfileId == team.LeaderId)
                throw new BadRequestException("Không thể xóa trưởng nhóm");
            var member = team.TeamMembers.FirstOrDefault(m => m.StudentId == studentProfileId
                                                             && m.Status == TeamMemberStatuses.Accepted)
                ?? throw new NotFoundException("Không tìm thấy thành viên chính thức trong nhóm");
            await EnsureMembershipEditableAsync(teamId, ct);
            await TeamFormationGate.EnsureOpenForStudentsAsync(_uow, team.ClassId, ct);
            _uow.Repository<TeamMember>().Remove(member);
            TeamLeaderTransfer.CancelIfFor(team, studentProfileId);
        }, ct);
        await _changes.TeamChangedAsync(teamId, studentProfileId);
        await _notifier.MemberRemovedAsync(teamId, studentProfileId, CancellationToken.None);
        return result;
    }

    public async Task<TeamResponse> TransferLeaderAsync(Guid teamId, TransferTeamLeaderRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var observed = await TeamMutationLock.ReadAsync(_uow, teamId, ct);
        var oldLeaderId = observed.LeaderId;
        var direct = false;
        var result = await MutateTeamAsync(observed, async (team, _, _) =>
        {
            var studentLeader = _currentUser.IsInRole(RoleNames.Student) && team.Leader.UserId == userId;
            var lecturer = _currentUser.IsInRole(RoleNames.Lecturer) && team.Class.Instructor?.UserId == userId;
            if (!studentLeader && !lecturer && !_currentUser.IsInRole(RoleNames.Admin))
                throw new ForbiddenException("Chỉ trưởng nhóm, giảng viên phụ trách lớp hoặc Admin được chuyển trưởng nhóm");
            if (request.StudentProfileId == team.LeaderId)
                throw new BadRequestException("Sinh viên được chọn hiện đã là trưởng nhóm");
            var target = team.TeamMembers.FirstOrDefault(m => m.StudentId == request.StudentProfileId
                                                             && m.Status == TeamMemberStatuses.Accepted);
            if (target is null || !await _uow.Repository<ClassStudent>().QueryNoTracking()
                    .AnyAsync(cs => cs.ClassId == team.ClassId && cs.StudentId == request.StudentProfileId
                                    && cs.Status == StudyingStatus, ct))
                throw new BadRequestException("Trưởng nhóm mới phải là thành viên chính thức và đang theo học trong lớp");
            if (!team.TeamMembers.Any(m => m.StudentId == team.LeaderId && m.Status == TeamMemberStatuses.Accepted))
                throw new ConflictException("Dữ liệu trưởng nhóm hiện tại không nhất quán, vui lòng kiểm tra lại");

            oldLeaderId = team.LeaderId;
            if (lecturer || _currentUser.IsInRole(RoleNames.Admin))
            {
                direct = true;
                team.LeaderId = target.StudentId;
                team.PendingLeaderId = null;
                team.LeaderTransferRequestedAt = null;
                return;
            }

            await EnsureMembershipEditableAsync(teamId, ct);
            team.PendingLeaderId = target.StudentId;
            team.LeaderTransferRequestedAt = DateTime.UtcNow;
        }, ct);
        await _changes.TeamChangedAsync(teamId);
        if (direct)
            await _notifier.LeaderTransferredAsync(teamId, oldLeaderId, request.StudentProfileId, CancellationToken.None);
        else
            await _notifier.LeaderTransferRequestedAsync(teamId, request.StudentProfileId, CancellationToken.None);
        return result;
    }

    public async Task<TeamResponse> RespondLeaderTransferAsync(
        Guid teamId, RespondLeaderTransferRequest request, CancellationToken ct = default)
    {
        var student = await GetCurrentStudentAsync(ct);
        var accepting = request.Decision.Equals(TeamMemberStatuses.Accepted, StringComparison.OrdinalIgnoreCase);
        var observed = await TeamMutationLock.ReadAsync(_uow, teamId, ct);
        var oldLeaderId = observed.LeaderId;

        var result = await MutateTeamAsync(observed, async (team, _, _) =>
        {
            if (team.PendingLeaderId != student.StudentProfileId)
                throw new ConflictException("Không có đề nghị làm trưởng nhóm nào đang chờ bạn trong nhóm này");
            oldLeaderId = team.LeaderId;
            team.PendingLeaderId = null;
            team.LeaderTransferRequestedAt = null;
            if (!accepting)
                return;

            var isMember = team.TeamMembers.Any(m => m.StudentId == student.StudentProfileId && m.Status == TeamMemberStatuses.Accepted);
            var studying = await _uow.Repository<ClassStudent>().QueryNoTracking()
                .AnyAsync(cs => cs.ClassId == team.ClassId && cs.StudentId == student.StudentProfileId && cs.Status == StudyingStatus, ct);
            if (!isMember || !studying)
                throw new ConflictException("Bạn không còn là thành viên đang học của nhóm này");
            var hasProject = await _uow.Repository<Project>().QueryNoTracking()
                .AnyAsync(p => p.TeamId == teamId, ct);
            if (hasProject)
                throw new ConflictException("Nhóm đã đăng ký đề tài nên không đổi trưởng nhóm được nữa");
            team.LeaderId = student.StudentProfileId;
        }, ct);

        await _changes.TeamChangedAsync(teamId);
        if (accepting)
            await _notifier.LeaderTransferredAsync(teamId, oldLeaderId, student.StudentProfileId, CancellationToken.None);
        else
            await _notifier.LeaderTransferRejectedAsync(teamId, student.StudentProfileId, CancellationToken.None);
        return result;
    }

    /// <summary>One SaveChanges for tracked changes, in the same transaction as conditional database writes.</summary>
    private Task<TeamResponse> MutateTeamAsync(Team observed, Func<Team, DateTime, bool, Task> change,
        CancellationToken ct, Guid? associationStudentId = null)
    {
        async Task<TeamResponse> WriteAsync(bool studentLocked, CancellationToken token)
        {
            var team = await _uow.Repository<Team>().Query()
                .Include(t => t.Class).ThenInclude(c => c.Instructor)
                .Include(t => t.Leader).ThenInclude(s => s.User)
                .Include(t => t.TeamMembers).ThenInclude(m => m.Student).ThenInclude(s => s.User)
                .AsSplitQuery().SingleAsync(t => t.TeamId == observed.TeamId, token);
            var now = DateTime.UtcNow;
            await change(team, now, studentLocked);
            team.UpdatedAt = now;
            await _uow.SaveChangesAsync(token);
            return TeamMappings.ToResponse(await LoadTeamAsync(team.TeamId, token));
        }

        return associationStudentId.HasValue
            ? TeamMutationLock.RunForStudentAsync(_uow, observed.ClassId, associationStudentId.Value, observed, WriteAsync, ct)
            : TeamMutationLock.RunAsync(_uow, observed, token => WriteAsync(true, token), ct);
    }

    /// <summary>The caller holds the same Team row as CreateProject until this mutation commits.</summary>
    private async Task EnsureMembershipEditableAsync(Guid teamId, CancellationToken ct)
    {
        if (await _uow.Repository<Project>().QueryNoTracking().AnyAsync(p => p.TeamId == teamId, ct))
            throw new ConflictException("Nhóm đã đăng ký đề tài, không thể thay đổi thành viên hoặc trưởng nhóm");
    }

    private static void EnsureStudentAssociationLocked(bool locked)
    {
        if (!locked)
            throw new ConflictException(TeamMutationLock.ChangedMessage);
    }

    private static void EnsureLeader(Team team, Guid studentId)
    {
        if (team.LeaderId != studentId)
            throw new ForbiddenException("Chỉ trưởng nhóm mới được thực hiện thao tác này");
    }

    private async Task<StudentProfile> GetCurrentStudentAsync(CancellationToken ct)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        return await _uow.Repository<StudentProfile>().QueryNoTracking()
                   .Include(s => s.User)
                   .FirstOrDefaultAsync(s => s.UserId == userId && s.User.IsActive, ct)
               ?? throw new ForbiddenException("Tài khoản hiện tại không có hồ sơ sinh viên hoạt động");
    }

    private async Task EnsureActiveEnrollmentAsync(Guid classId, Guid studentId, CancellationToken ct)
    {
        var classInfo = await _uow.Repository<Class>().QueryNoTracking()
                            .Include(c => c.Semester)
                            .FirstOrDefaultAsync(c => c.ClassId == classId, ct)
                        ?? throw new NotFoundException("Không tìm thấy lớp học");

        if (!classInfo.Semester.IsActive)
            throw new ConflictException("Học kỳ của lớp không còn hoạt động");

        var isEnrolled = await _uow.Repository<ClassStudent>().QueryNoTracking()
            .AnyAsync(cs => cs.ClassId == classId &&
                            cs.StudentId == studentId &&
                            cs.Status == StudyingStatus, ct);
        if (!isEnrolled)
            throw new ForbiddenException("Sinh viên không thuộc lớp hoặc không còn đang theo học trong lớp");
    }

    private async Task<bool> HasActiveTeamAssociationAsync(
        Guid classId, Guid studentId, Guid? excludedTeamId, CancellationToken ct, bool includePending = true)
    {
        var leadsAnotherTeam = await _uow.Repository<Team>().QueryNoTracking()
            .AnyAsync(t => t.ClassId == classId &&
                           t.LeaderId == studentId &&
                           (!excludedTeamId.HasValue || t.TeamId != excludedTeamId.Value), ct);
        if (leadsAnotherTeam)
            return true;

        return await _uow.Repository<TeamMember>().QueryNoTracking()
            .AnyAsync(tm => tm.Team.ClassId == classId &&
                            tm.StudentId == studentId &&
                            (tm.Status == TeamMemberStatuses.Accepted || (includePending && tm.Status == TeamMemberStatuses.Pending)) &&
                            (!excludedTeamId.HasValue || tm.TeamId != excludedTeamId.Value), ct);
    }

    private async Task<Team> GetTeamForLeaderAsync(Guid teamId, Guid studentId, CancellationToken ct)
    {
        var team = await _uow.Repository<Team>().Query()
                       .FirstOrDefaultAsync(t => t.TeamId == teamId, ct)
                   ?? throw new NotFoundException("Không tìm thấy nhóm");

        if (team.LeaderId != studentId)
            throw new ForbiddenException("Chỉ trưởng nhóm mới được thực hiện thao tác này");

        return team;
    }

    private async Task<Team> LoadTeamAsync(Guid teamId, CancellationToken ct)
        => await _uow.Repository<Team>().QueryNoTracking()
               .Include(t => t.Class)
               .Include(t => t.Leader).ThenInclude(s => s.User)
               .Include(t => t.TeamMembers).ThenInclude(tm => tm.Student).ThenInclude(s => s.User)
               .AsSplitQuery()
               .FirstOrDefaultAsync(t => t.TeamId == teamId, ct)
           ?? throw new NotFoundException("Không tìm thấy nhóm");
}
