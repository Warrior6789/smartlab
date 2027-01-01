using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Academic;
using SmartLab.BLL.DTOs.Borrowing;
using Microsoft.Extensions.Logging;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.External.Storage;
using SmartLab.BLL.Interfaces.Academic;
using SmartLab.BLL.Interfaces.AuditLogs;
using SmartLab.BLL.Interfaces.Borrowing;
using SmartLab.BLL.Interfaces.Notifications;
using SmartLab.BLL.Services.Borrowing;
using SmartLab.BLL.Services.Inventory;
using SmartLab.BLL.Services.Teamwork;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Academic;

public class ProjectService : IProjectService
{
    private const string TeamProjectUniqueConstraint = "projects_team_id_key";
    private const string RequestCodeUniqueConstraint = "borrow_requests_request_code_key";
    private const string NotEditableMessage = "Project đang chờ duyệt hoặc đã được duyệt, không sửa được";
    private const string StatusChangedMessage = "Project vừa bị thay đổi bởi thao tác khác, vui lòng tải lại";

    /// <summary>Each round at least one of the racing requests is saved, so this covers that many simultaneous submits.</summary>
    private const int MaxCodeAttempts = 10;
    private const string ReportStorageFolder = "project-reports";
    private const string SourceCodeStorageFolder = "project-source-code";

    /// <summary>Vietnam has no DST, so a fixed UTC+7 offset is exact.</summary>
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    private static readonly string[] UnreturnedBorrowStatuses =
    {
        BorrowRequestStatuses.Pending, BorrowRequestStatuses.Approved, BorrowRequestStatuses.Ready,
        BorrowRequestStatuses.Borrowing, BorrowRequestStatuses.Overdue,
    };

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly IBorrowNotifier _notifier;
    private readonly IProjectNotifier _projectNotifier;
    private readonly IChangeBroadcaster _changes;
    private readonly IFileStorage _fileStorage;
    private readonly IAuditLogger _auditLogger;
    private readonly ILogger<ProjectService> _logger;

    public ProjectService(
        IUnitOfWork uow, ICurrentUserService currentUser, IBorrowNotifier notifier, IProjectNotifier projectNotifier,
        IChangeBroadcaster changes, IFileStorage fileStorage, IAuditLogger auditLogger, ILogger<ProjectService> logger)
    {
        _uow = uow;
        _currentUser = currentUser;
        _notifier = notifier;
        _projectNotifier = projectNotifier;
        _changes = changes;
        _fileStorage = fileStorage;
        _auditLogger = auditLogger;
        _logger = logger;
    }

    public Task<PagedResult<ProjectResponse>> GetProjectsAsync(
        ProjectQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var projects = VisibleProjects();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            projects = projects.Where(p => p.Title.ToLower().Contains(keyword)
                                        || (p.Team != null && p.Team.TeamName.ToLower().Contains(keyword)));
        }

        if (query.ClassId.HasValue)
            projects = projects.Where(p => p.ClassId == query.ClassId.Value);

        var status = ProjectStatuses.Normalize(query.Status);
        if (status != null)
            projects = projects.Where(p => p.Status == status);

        var result = projects
            .OrderByDescending(p => p.UpdatedAt).ThenBy(p => p.ProjectId)
            .Select(p => new ProjectResponse
            {
                ProjectId = p.ProjectId,
                Title = p.Title,
                Status = p.Status,
                TeamId = p.TeamId,
                TeamName = p.Team != null ? p.Team.TeamName : null,
                ClassId = p.ClassId,
                ClassCode = p.Class != null ? p.Class.ClassCode : null,
                OwnerId = p.OwnerId,
                OwnerName = p.Owner.FullName,
                ComponentCount = p.ProjectComponents.Count,
                SubmittedAt = p.SubmittedAt,
                RequestCode = p.BorrowRequests
                    .Where(r => r.Status != BorrowRequestStatuses.Rejected && r.Status != BorrowRequestStatuses.Cancelled)
                    .OrderByDescending(r => r.RequestDate)
                    .Select(r => r.RequestCode)
                    .FirstOrDefault(),
                BorrowDate = p.BorrowRequests
                    .Where(r => r.Status != BorrowRequestStatuses.Rejected && r.Status != BorrowRequestStatuses.Cancelled)
                    .OrderByDescending(r => r.RequestDate)
                    .Select(r => r.BorrowDate)
                    .FirstOrDefault(),
                DueDate = p.BorrowRequests
                    .Where(r => r.Status != BorrowRequestStatuses.Rejected && r.Status != BorrowRequestStatuses.Cancelled)
                    .OrderByDescending(r => r.RequestDate)
                    .Select(r => (DateTime?)r.DueDate)
                    .FirstOrDefault(),
                ReviewedAt = p.ReviewedAt,
                ReviewComment = p.ReviewComment,
                FinalStatus = p.FinalStatus,
                FinalSubmittedAt = p.FinalSubmittedAt,
                CreatedAt = p.CreatedAt,
                UpdatedAt = p.UpdatedAt,
            });

        return PagedResult<ProjectResponse>.CreateAsync(result, paging, ct);
    }

    public async Task<ProjectDetailResponse> GetProjectByIdAsync(Guid projectId, CancellationToken ct = default)
    {
        if (!await _uow.Repository<Project>().QueryNoTracking().AnyAsync(p => p.ProjectId == projectId, ct))
            throw new NotFoundException("Không tìm thấy project");

        return await VisibleProjects()
                   .Where(p => p.ProjectId == projectId)
                   .Select(p => new ProjectDetailResponse
                   {
                       ProjectId = p.ProjectId,
                       Title = p.Title,
                       Status = p.Status,
                       TeamId = p.TeamId,
                       TeamName = p.Team != null ? p.Team.TeamName : null,
                       ClassId = p.ClassId,
                       ClassCode = p.Class != null ? p.Class.ClassCode : null,
                       OwnerId = p.OwnerId,
                       OwnerName = p.Owner.FullName,
                       ComponentCount = p.ProjectComponents.Count,
                       SubmittedAt = p.SubmittedAt,
                       ReviewedAt = p.ReviewedAt,
                       CreatedAt = p.CreatedAt,
                       UpdatedAt = p.UpdatedAt,
                       Description = p.Description,
                       GithubUrl = p.GithubUrl,
                       SlideUrl = p.SlideUrl,
                       DemoVideoUrl = p.DemoVideoUrl,
                       ReportUrl = p.ReportUrl,
                       SourceCodeUrl = p.SourceCodeUrl,
                       ReviewedBy = p.ReviewedBy,
                       ReviewedByName = p.ReviewedByNavigation != null ? p.ReviewedByNavigation.FullName : null,
                       ReviewComment = p.ReviewComment,
                       FinalStatus = p.FinalStatus,
                       FinalSubmittedAt = p.FinalSubmittedAt,
                       FinalReviewedBy = p.FinalReviewedBy,
                       FinalReviewedByName = p.FinalReviewedByNavigation != null ? p.FinalReviewedByNavigation.FullName : null,
                       FinalReviewedAt = p.FinalReviewedAt,
                       FinalComment = p.FinalComment,
                       Components =p.ProjectComponents
                           .OrderBy(pc => pc.Component.ComponentCode)
                           .Select(pc => new ProjectComponentResponse
                           {
                               ComponentId = pc.ComponentId,
                               ComponentCode = pc.Component.ShortCode ?? pc.Component.ComponentCode,
                               ComponentName = pc.Component.ComponentName,
                               TrackingType = pc.Component.TrackingType,
                               Unit = pc.Component.Unit,
                               Quantity = pc.Quantity,
                               Note = pc.Note,
                           })
                           .ToList(),
                       SelfSuppliedItems = p.ProjectSelfSuppliedItems
                           .OrderBy(i => i.ItemName)
                           .Select(i => new SelfSuppliedItemResponse
                           {
                               ItemId = i.ItemId,
                               ItemName = i.ItemName,
                               Quantity = i.Quantity,
                               Note = i.Note,
                           })
                           .ToList(),
                       BorrowRequests = p.BorrowRequests
                           .OrderByDescending(r => r.RequestDate).ThenBy(r => r.BorrowRequestId)
                           .Select(r => new BorrowRequestSummaryResponse
                           {
                               BorrowRequestId = r.BorrowRequestId,
                               RequestCode = r.RequestCode,
                               Status = r.Status,
                               Purpose = r.Purpose,
                               RoomId = r.RoomId,
                               RoomCode = r.Room.RoomCode,
                               RoomName = r.Room.RoomName,
                               RequestDate = r.RequestDate,
                               BorrowDate = r.BorrowDate,
                               DueDate = r.DueDate,
                               RejectReason = r.RejectReason,
                               ReviewedBy = r.ReviewedBy,
                               ReviewedByName = r.ReviewedByNavigation != null ? r.ReviewedByNavigation.FullName : null,
                               ReviewedAt = r.ReviewedAt,
                               ReviewComment = r.ReviewComment,
                           })
                           .ToList(),
                   })
                   .AsSplitQuery()
                   .FirstOrDefaultAsync(ct)
               ?? throw new ForbiddenException("Bạn không có quyền xem project này");
    }

    public async Task<ProjectDetailResponse> CreateProjectAsync(
        Guid teamId, CreateProjectRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var studentId = await GetCurrentStudentIdAsync(userId, ct);

        var team = await TeamMutationLock.ReadAsync(_uow, teamId, ct);
        if (team.LeaderId != studentId)
            throw new ForbiddenException("Chỉ nhóm trưởng được tạo project");
        await EnsureStudyingAsync(team.ClassId, studentId, ct);

        if (await _uow.Repository<Project>().QueryNoTracking().AnyAsync(p => p.TeamId == teamId, ct))
            throw new ConflictException("Nhóm đã có project");

        await EnsureComponentsUsableAsync(request.Components, ct);
        await LabSplit.EnsureOnClassLabListAsync(_uow, team.ClassId, request.Components.Select(c => c.ComponentId).ToList(), ct);

        var now = DateTime.UtcNow;
        var project = new Project
        {
            Title = request.Title.Trim(),
            Description = CleanText(request.Description),
            OwnerId = userId,
            ClassId = team.ClassId,
            TeamId = teamId,
            Status = ProjectStatuses.Draft,
            CreatedAt = now,
            UpdatedAt = now,
        };
        foreach (var line in request.Components)
            project.ProjectComponents.Add(ToProjectComponent(line));
        foreach (var item in request.SelfSuppliedItems)
            project.ProjectSelfSuppliedItems.Add(ToSelfSuppliedItem(item, now));

        var created = await TeamMutationLock.RunAsync(_uow, team, async token =>
        {
            var current = await TeamMutationLock.ReadAsync(_uow, teamId, token);
            if (current.LeaderId != studentId)
                throw new ConflictException(TeamMutationLock.ChangedMessage);
            await EnsureStudyingAsync(current.ClassId, studentId, token);
            if (await _uow.Repository<TeamMember>().QueryNoTracking()
                    .AnyAsync(m => m.TeamId == teamId && m.Status == TeamMemberStatuses.Pending, token))
                throw new ConflictException("Nhóm vẫn còn lời mời đang chờ trả lời, hãy hủy hoặc chờ các bạn trả lời trước khi đăng ký đề tài");
            await TeamFormationGate.EnsureReadyForProjectAsync(_uow, current.ClassId, teamId, token);
            var trackedTeam = await _uow.Repository<Team>().Query().SingleAsync(t => t.TeamId == teamId, token);
            if (trackedTeam.PendingLeaderId != null)
            {
                trackedTeam.PendingLeaderId = null;
                trackedTeam.LeaderTransferRequestedAt = null;
                trackedTeam.UpdatedAt = now;
            }
            try
            {
                await _uow.Repository<Project>().AddAsync(project, token);
                await _uow.SaveChangesAsync(token);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                               {
                                                   SqlState: PostgresErrorCodes.UniqueViolation,
                                                   ConstraintName: TeamProjectUniqueConstraint,
                                               })
            {
                throw new ConflictException("Nhóm đã có project");
            }

            return await GetProjectByIdAsync(project.ProjectId, token);
        }, ct);

        await _changes.ProjectChangedAsync(created.ProjectId);

        return created;
    }

    public async Task<ProjectDetailResponse> UpdateProjectAsync(
        Guid projectId, UpdateProjectRequest request, CancellationToken ct = default)
    {
        var project = await GetProjectForLeaderAsync(projectId, ct);
        if (!ProjectStatuses.Editable.Contains(project.Status))
            throw new ConflictException(NotEditableMessage);

        var components = request.Components!;
        await EnsureComponentsUsableAsync(components, ct);

        var savedIds = await _uow.Repository<ProjectComponent>().QueryNoTracking()
            .Where(pc => pc.ProjectId == projectId)
            .Select(pc => pc.ComponentId)
            .ToListAsync(ct);
        var addedIds = components.Select(c => c.ComponentId).Where(id => !savedIds.Contains(id)).ToList();
        await LabSplit.EnsureOnClassLabListAsync(_uow, project.ClassId, addedIds, ct);

        var title = request.Title.Trim();
        var description = CleanText(request.Description);
        var now = DateTime.UtcNow;

        await using var tx = await _uow.BeginTransactionAsync(ct);

        var updated = await _uow.Repository<Project>().Query()
            .Where(p => p.ProjectId == projectId && ProjectStatuses.Editable.Contains(p.Status))
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Title, title)
                .SetProperty(p => p.Description, description)
                .SetProperty(p => p.UpdatedAt, now), ct);
        if (updated == 0)
            throw new ConflictException(NotEditableMessage);

        await _uow.Repository<ProjectComponent>().Query()
            .Where(pc => pc.ProjectId == projectId)
            .ExecuteDeleteAsync(ct);

        var projectComponents = _uow.Repository<ProjectComponent>();
        foreach (var line in components)
        {
            var projectComponent = ToProjectComponent(line);
            projectComponent.ProjectId = projectId;
            await projectComponents.AddAsync(projectComponent, ct);
        }

        await _uow.Repository<ProjectSelfSuppliedItem>().Query()
            .Where(i => i.ProjectId == projectId)
            .ExecuteDeleteAsync(ct);

        var selfSuppliedItems = _uow.Repository<ProjectSelfSuppliedItem>();
        foreach (var item in request.SelfSuppliedItems!)
        {
            var selfSuppliedItem = ToSelfSuppliedItem(item, now);
            selfSuppliedItem.ProjectId = projectId;
            await selfSuppliedItems.AddAsync(selfSuppliedItem, ct);
        }

        await _uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await _changes.ProjectChangedAsync(projectId);

        return await GetProjectByIdAsync(projectId, ct);
    }

    public async Task<ProjectDetailResponse> UpdateProjectLinksAsync(
        Guid projectId, UpdateProjectLinksRequest request, CancellationToken ct = default)
    {
        var project = await GetProjectForLeaderAsync(projectId, ct);
        if (project.Status != ProjectStatuses.Approved)
            throw new ConflictException("Chỉ đề tài đã được duyệt mới có thể cập nhật bài nộp cuối kỳ");
        if (project.FinalStatus != null && FinalSubmissionStatuses.Locked.Contains(project.FinalStatus))
            throw new ConflictException("Bài nộp đang chờ hoặc đã được xác nhận, không sửa đường dẫn được");

        var result = await MutateFinalContentAsync(projectId, p =>
        {
            p.GithubUrl = CleanText(request.GithubUrl);
            p.SlideUrl = CleanText(request.SlideUrl);
            p.DemoVideoUrl = CleanText(request.DemoVideoUrl);
        }, _ => null, "Bài nộp đang chờ hoặc đã được xác nhận, không sửa link được", null, ct);
        return result.Response;
    }

    public async Task<ProjectDetailResponse> UploadReportAsync(
        Guid projectId, UploadProjectReportRequest request, CancellationToken ct = default)
    {
        await GetProjectForFinalFilesAsync(projectId, ct);

        StoredFile stored;
        await using (var content = request.File.OpenReadStream())
        {
            stored = await _fileStorage.UploadPdfAsync(content, request.File.FileName, ReportStorageFolder, ct);
        }

        var cleanupAllowed = true;
        try
        {
            var result = await MutateFinalContentAsync(projectId, p =>
            {
                p.ReportUrl = stored.Url;
                p.ReportStorageKey = stored.Key;
            }, p => p.ReportStorageKey, "Bài nộp đang chờ hoặc đã được xác nhận, không sửa file được",
                allowed => cleanupAllowed = allowed, ct);
            if (result.OldKey is not null && result.OldKey != stored.Key)
                await TryDeleteStoredFileAsync(result.OldKey, isZip: false);
            return result.Response;
        }
        catch
        {
            if (cleanupAllowed)
                await TryDeleteStoredFileAsync(stored.Key, isZip: false);
            else
                _logger.LogWarning("Deferred cleanup of PDF {StorageKey} for project {ProjectId}; commit may have succeeded", stored.Key, projectId);
            throw;
        }
    }

    public async Task<ProjectDetailResponse> DeleteReportAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await GetProjectForFinalFilesAsync(projectId, ct);
        if (project.ReportUrl == null)
            throw new NotFoundException("Project chưa có file báo cáo");

        var result = await MutateFinalContentAsync(projectId, p =>
        {
            if (p.ReportUrl is null)
                throw new NotFoundException("Project chưa có file báo cáo");
            p.ReportUrl = null;
            p.ReportStorageKey = null;
        }, p => p.ReportStorageKey, "Bài nộp đang chờ hoặc đã được xác nhận, không sửa file được", null, ct);
        if (result.OldKey is not null)
            await TryDeleteStoredFileAsync(result.OldKey, isZip: false);
        return result.Response;
    }

    public async Task<ProjectDetailResponse> UploadSourceCodeAsync(
        Guid projectId, UploadProjectSourceCodeRequest request, CancellationToken ct = default)
    {
        await GetProjectForFinalFilesAsync(projectId, ct);

        StoredFile stored;
        await using (var content = request.File.OpenReadStream())
        {
            stored = await _fileStorage.UploadZipAsync(content, request.File.FileName, SourceCodeStorageFolder, ct);
        }

        var cleanupAllowed = true;
        try
        {
            var result = await MutateFinalContentAsync(projectId, p =>
            {
                p.SourceCodeUrl = stored.Url;
                p.SourceCodeStorageKey = stored.Key;
            }, p => p.SourceCodeStorageKey, "Bài nộp đang chờ hoặc đã được xác nhận, không sửa file được",
                allowed => cleanupAllowed = allowed, ct);
            if (result.OldKey is not null && result.OldKey != stored.Key)
                await TryDeleteStoredFileAsync(result.OldKey, isZip: true);
            return result.Response;
        }
        catch
        {
            if (cleanupAllowed)
                await TryDeleteStoredFileAsync(stored.Key, isZip: true);
            else
                _logger.LogWarning("Deferred cleanup of ZIP {StorageKey} for project {ProjectId}; commit may have succeeded", stored.Key, projectId);
            throw;
        }
    }

    public async Task<ProjectDetailResponse> DeleteSourceCodeAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await GetProjectForFinalFilesAsync(projectId, ct);
        if (project.SourceCodeUrl == null)
            throw new NotFoundException("Project chưa có file mã nguồn");

        var result = await MutateFinalContentAsync(projectId, p =>
        {
            if (p.SourceCodeUrl is null)
                throw new NotFoundException("Project chưa có file mã nguồn");
            p.SourceCodeUrl = null;
            p.SourceCodeStorageKey = null;
        }, p => p.SourceCodeStorageKey, "Bài nộp đang chờ hoặc đã được xác nhận, không sửa file được", null, ct);
        if (result.OldKey is not null)
            await TryDeleteStoredFileAsync(result.OldKey, isZip: true);
        return result.Response;
    }

    /// <summary>No-tracking preflight; the write reloads a tracked row only after taking the final-content guard.</summary>
    private async Task<Project> GetProjectForFinalFilesAsync(Guid projectId, CancellationToken ct)
    {
        await GetProjectForLeaderAsync(projectId, ct);

        var project = await _uow.Repository<Project>().QueryNoTracking()
                          .FirstOrDefaultAsync(p => p.ProjectId == projectId, ct)
                      ?? throw new NotFoundException("Không tìm thấy đề tài");
        if (project.Status != ProjectStatuses.Approved)
            throw new ConflictException("Chỉ đề tài đã được duyệt mới có thể cập nhật bài nộp cuối kỳ");
        if (project.FinalStatus != null && FinalSubmissionStatuses.Locked.Contains(project.FinalStatus))
            throw new ConflictException("Bài nộp đang chờ hoặc đã được xác nhận, không sửa tệp được");

        return project;
    }

    /// <summary>Serializes final-content writes with SubmitFinal on the Project row, without holding locks during storage I/O.</summary>
    private async Task<(ProjectDetailResponse Response, string? OldKey)> MutateFinalContentAsync(
        Guid projectId, Action<Project> change, Func<Project, string?> previousKey, string lockedMessage,
        Action<bool>? setCleanupAllowed, CancellationToken ct)
    {
        await using var transaction = await _uow.BeginTransactionAsync(ct);
        var commitStarted = false;
        try
        {
            var affected = await _uow.Repository<Project>().Query()
                .Where(p => p.ProjectId == projectId &&
                            (p.FinalStatus == null || !FinalSubmissionStatuses.Locked.Contains(p.FinalStatus)))
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.UpdatedAt, p => p.UpdatedAt), ct);
            if (affected == 0)
            {
                if (!await _uow.Repository<Project>().QueryNoTracking().AnyAsync(p => p.ProjectId == projectId, ct))
                    throw new NotFoundException("Không tìm thấy project");
                throw new ConflictException(lockedMessage);
            }

            await GetProjectForLeaderAsync(projectId, ct);
            var project = await _uow.Repository<Project>().Query().SingleAsync(p => p.ProjectId == projectId, ct);
            if (project.Status != ProjectStatuses.Approved)
                throw new ConflictException("Chỉ đề tài đã được duyệt mới có thể cập nhật bài nộp cuối kỳ");
            var oldKey = previousKey(project);
            change(project);
            project.UpdatedAt = DateTime.UtcNow;
            await _uow.SaveChangesAsync(ct);
            var response = await GetProjectByIdAsync(projectId, ct);
            commitStarted = true;
            setCleanupAllowed?.Invoke(false);
            await transaction.CommitAsync(ct);
            return (response, oldKey);
        }
        catch (Exception ex)
        {
            if (!commitStarted || IsFinalContentTransactionAborted(ex))
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    setCleanupAllowed?.Invoke(true);
                }
                catch (Exception rollbackError)
                {
                    setCleanupAllowed?.Invoke(false);
                    _logger.LogError(rollbackError, "Could not confirm rollback for project {ProjectId}", projectId);
                }
            }
            else
            {
                setCleanupAllowed?.Invoke(false);
                _logger.LogError(ex, "Commit outcome requires verification for project {ProjectId}", projectId);
            }

            if (ex is DbUpdateConcurrencyException || IsFinalContentTransactionAborted(ex))
                throw new ConflictException(StatusChangedMessage);
            throw;
        }
    }

    private static bool IsFinalContentTransactionAborted(Exception exception)
    {
        var postgres = exception as PostgresException ?? exception.InnerException as PostgresException;
        return postgres?.SqlState is PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure;
    }

    /// <summary>Best-effort delete of a stored file; a failure is only logged so the request still succeeds.</summary>
    private async Task TryDeleteStoredFileAsync(string key, bool isZip)
    {
        try
        {
            if (isZip)
                await _fileStorage.DeleteZipAsync(key);
            else
                await _fileStorage.DeleteAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete stored file {StorageKey}", key);
        }
    }

    public async Task<BorrowPreviewResponse> PreviewBorrowAsync(
        Guid projectId, BorrowPreviewRequest request, CancellationToken ct = default)
    {
        var project = await GetProjectForLeaderAsync(projectId, ct);

        var requested = request.Components
            .GroupBy(c => c.ComponentId)
            .Select(g => new ProjectComponentRequest { ComponentId = g.Key, Quantity = g.Sum(c => c.Quantity) })
            .ToList();
        if (requested.Count == 0)
        {
            requested = await _uow.Repository<ProjectComponent>().QueryNoTracking()
                .Where(pc => pc.ProjectId == projectId)
                .Select(pc => new ProjectComponentRequest { ComponentId = pc.ComponentId, Quantity = pc.Quantity })
                .ToListAsync(ct);
        }

        var result = new BorrowPreviewResponse();
        if (requested.Count == 0)
            return result;

        var ids = requested.Select(r => r.ComponentId).ToList();
        var components = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => ids.Contains(c.ComponentId))
            .Select(c => new { c.ComponentId, Code = c.ShortCode ?? c.ComponentCode, c.ComponentName, c.Unit, c.IsActive })
            .ToDictionaryAsync(c => c.ComponentId, ct);
        if (components.Count != ids.Count)
            throw new NotFoundException("Không tìm thấy linh kiện");

        var inactive = components.Values.Where(c => !c.IsActive).Select(c => c.ComponentName).ToList();
        if (inactive.Count > 0)
        {
            result.Problem = $"Linh kiện đã ngừng sử dụng: {string.Join(", ", inactive)}";
            return result;
        }

        List<LabSplit.LabLines> split;
        try
        {
            split = await LabSplit.SplitAsync(_uow, project.ClassId,
                requested.Select(r => new LabSplit.Line(r.ComponentId, components[r.ComponentId].ComponentName, r.Quantity)).ToList(), ct);
        }
        catch (BadRequestException ex)
        {
            result.Problem = ex.Message;
            return result;
        }

        var roomIds = split.Select(s => s.RoomId).ToList();
        var roomNames = await _uow.Repository<LabRoom>().QueryNoTracking()
            .Where(r => roomIds.Contains(r.RoomId))
            .ToDictionaryAsync(r => r.RoomId, r => r.RoomName, ct);

        foreach (var lab in split)
        {
            result.Labs.Add(new BorrowPreviewLabResponse
            {
                RoomId = lab.RoomId,
                RoomCode = lab.RoomCode,
                RoomName = roomNames.GetValueOrDefault(lab.RoomId) ?? string.Empty,
                Lines = lab.Lines
                    .Select(l => new BorrowPreviewLineResponse
                    {
                        ComponentId = l.ComponentId,
                        ComponentCode = components[l.ComponentId].Code,
                        ComponentName = l.ComponentName,
                        Unit = components[l.ComponentId].Unit,
                        Quantity = l.Quantity,
                    })
                    .OrderBy(l => l.ComponentName)
                    .ToList(),
            });
        }
        return result;
    }

    public async Task<ProjectDetailResponse> SubmitProjectAsync(
        Guid projectId, SubmitProjectRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var project = await GetProjectForLeaderAsync(projectId, ct);
        var team = await TeamMutationLock.ReadAsync(_uow, project.TeamId!.Value, ct);
        if (!ProjectStatuses.Editable.Contains(project.Status))
            throw new ConflictException("Project đã được gửi duyệt hoặc đã được duyệt");

        var now = DateTime.UtcNow;
        var lecturerId = await _uow.Repository<Class>().QueryNoTracking()
            .Where(c => c.ClassId == project.ClassId && c.Instructor != null)
            .Select(c => (Guid?)c.Instructor!.UserId)
            .FirstOrDefaultAsync(ct);
        if (lecturerId == null)
            throw new BadRequestException("Lớp chưa có giảng viên phụ trách nên chưa gửi duyệt được");

        var borrowRequests = new List<BorrowRequest>();
        var attempt = 1;
        while (true)
        {
            try
            {
                await TeamMutationLock.RunAsync(_uow, team, async token =>
                {
                    await GetProjectForLeaderAsync(projectId, token);

                    var updated = await _uow.Repository<Project>().Query()
                        .Where(p => p.ProjectId == projectId && ProjectStatuses.Editable.Contains(p.Status))
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(p => p.Status, ProjectStatuses.Submitted)
                            .SetProperty(p => p.SubmittedAt, now)
                            .SetProperty(p => p.ReviewedBy, (Guid?)null)
                            .SetProperty(p => p.ReviewedAt, (DateTime?)null)
                            .SetProperty(p => p.ReviewComment, (string?)null)
                            .SetProperty(p => p.UpdatedAt, now), token);
                    if (updated == 0)
                        throw new ConflictException(StatusChangedMessage);

                    if (borrowRequests.Count == 0)
                    {
                        var lines = await LoadSubmitLinesAsync(projectId, token);
                        if (lines.Count > 0)
                        {
                            await EnsureNoOverdueBorrowAsync(userId, project.TeamId!.Value, now, token);
                            var split = await LabSplit.SplitAsync(_uow, project.ClassId,
                                lines.Select(l => new LabSplit.Line(l.ComponentId, l.ComponentName, l.Quantity)).ToList(), token);
                            var dueDate = await BorrowDeadline.GetDueDateForNewRequestAsync(_uow, project.ClassId, token);
                            var codes = await GenerateRequestCodesAsync(now, split.Count, token);
                            for (var i = 0; i < split.Count; i++)
                            {
                                borrowRequests.Add(NewBorrowRequest(split[i], codes[i], userId, project,
                                    $"Mượn linh kiện cho project: {project.Title}", now, dueDate));
                            }
                            foreach (var borrowRequest in borrowRequests)
                                await _uow.Repository<BorrowRequest>().AddAsync(borrowRequest, token);
                        }
                    }
                    await _uow.SaveChangesAsync(token);
                    return true;
                }, ct);
                break;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                               {
                                                   SqlState: PostgresErrorCodes.UniqueViolation,
                                                   ConstraintName: RequestCodeUniqueConstraint,
                                               } && attempt < MaxCodeAttempts)
            {
                attempt++;
                var codes = await GenerateRequestCodesAsync(now, borrowRequests.Count, ct);
                for (var i = 0; i < borrowRequests.Count; i++)
                    borrowRequests[i].RequestCode = codes[i];
            }
        }

        if (borrowRequests.Count > 0)
        {
            foreach (var borrowRequest in borrowRequests)
            {
                await _notifier.SubmittedAsync(borrowRequest.BorrowRequestId, ct);
                await _changes.BorrowRequestChangedAsync(borrowRequest.BorrowRequestId);
            }
        }
        else
        {
            await _projectNotifier.SubmittedAsync(projectId, ct);
            await _changes.ProjectChangedAsync(projectId);
        }

        return await GetProjectByIdAsync(projectId, ct);
    }

    public async Task<BorrowDeadlineResponse> GetBorrowDeadlineAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await GetProjectForLeaderAsync(projectId, ct);
        var deadline = await BorrowDeadline.GetAsync(_uow, project.ClassId, ct);
        var maxTimes = await BorrowDeadline.GetSupplementaryMaxTimesAsync(_uow, ct);
        var usedCount = await CountSupplementarySubmissionsAsync(projectId, ct);
        var remainingCount = Math.Max(0, maxTimes - usedCount);

        return new BorrowDeadlineResponse
        {
            DueDate = deadline.DueDate,
            BorrowCloseDate = deadline.BorrowCloseDate,
            SemesterCode = deadline.SemesterCode,
            DaysLeft = deadline.DaysLeft,
            DaysLeftToBorrow = deadline.DaysLeftToBorrow,
            CutoffDaysBeforeDue = deadline.CutoffDaysBeforeDue,
            CanBorrow = deadline.CanBorrow,
            SupplementaryOpenDate = project.Status == ProjectStatuses.Approved ? project.ReviewedAt : null,
            SupplementaryUsedCount = usedCount,
            SupplementaryMaxTimes = maxTimes,
            SupplementaryRemainingCount = remainingCount,
            CanSupplementaryBorrow = deadline.CanBorrow && project.Status == ProjectStatuses.Approved && remainingCount > 0,
        };
    }

    public async Task<ProjectDetailResponse> SubmitSupplementaryBorrowAsync(
        Guid projectId, SupplementaryBorrowRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var project = await GetProjectForLeaderAsync(projectId, ct);
        var team = await TeamMutationLock.ReadAsync(_uow, project.TeamId!.Value, ct);
        if (project.Status != ProjectStatuses.Approved)
            throw new ConflictException("Chỉ mượn thêm được khi project đã được duyệt");
        if (project.FinalStatus != null && FinalSubmissionStatuses.Locked.Contains(project.FinalStatus))
            throw new ConflictException("Đã nộp bài cuối, không mượn thêm được");

        var now = DateTime.UtcNow;
        await EnsureNoOverdueBorrowAsync(userId, project.TeamId!.Value, now, ct);
        await EnsureComponentsUsableAsync(request.Components, ct);
        var lines = await LoadRequestLinesAsync(request.Components, ct);

        await LabSplit.EnsureOnClassLabListAsync(_uow, project.ClassId, request.Components.Select(c => c.ComponentId).ToList(), ct);
        var dueDate = await BorrowDeadline.GetDueDateForNewRequestAsync(_uow, project.ClassId, ct);

        var lecturerId = await _uow.Repository<Class>().QueryNoTracking()
            .Where(c => c.ClassId == project.ClassId && c.Instructor != null)
            .Select(c => (Guid?)c.Instructor!.UserId)
            .FirstOrDefaultAsync(ct);
        if (lecturerId == null)
            throw new BadRequestException("Lớp chưa có giảng viên phụ trách nên chưa gửi duyệt được");

        var purpose = $"{BorrowPurposes.SupplementaryPrefix} {project.Title}. Lý do: {request.Reason.Trim()}";

        var borrowRequests = new List<BorrowRequest>();
        var attempt = 1;
        while (true)
        {
            try
            {
                await TeamMutationLock.RunAsync(_uow, team, async token =>
                {
                    await GetProjectForLeaderAsync(projectId, token);

                    var locked = await _uow.Repository<Project>().Query()
                        .Where(p => p.ProjectId == projectId
                                    && p.Status == ProjectStatuses.Approved
                                    && (p.FinalStatus == null || !FinalSubmissionStatuses.Locked.Contains(p.FinalStatus)))
                        .ExecuteUpdateAsync(s => s.SetProperty(p => p.UpdatedAt, now), token);
                    if (locked == 0)
                        throw new ConflictException(StatusChangedMessage);

                    if (borrowRequests.Count == 0)
                    {
                        var hasPending = await _uow.Repository<BorrowRequest>().QueryNoTracking()
                            .AnyAsync(r => r.ProjectId == projectId && r.Status == BorrowRequestStatuses.Pending, token);
                        if (hasPending)
                            throw new ConflictException("Nhóm đang có đơn mượn thêm chờ duyệt");

                        var maxTimes = await BorrowDeadline.GetSupplementaryMaxTimesAsync(_uow, token);
                        if (maxTimes == 0)
                            throw new ConflictException("Hệ thống hiện đang khóa chức năng mượn thêm linh kiện");
                        var usedCount = await CountSupplementarySubmissionsAsync(projectId, token);
                        if (usedCount >= maxTimes)
                            throw new ConflictException($"Đề tài đã sử dụng hết {maxTimes}/{maxTimes} lượt gửi đơn mượn thêm");

                        var split = await LabSplit.SplitAsync(_uow, project.ClassId,
                            lines.Select(l => new LabSplit.Line(l.ComponentId, l.ComponentName, l.Quantity)).ToList(), token);
                        var codes = await GenerateRequestCodesAsync(now, split.Count, token);
                        for (var i = 0; i < split.Count; i++)
                            borrowRequests.Add(NewBorrowRequest(split[i], codes[i], userId, project, purpose, now, dueDate));
                        foreach (var borrowRequest in borrowRequests)
                            await _uow.Repository<BorrowRequest>().AddAsync(borrowRequest, token);
                    }
                    await _uow.SaveChangesAsync(token);
                    return true;
                }, ct);
                break;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                               {
                                                   SqlState: PostgresErrorCodes.UniqueViolation,
                                                   ConstraintName: RequestCodeUniqueConstraint,
                                               } && attempt < MaxCodeAttempts)
            {
                attempt++;
                var codes = await GenerateRequestCodesAsync(now, borrowRequests.Count, ct);
                for (var i = 0; i < borrowRequests.Count; i++)
                    borrowRequests[i].RequestCode = codes[i];
            }
        }

        foreach (var borrowRequest in borrowRequests)
        {
            await _notifier.SubmittedAsync(borrowRequest.BorrowRequestId, ct);
            await _changes.BorrowRequestChangedAsync(borrowRequest.BorrowRequestId);
        }

        return await GetProjectByIdAsync(projectId, ct);
    }

    public async Task<ProjectDetailResponse> WithdrawSupplementaryBorrowAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await GetProjectForLeaderAsync(projectId, ct);
        if (project.Status != ProjectStatuses.Approved)
            throw new ConflictException("Project không có đơn mượn thêm đang chờ duyệt");

        var cancelled = await _uow.Repository<BorrowRequest>().Query()
            .Where(r => r.ProjectId == projectId
                        && r.Status == BorrowRequestStatuses.Pending
                        && r.Project!.Status == ProjectStatuses.Approved)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, BorrowRequestStatuses.Cancelled), ct);
        if (cancelled == 0)
            throw new ConflictException("Không có đơn mượn thêm đang chờ duyệt hoặc giảng viên vừa xử lý xong");

        await _changes.ProjectChangedAsync(projectId);

        return await GetProjectByIdAsync(projectId, ct);
    }

    public async Task<ProjectDetailResponse> SubmitFinalAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await GetProjectForLeaderAsync(projectId, ct);
        if (project.Status != ProjectStatuses.Approved)
            throw new ConflictException("Chỉ nộp bài được khi project đã được duyệt");
        if (project.ReportUrl == null)
            throw new BadRequestException("Cần tải file báo cáo PDF trước khi nộp");
        if (project.FinalStatus != null && project.FinalStatus != FinalSubmissionStatuses.Returned)
            throw new ConflictException("Bài nộp đang chờ hoặc đã được xác nhận");

        var now = DateTime.UtcNow;
        var updated = await _uow.Repository<Project>().Query()
            .Where(p => p.ProjectId == projectId
                        && p.Status == ProjectStatuses.Approved
                        && p.ReportUrl != null
                        && (p.FinalStatus == null || p.FinalStatus == FinalSubmissionStatuses.Returned))
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.FinalStatus, FinalSubmissionStatuses.Pending)
                .SetProperty(p => p.FinalSubmittedAt, now)
                .SetProperty(p => p.FinalReviewedBy, (Guid?)null)
                .SetProperty(p => p.FinalReviewedAt, (DateTime?)null)
                .SetProperty(p => p.FinalComment, (string?)null)
                .SetProperty(p => p.UpdatedAt, now), ct);
        if (updated == 0)
            throw new ConflictException(StatusChangedMessage);

        await _projectNotifier.FinalSubmittedAsync(projectId, ct);
        await _changes.ProjectChangedAsync(projectId);

        return await GetProjectByIdAsync(projectId, ct);
    }

    public Task<PagedResult<PendingFinalSubmissionResponse>> GetPendingFinalSubmissionsAsync(
        FinalSubmissionQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var projects = _uow.Repository<Project>().QueryNoTracking()
            .Where(p => p.FinalStatus == FinalSubmissionStatuses.Pending);

        if (!_currentUser.IsInRole(RoleNames.Admin))
            projects = projects.Where(p => p.Class != null && p.Class.Instructor != null && p.Class.Instructor.UserId == userId);

        if (query.ClassId.HasValue)
            projects = projects.Where(p => p.ClassId == query.ClassId.Value);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            projects = projects.Where(p => p.Title.ToLower().Contains(keyword)
                                        || (p.Team != null && p.Team.TeamName.ToLower().Contains(keyword)));
        }

        var result = projects
            .OrderBy(p => p.FinalSubmittedAt).ThenBy(p => p.ProjectId)
            .Select(p => new PendingFinalSubmissionResponse
            {
                ProjectId = p.ProjectId,
                Title = p.Title,
                TeamName = p.Team != null ? p.Team.TeamName : null,
                ClassCode = p.Class != null ? p.Class.ClassCode : null,
                LeaderName = p.Team != null ? p.Team.Leader.User.FullName : null,
                GithubUrl = p.GithubUrl,
                SlideUrl = p.SlideUrl,
                DemoVideoUrl = p.DemoVideoUrl,
                ReportUrl = p.ReportUrl,
                SourceCodeUrl = p.SourceCodeUrl,
                FinalSubmittedAt = p.FinalSubmittedAt,
            });

        return PagedResult<PendingFinalSubmissionResponse>.CreateAsync(result, paging, ct);
    }

    public Task<ProjectDetailResponse> ApproveFinalAsync(
        Guid projectId, ApproveFinalSubmissionRequest request, CancellationToken ct = default)
        => ReviewFinalAsync(projectId, FinalSubmissionStatuses.Accepted, CleanText(request.Comment), ct);

    public Task<ProjectDetailResponse> RejectFinalAsync(
        Guid projectId, RejectFinalSubmissionRequest request, CancellationToken ct = default)
        => ReviewFinalAsync(projectId, FinalSubmissionStatuses.Returned, CleanText(request.Comment), ct);

    public async Task<ProjectDetailResponse> WithdrawProjectAsync(Guid projectId, CancellationToken ct = default)
    {
        var project = await GetProjectForLeaderAsync(projectId, ct);
        if (project.Status != ProjectStatuses.Submitted)
            throw new ConflictException("Chỉ rút lại được project đang chờ duyệt");

        var now = DateTime.UtcNow;

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await _uow.Repository<BorrowRequest>().Query()
            .Where(r => r.ProjectId == projectId && r.Status == BorrowRequestStatuses.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, BorrowRequestStatuses.Cancelled), ct);

        var updated = await _uow.Repository<Project>().Query()
            .Where(p => p.ProjectId == projectId && p.Status == ProjectStatuses.Submitted)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, ProjectStatuses.Draft)
                .SetProperty(p => p.SubmittedAt, (DateTime?)null)
                .SetProperty(p => p.UpdatedAt, now), ct);
        if (updated == 0)
            throw new ConflictException(StatusChangedMessage);

        await tx.CommitAsync(ct);

        await _changes.ProjectChangedAsync(projectId);

        return await GetProjectByIdAsync(projectId, ct);
    }

    /// <summary>
    /// Admin sees every project; others see their team's, their classes', and the ones they approve.
    /// A Draft is still the team's work in progress: only its team sees it, not the class lecturer or approvers.
    /// </summary>
    private IQueryable<Project> VisibleProjects()
    {
        var projects = _uow.Repository<Project>().QueryNoTracking();
        if (_currentUser.IsInRole(RoleNames.Admin))
            return projects;

        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        return projects.Where(p =>
            (p.Team != null && (p.Team.Leader.UserId == userId
                                || p.Team.TeamMembers.Any(tm => tm.Student.UserId == userId
                                                                && tm.Status == TeamMemberStatuses.Accepted)))
            || (p.Status != ProjectStatuses.Draft
                && ((p.Class != null && p.Class.Instructor != null && p.Class.Instructor.UserId == userId)
                    || (p.Class == null && p.Team != null && p.Team.Class != null && p.Team.Class.Instructor != null && p.Team.Class.Instructor.UserId == userId))));
    }

    /// <summary>
    /// Only the lecturer of the project's class decides a Pending final submission (an Admin cannot stand in: grading the
    /// final work is the lecturer's job). The UPDATE only
    /// matches while it is still Pending, so when two reviewers race only the first one wins.
    /// </summary>
    private async Task<ProjectDetailResponse> ReviewFinalAsync(
        Guid projectId, string newStatus, string? comment, CancellationToken ct)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var project = await _uow.Repository<Project>().QueryNoTracking()
                          .Where(p => p.ProjectId == projectId)
                          .Select(p => new
                          {
                              p.FinalStatus,
                              LecturerUserId = p.Class != null && p.Class.Instructor != null
                                  ? (Guid?)p.Class.Instructor.UserId
                                  : null,
                          })
                          .FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Không tìm thấy project");

        if (project.LecturerUserId != userId)
            throw new ForbiddenException("Chỉ giảng viên của lớp được xác nhận bài nộp này");
        if (project.FinalStatus != FinalSubmissionStatuses.Pending)
            throw new ConflictException("Bài nộp đã được xử lý hoặc chưa được nộp");

        if (newStatus == FinalSubmissionStatuses.Accepted)
        {
            var openRequests = await _uow.Repository<BorrowRequest>().QueryNoTracking()
                .CountAsync(r => r.ProjectId == projectId && UnreturnedBorrowStatuses.Contains(r.Status), ct);
            if (openRequests > 0)
                throw new ConflictException(
                    $"Nhóm còn {openRequests} đơn mượn chưa trả xong (hoặc chưa nhận đồ). Nhóm cần trả hết linh kiện cho lab trước khi xác nhận bài nộp cuối kỳ");
        }

        var now = DateTime.UtcNow;
        var updated = await _uow.Repository<Project>().Query()
            .Where(p => p.ProjectId == projectId && p.FinalStatus == FinalSubmissionStatuses.Pending)
            .ExecuteUpdateAsync(s => s
                .SetProperty(p => p.FinalStatus, newStatus)
                .SetProperty(p => p.FinalReviewedBy, userId)
                .SetProperty(p => p.FinalReviewedAt, now)
                .SetProperty(p => p.FinalComment, comment)
                .SetProperty(p => p.UpdatedAt, now), ct);
        if (updated == 0)
            throw new ConflictException("Bài nộp đã được xử lý");

        var finalAction = newStatus == FinalSubmissionStatuses.Accepted
            ? AuditActions.ApproveFinal
            : AuditActions.RejectFinal;
        await _auditLogger.AddAsync(finalAction, nameof(Project), projectId.ToString(),
            newValue: new { Status = newStatus, Comment = comment }, ct: ct);
        await _uow.SaveChangesAsync(ct);

        await _projectNotifier.FinalReviewedAsync(projectId, ct);
        await _changes.ProjectChangedAsync(projectId);

        return await GetProjectByIdAsync(projectId, ct);
    }

    private async Task<Guid> GetCurrentStudentIdAsync(Guid userId, CancellationToken ct)
    {
        var studentId = await _uow.Repository<StudentProfile>().QueryNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => (Guid?)s.StudentProfileId)
            .FirstOrDefaultAsync(ct);
        if (studentId == null)
            throw new ForbiddenException("Chỉ sinh viên (nhóm trưởng) được thao tác với project");

        return studentId.Value;
    }

    /// <summary>The project, after checking that the current user leads its team and still studies in the class.</summary>
    private async Task<Project> GetProjectForLeaderAsync(Guid projectId, CancellationToken ct)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var project = await _uow.Repository<Project>().QueryNoTracking()
                          .Include(p => p.Team)
                          .FirstOrDefaultAsync(p => p.ProjectId == projectId, ct)
                      ?? throw new NotFoundException("Không tìm thấy project");

        var studentId = await GetCurrentStudentIdAsync(userId, ct);
        if (project.Team == null || project.Team.LeaderId != studentId)
            throw new ForbiddenException("Chỉ nhóm trưởng được sửa hoặc gửi duyệt project");
        await EnsureStudyingAsync(project.Team.ClassId, studentId, ct);

        return project;
    }

    private async Task EnsureStudyingAsync(Guid classId, Guid studentId, CancellationToken ct)
    {
        var studying = await _uow.Repository<ClassStudent>().QueryNoTracking()
            .AnyAsync(cs => cs.ClassId == classId && cs.StudentId == studentId
                                                  && cs.Status == ClassStudentStatuses.Studying, ct);
        if (!studying)
            throw new ForbiddenException("Bạn không còn học lớp của nhóm này");
    }

    private async Task EnsureComponentsUsableAsync(List<ProjectComponentRequest> lines, CancellationToken ct)
    {
        if (lines.Count == 0)
            return;

        var ids = lines.Select(l => l.ComponentId).ToList();
        var components = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => ids.Contains(c.ComponentId))
            .Select(c => new { c.ComponentId, c.ComponentName, c.IsActive })
            .ToListAsync(ct);

        if (components.Count != ids.Count)
            throw new NotFoundException("Không tìm thấy linh kiện");

        var inactive = components.Where(c => !c.IsActive).Select(c => c.ComponentName).ToList();
        if (inactive.Count > 0)
            throw new BadRequestException($"Linh kiện đã ngừng sử dụng: {string.Join(", ", inactive)}");
    }

    private sealed record SubmitLine(Guid ComponentId, string ComponentName, bool IsActive, int Quantity);

    /// <summary>Reads the saved components after the project row is locked, and checks the project can be sent.</summary>
    private async Task<List<SubmitLine>> LoadSubmitLinesAsync(Guid projectId, CancellationToken ct)
    {
        var project = await _uow.Repository<Project>().QueryNoTracking()
            .Where(p => p.ProjectId == projectId)
            .Select(p => new { p.Description })
            .FirstAsync(ct);
        if (string.IsNullOrWhiteSpace(project.Description))
            throw new BadRequestException("Project phải có mô tả trước khi gửi duyệt");

        var lines = await _uow.Repository<ProjectComponent>().QueryNoTracking()
            .Where(pc => pc.ProjectId == projectId)
            .OrderBy(pc => pc.Component.ComponentCode)
            .Select(pc => new SubmitLine(pc.ComponentId, pc.Component.ComponentName,
                pc.Component.IsActive, pc.Quantity))
            .ToListAsync(ct);
        if (lines.Count == 0)
        {
            var hasSelfSupplied = await _uow.Repository<ProjectSelfSuppliedItem>().QueryNoTracking()
                .AnyAsync(i => i.ProjectId == projectId, ct);
            if (!hasSelfSupplied)
                throw new BadRequestException("Project chưa có linh kiện nào, không gửi duyệt được");
        }

        var inactive = lines.Where(l => !l.IsActive).Select(l => l.ComponentName).ToList();
        if (inactive.Count > 0)
            throw new BadRequestException($"Linh kiện đã ngừng sử dụng: {string.Join(", ", inactive)}");

        return lines;
    }

    /// <summary>The lines of a supplementary request, with component names for the stock message.</summary>
    private async Task<List<SubmitLine>> LoadRequestLinesAsync(List<ProjectComponentRequest> requested, CancellationToken ct)
    {
        var ids = requested.Select(l => l.ComponentId).ToList();
        var components = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => ids.Contains(c.ComponentId))
            .Select(c => new { c.ComponentId, c.ComponentCode, c.ComponentName, c.IsActive })
            .ToDictionaryAsync(c => c.ComponentId, ct);

        return requested
            .Select(l => new SubmitLine(l.ComponentId, components[l.ComponentId].ComponentName,
                components[l.ComponentId].IsActive, l.Quantity))
            .OrderBy(l => components[l.ComponentId].ComponentCode)
            .ToList();
    }

    private async Task EnsureNoOverdueBorrowAsync(Guid userId, Guid teamId, DateTime now, CancellationToken ct)
    {
        var overdueBefore = now.AddDays(-1);
        var overdueCode = await _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => (r.RequesterId == userId || (r.Project != null && r.Project.TeamId == teamId))
                        && (r.Status == BorrowRequestStatuses.Overdue
                            || (r.Status == BorrowRequestStatuses.Borrowing && r.DueDate < overdueBefore)))
            .OrderBy(r => r.DueDate)
            .Select(r => r.RequestCode)
            .FirstOrDefaultAsync(ct);

        if (overdueCode != null)
            throw new ConflictException(
                $"Bạn hoặc nhóm đang có đơn mượn quá hạn chưa trả ({overdueCode}), vui lòng hoàn tất trả hoặc xử lý đơn quá hạn trước khi mượn mới");
    }

    private Task<int> CountSupplementarySubmissionsAsync(Guid projectId, CancellationToken ct)
        => _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.ProjectId == projectId
                        && r.Purpose != null
                        && r.Purpose.StartsWith(BorrowPurposes.SupplementaryPrefix)
                        && r.Status != BorrowRequestStatuses.Rejected
                        && r.Status != BorrowRequestStatuses.Cancelled)
            .Select(r => r.RequestDate)
            .Distinct()
            .CountAsync(ct);

    /// <summary>One request per lab: the lines that lab lends, approved by the class lecturer.</summary>
    private static BorrowRequest NewBorrowRequest(
        LabSplit.LabLines lab, string code, Guid userId, Project project, string purpose, DateTime now, DateTime dueDate)
    {
        var borrowRequest = new BorrowRequest
        {
            RequestCode = code,
            RequesterId = userId,
            ClassId = project.ClassId,
            ProjectId = project.ProjectId,
            Purpose = purpose,
            Status = BorrowRequestStatuses.Pending,
            RequestDate = now,
            DueDate = dueDate,
            RoomId = lab.RoomId,
        };
        foreach (var line in lab.Lines)
        {
            borrowRequest.BorrowItems.Add(new BorrowItem
            {
                ComponentId = line.ComponentId,
                Quantity = line.Quantity,
                Status = BorrowItemStatuses.Pending,
            });
        }
        return borrowRequest;
    }

    /// <summary><paramref name="count"/> codes in a row, one per lab request.</summary>
    private async Task<List<string>> GenerateRequestCodesAsync(DateTime now, int count, CancellationToken ct)
    {
        var first = await GenerateRequestCodeAsync(now, ct);
        var prefix = first.Substring(0, first.Length - 3);
        var number = int.Parse(first.Substring(prefix.Length));
        var codes = new List<string>();
        for (var i = 0; i < count; i++)
            codes.Add($"{prefix}{number + i:D3}");
        return codes;
    }

    /// <summary>PM-yyyyMMdd-nnn by Vietnam date: highest number of the day + 1.</summary>
    private async Task<string> GenerateRequestCodeAsync(DateTime now, CancellationToken ct)
    {
        var prefix = $"PM-{now.Add(VietnamUtcOffset):yyyyMMdd}-";
        var todayCodes = await _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.RequestCode.StartsWith(prefix))
            .Select(r => r.RequestCode)
            .ToListAsync(ct);

        var maxNumber = 0;
        foreach (var code in todayCodes)
        {
            if (int.TryParse(code.Substring(prefix.Length), out var number) && number > maxNumber)
                maxNumber = number;
        }

        return $"{prefix}{maxNumber + 1:D3}";
    }

    private static ProjectComponent ToProjectComponent(ProjectComponentRequest line) => new()
    {
        ComponentId = line.ComponentId,
        Quantity = line.Quantity,
        Note = CleanText(line.Note),
    };

    private static ProjectSelfSuppliedItem ToSelfSuppliedItem(SelfSuppliedItemRequest item, DateTime now) => new()
    {
        ItemName = item.ItemName.Trim(),
        Quantity = item.Quantity,
        Note = CleanText(item.Note),
        CreatedAt = now,
    };

    private static string? CleanText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        return text.Trim();
    }
}
