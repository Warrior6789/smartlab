using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Borrowing;
using SmartLab.BLL.DTOs.IssueReports;
using SmartLab.BLL.External.Ai;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.External.Storage;
using SmartLab.BLL.Interfaces.AuditLogs;
using SmartLab.BLL.Interfaces.Borrowing;
using SmartLab.BLL.Interfaces.IssueReports;
using SmartLab.BLL.Interfaces.Notifications;
using SmartLab.BLL.Mappings.Borrowing;
using SmartLab.BLL.Services.Inventory;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Borrowing;

/// <summary>
/// Borrowing after the lecturer approved (see ProjectReviewService): every line comes from the request's own lab (labs
/// never pass components to each other), its staff check the goods (Approved → Ready), the student picks everything up
/// with a photo of the components and the student card (Ready → Borrowing), and returns at that lab, possibly in several
/// times (→ Returned). A unit that breaks during the loan can be swapped: the broken one is retired and a Pending
/// replacement line is added to the same request when the lab has a free unit, then handed over on its own.
/// Every change first locks the request row (a no-op UPDATE ... WHERE status = ...), so two staff cannot act on the same
/// request at once. Lock order is always request → labs.
/// </summary>
public class BorrowRequestService : IBorrowRequestService
{
    private const string StorageFolder = "borrow-handover";
    private const string StockChangedMessage = "Tồn kho vừa thay đổi bởi thao tác khác, vui lòng thử lại";

    private static readonly string[] BorrowedStatuses = { BorrowRequestStatuses.Borrowing, BorrowRequestStatuses.Overdue };

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly IFileStorage _fileStorage;
    private readonly IStudentCardChecker _cardChecker;
    private readonly IBorrowNotifier _notifier;
    private readonly IIssueReportBorrowingIntegration _issueReports;
    private readonly IChangeBroadcaster _changes;
    private readonly IAuditLogger _auditLogger;
    private readonly ILogger<BorrowRequestService> _logger;

    public BorrowRequestService(
        IUnitOfWork uow, ICurrentUserService currentUser, IFileStorage fileStorage,
        IStudentCardChecker cardChecker, IBorrowNotifier notifier,
        IIssueReportBorrowingIntegration issueReports, IChangeBroadcaster changes,
        IAuditLogger auditLogger, ILogger<BorrowRequestService> logger)
    {
        _uow = uow;
        _currentUser = currentUser;
        _fileStorage = fileStorage;
        _cardChecker = cardChecker;
        _notifier = notifier;
        _issueReports = issueReports;
        _changes = changes;
        _auditLogger = auditLogger;
        _logger = logger;
    }

    public Task<PagedResult<BorrowRequestResponse>> GetMyRequestsAsync(
        BorrowRequestQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var requests = _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.RequesterId == userId
                        || (r.Project != null && r.Project.Team != null
                            && (r.Project.Team.Leader.UserId == userId
                                || r.Project.Team.TeamMembers.Any(tm => tm.Student.UserId == userId
                                                                        && tm.Status == TeamMemberStatuses.Accepted))));

        return ToPagedResponses(Filter(requests, query), paging, ct, query.OldestFirst == true);
    }

    public Task<PagedResult<BorrowRequestResponse>> GetTeachingRequestsAsync(
        BorrowRequestQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var requests = _uow.Repository<BorrowRequest>().QueryNoTracking();
        if (!_currentUser.IsInRole(RoleNames.Admin))
        {
            var userId = _currentUser.UserId ?? throw new UnauthorizedException();
            requests = requests.Where(r => r.Class != null && r.Class.Instructor != null && r.Class.Instructor.UserId == userId);
        }

        return ToPagedResponses(Filter(requests, query), paging, ct, query.OldestFirst == true);
    }

    public Task<PagedResult<BorrowRequestResponse>> GetRequestsAsync(
        BorrowRequestQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var requests = _uow.Repository<BorrowRequest>().QueryNoTracking();

        if (!_currentUser.IsInRole(RoleNames.Admin))
        {
            var myRooms = MyRoomIds();
            requests = requests.Where(r => myRooms.Contains(r.RoomId));
        }

        return ToPagedResponses(Filter(requests, query), paging, ct, query.OldestFirst == true);
    }

    public async Task<List<OtherLabRequestResponse>> FindInOtherLabsAsync(string? search, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(search) || _currentUser.IsInRole(RoleNames.Admin))
            return new List<OtherLabRequestResponse>();

        var myRooms = MyRoomIds();
        var open = new[]
        {
            BorrowRequestStatuses.Approved, BorrowRequestStatuses.Ready,
            BorrowRequestStatuses.Borrowing, BorrowRequestStatuses.Overdue,
        };
        var requests = _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => !myRooms.Contains(r.RoomId) && open.Contains(r.Status));

        return await Filter(requests, new BorrowRequestQueryParams { Search = search })
            .OrderBy(r => r.Room.RoomCode).ThenBy(r => r.RequestCode)
            .Take(5)
            .Select(r => new OtherLabRequestResponse
            {
                RequestCode = r.RequestCode,
                Status = r.Status,
                StudentCode = r.Requester.StudentProfile != null ? r.Requester.StudentProfile.StudentCode : null,
                RoomCode = r.Room.RoomCode,
                RoomName = r.Room.RoomName,
            })
            .ToListAsync(ct);
    }

    public async Task<BorrowRequestDetailResponse> GetRequestByIdAsync(Guid borrowRequestId, CancellationToken ct = default)
    {
        if (!await _uow.Repository<BorrowRequest>().QueryNoTracking().AnyAsync(r => r.BorrowRequestId == borrowRequestId, ct))
            throw new NotFoundException("Không tìm thấy đơn mượn");

        var userId = _currentUser.UserId;
        var overdueBefore = OverdueBefore();
        var detail = await VisibleRequests()
                   .Where(r => r.BorrowRequestId == borrowRequestId)
                   .Select(r => new BorrowRequestDetailResponse
                   {
                       BorrowRequestId = r.BorrowRequestId,
                       RequestCode = r.RequestCode,
                       Status = r.Status,
                       IsOverdue = BorrowedStatuses.Contains(r.Status) && r.DueDate < overdueBefore,
                       RequesterId = r.RequesterId,
                       RequesterName = r.Requester.FullName,
                       StudentCode = r.Requester.StudentProfile != null ? r.Requester.StudentProfile.StudentCode : null,
                       ClassId = r.ClassId,
                       ClassCode = r.Class != null ? r.Class.ClassCode : null,
                       ProjectId = r.ProjectId,
                       ProjectTitle = r.Project != null ? r.Project.Title : null,
                       RoomId = r.RoomId,
                       RoomCode = r.Room.RoomCode,
                       RoomName = r.Room.RoomName,
                       RequestDate = r.RequestDate,
                       ApprovedAt = r.ApprovedAt,
                       BorrowDate = r.BorrowDate,
                       DueDate = r.DueDate,
                       ReturnedAt = r.ReturnedAt,
                       ItemCount = r.BorrowItems.Select(i => i.ComponentId).Distinct().Count(),
                       HasLostItems = r.BorrowItems.Any(i => i.Status == BorrowItemStatuses.Lost),
                       AllItemsLost = r.BorrowItems.Any() && r.BorrowItems.All(i => i.Status == BorrowItemStatuses.Lost),
                       Purpose = r.Purpose,
                       IsSupplementary = r.Purpose != null && r.Purpose.StartsWith(BorrowPurposes.SupplementaryPrefix),
                       RejectReason = r.RejectReason,
                       Items = r.BorrowItems
                           .OrderBy(i => i.Component.ComponentCode).ThenBy(i => i.BorrowItemId)
                           .Select(i => new BorrowItemResponse
                           {
                               BorrowItemId = i.BorrowItemId,
                               ComponentId = i.ComponentId,
                               ComponentCode = i.Component.ShortCode ?? i.Component.ComponentCode,
                               ComponentName = i.Component.ComponentName,
                               TrackingType = i.Component.TrackingType,
                               Unit = i.Component.Unit,
                               Quantity = i.Quantity,
                               Status = i.Status,
                               ComponentItemId = i.ComponentItemId,
                               ItemCode = i.ComponentItem != null ? i.ComponentItem.ItemCode : null,
                               SerialNumber = i.ComponentItem != null ? i.ComponentItem.SerialNumber : null,
                               CabinetCode = i.ComponentItem != null ? i.ComponentItem.Cabinet.CabinetCode : null,
                               IssuedAt = i.IssuedAt,
                               ReturnedAt = i.ReturnedAt,
                               ReturnedQuantity = i.ReturnedQuantity,
                               ReturnCondition = i.ReturnCondition,
                               ReturnPhotoId = i.ReturnPhotoId,
                               ReturnSlipId = i.BorrowReturnSlipItems
                                   .Where(s => ReturnSlipStatuses.Open.Contains(s.ReturnSlip.Status))
                                   .Select(s => (Guid?)s.ReturnSlipId)
                                   .FirstOrDefault(),
                               ReturnSlipCode = i.BorrowReturnSlipItems
                                   .Where(s => ReturnSlipStatuses.Open.Contains(s.ReturnSlip.Status))
                                   .Select(s => s.ReturnSlip.SlipCode)
                                   .FirstOrDefault(),
                               ReturnSlipStatus = i.BorrowReturnSlipItems
                                   .Where(s => ReturnSlipStatuses.Open.Contains(s.ReturnSlip.Status))
                                   .Select(s => s.ReturnSlip.Status)
                                   .FirstOrDefault(),
                           })
                           .ToList(),
                       Photos = r.BorrowHandoverPhotos
                           .OrderBy(p => p.TakenAt).ThenBy(p => p.PhotoId)
                           .Select(p => new HandoverPhotoResponse
                           {
                               PhotoId = p.PhotoId,
                               BorrowRequestId = p.BorrowRequestId,
                               PhotoType = p.PhotoType,
                               PhotoUrl = p.PhotoUrl,
                               AiResult = p.AiResult,
                               AiDetail = p.AiDetail,
                               OverrideReason = p.OverrideReason,
                               TakenBy = p.TakenBy,
                               TakenByName = p.TakenByNavigation.FullName,
                               TakenAt = p.TakenAt,
                           })
                           .ToList(),
                       ReviewedBy = r.ReviewedBy,
                       ReviewedByName = r.ReviewedByNavigation != null ? r.ReviewedByNavigation.FullName : null,
                       ReviewedAt = r.ReviewedAt,
                       ReviewComment = r.ReviewComment,
                       ReturnSlips = r.BorrowReturnSlips
                           .OrderByDescending(s => s.CreatedAt).ThenBy(s => s.ReturnSlipId)
                           .Select(s => new ReturnSlipSummaryResponse
                           {
                               ReturnSlipId = s.ReturnSlipId,
                               SlipCode = s.SlipCode,
                               Status = s.Status,
                               AppointmentDate = s.AppointmentDate,
                               ItemCount = s.BorrowReturnSlipItems.Count,
                               CreatedAt = s.CreatedAt,
                           })
                           .ToList(),
                       CanCreateReturnSlip = BorrowedStatuses.Contains(r.Status)
                                             && (r.RequesterId == userId
                                                 || (r.Project != null && r.Project.Team != null
                                                     && r.Project.Team.Leader.UserId == userId)),
                   })
                   .AsSplitQuery()
                   .FirstOrDefaultAsync(ct)
               ?? throw new ForbiddenException("Bạn không có quyền xem đơn mượn này");

        var issueUnitIds = detail.Items
            .Where(i => i.ComponentItemId.HasValue
                        && (i.Status == BorrowItemStatuses.Lost || i.Status == BorrowItemStatuses.Damaged))
            .Select(i => i.ComponentItemId!.Value)
            .Distinct()
            .ToList();
        if (issueUnitIds.Count > 0)
        {
            var disposalRows = await _uow.Repository<StockDisposalItem>().QueryNoTracking()
                .Where(di => di.ItemId.HasValue
                             && issueUnitIds.Contains(di.ItemId.Value)
                             && di.Disposal.Status != StockDisposalStatuses.Cancelled
                             && di.Disposal.Status != StockDisposalStatuses.Rejected)
                .OrderByDescending(di => di.Disposal.CreatedAt)
                .Select(di => new
                {
                    ItemId = di.ItemId!.Value,
                    di.DisposalId,
                    di.Disposal.DisposalCode,
                    di.Disposal.Status,
                })
                .ToListAsync(ct);

            var disposalByItem = new Dictionary<Guid, (Guid DisposalId, string DisposalCode, string Status)>();
            foreach (var row in disposalRows)
                disposalByItem.TryAdd(row.ItemId, (row.DisposalId, row.DisposalCode, row.Status));

            foreach (var item in detail.Items)
            {
                if (item.ComponentItemId.HasValue && disposalByItem.TryGetValue(item.ComponentItemId.Value, out var d))
                {
                    item.DisposalId = d.DisposalId;
                    item.DisposalCode = d.DisposalCode;
                    item.DisposalStatus = d.Status;
                }
            }
        }

        return detail;
    }

    /// <summary>Reads a student card so staff can find the request. The photo is not stored and nothing is decided from it.</summary>
    public async Task<StudentCardReadResponse> ReadStudentCardAsync(ReadStudentCardRequest request, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await request.File.CopyToAsync(buffer, ct);

        var reading = await _cardChecker.ReadAsync(buffer.ToArray(), ImageFiles.MimeType(request.File), ct);
        var isCard = reading?.IsStudentCard == true;
        return new StudentCardReadResponse
        {
            AiAvailable = reading != null,
            IsStudentCard = isCard,
            FullName = isCard ? reading!.FullName : null,
            StudentCode = isCard && !string.IsNullOrWhiteSpace(reading!.StudentCode) ? NormalizeCode(reading.StudentCode) : null,
        };
    }

    /// <summary>
    /// Stores a handover photo. An Issue photo (request Ready, or a request being borrowed with a replacement at the pickup
    /// lab) is also read by the AI: the student code on the card is compared with the borrower's, and the components still to
    /// hand over are counted. The AI never blocks: when it fails the result is Unreadable and the counts are unknown.
    /// </summary>
    public async Task<HandoverPhotoResponse> UploadPhotoAsync(
        Guid borrowRequestId, UploadHandoverPhotoRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var info = await _uow.Repository<BorrowRequest>().QueryNoTracking()
                       .Where(r => r.BorrowRequestId == borrowRequestId)
                       .Select(r => new
                       {
                           r.Status,
                           r.RoomId,
                           StudentCode = r.Requester.StudentProfile != null ? r.Requester.StudentProfile.StudentCode : null,
                           ReplacementReady = r.BorrowItems.Any(i => i.Status == BorrowItemStatuses.Pending),
                       })
                       .FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Không tìm thấy đơn mượn");
        await EnsurePickupStaffAsync(info.RoomId, ct);

        var photoType = request.PhotoType;
        var replacementToIssue = BorrowedStatuses.Contains(info.Status) && info.ReplacementReady;
        if (photoType == HandoverPhotoTypes.Issue && info.Status != BorrowRequestStatuses.Ready && !replacementToIssue)
            throw new ConflictException(
                "Chỉ chụp ảnh giao đồ khi đơn đã đủ hàng ở lab của đơn (Ready) hoặc có món thay thế đã về lab của đơn");
        if (photoType == HandoverPhotoTypes.Return && !BorrowedStatuses.Contains(info.Status))
            throw new ConflictException("Chỉ chụp ảnh nhận trả khi đơn đang mượn");

        byte[] bytes;
        using (var buffer = new MemoryStream())
        {
            await request.File.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        string? aiResult = null;
        string? aiDetail = null;
        if (photoType == HandoverPhotoTypes.Issue)
        {
            var lines = await LoadPhotoLinesAsync(borrowRequestId, BorrowItemStatuses.Pending, ct);
            var listed = lines.Select(l => new ListedComponent(l.ComponentCode, l.ComponentName)).ToList();
            var reading = await _cardChecker.ReadHandoverAsync(bytes, ImageFiles.MimeType(request.File), listed, ct);
            aiResult = CompareStudentCard(reading, info.StudentCode);
            aiDetail = HandoverPhotoCheck.ToDetail(reading, info.StudentCode, lines);
        }
        else if (photoType == HandoverPhotoTypes.Return && !request.SkipAi)
        {
            var lines = await LoadReturnPhotoLinesAsync(borrowRequestId, request.ReturnSlipId, ct);
            if (lines.Count > 0)
            {
                var listed = lines.Select(l => new ListedComponent(l.ComponentCode, l.ComponentName)).ToList();
                var reading = await _cardChecker.ReadHandoverAsync(bytes, ImageFiles.MimeType(request.File), listed, ct);
                aiDetail = HandoverPhotoCheck.ToDetail(reading, info.StudentCode, lines);
            }
        }

        StoredFile stored;
        using (var content = new MemoryStream(bytes))
        {
            stored = await _fileStorage.UploadImageAsync(content, request.File.FileName, StorageFolder, ct);
        }

        var photo = new BorrowHandoverPhoto
        {
            BorrowRequestId = borrowRequestId,
            PhotoType = photoType,
            PhotoUrl = stored.Url,
            StorageKey = stored.Key,
            AiResult = aiResult,
            AiDetail = aiDetail,
            TakenBy = userId,
            TakenAt = DateTime.UtcNow,
        };

        try
        {
            await _uow.Repository<BorrowHandoverPhoto>().AddAsync(photo, ct);
            await _uow.SaveChangesAsync(ct);
        }
        catch
        {
            await TryDeleteStoredFileAsync(stored.Key);
            throw;
        }

        var takenByName = await _uow.Repository<User>().QueryNoTracking()
            .Where(u => u.UserId == userId)
            .Select(u => u.FullName)
            .FirstAsync(ct);

        return BorrowingMappings.ToHandoverPhotoResponse(photo, takenByName);
    }

    /// <summary>
    /// Hands everything over (Ready → Borrowing). Needs an Issue photo of this request; when the AI did not confirm the
    /// card the staff must give a reason. Per-unit lines get the chosen units (one line per unit), CONSUMABLE lines are
    /// taken from the pickup lab's fullest cabinets. Logged as Borrow.
    /// </summary>
    public async Task<BorrowRequestDetailResponse> IssueAsync(
        Guid borrowRequestId, IssueBorrowRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var now = DateTime.UtcNow;

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await LockRequestAsync(borrowRequestId, new[] { BorrowRequestStatuses.Ready },
            "Chỉ giao đồ cho đơn đã đủ hàng ở lab của đơn (Ready)", ct);
        var header = await GetHeaderAsync(borrowRequestId, ct);
        await EnsurePickupStaffAsync(header.RoomId, ct);
        await EnsurePickupDayReachedAsync(borrowRequestId, now, ct);

        var photo = await _uow.Repository<BorrowHandoverPhoto>().Query()
                        .FirstOrDefaultAsync(p => p.PhotoId == request.PhotoId
                                                  && p.BorrowRequestId == borrowRequestId
                                                  && p.PhotoType == HandoverPhotoTypes.Issue, ct)
                    ?? throw new BadRequestException(
                        "Không tìm thấy ảnh giao đồ của đơn này. Hãy chụp ảnh linh kiện kèm thẻ sinh viên trước khi giao.");
        if (photo.AiResult != StudentCardCheckResults.Match)
        {
            var reason = CleanText(request.OverrideReason)
                         ?? throw new BadRequestException(
                             "AI chưa xác nhận thẻ sinh viên khớp người mượn. Hãy kiểm tra thẻ và ghi lý do để vẫn giao đồ.");
            photo.OverrideReason = reason;
        }

        await RoomStock.LockRoomAsync(_uow, header.RoomId, ct);

        var lines = await _uow.Repository<BorrowItem>().Query()
            .Include(i => i.Component)
            .Where(i => i.BorrowRequestId == borrowRequestId)
            .OrderBy(i => i.Component.ComponentCode).ThenBy(i => i.BorrowItemId)
            .ToListAsync(ct);

        var unitsByLine = request.Units.ToDictionary(u => u.BorrowItemId, u => u.ItemIds);
        foreach (var lineId in unitsByLine.Keys)
        {
            var match = lines.FirstOrDefault(l => l.BorrowItemId == lineId);
            if (match == null)
                throw new BadRequestException("Có dòng linh kiện không thuộc đơn mượn này");
            if (match.Component.TrackingType == ComponentTrackingTypes.Consumable)
                throw new BadRequestException($"{match.Component.ComponentName} là vật tư tiêu hao, không chọn từng con");
        }

        var errors = new List<string>();
        var perUnitLines = lines.Where(l => l.Component.TrackingType != ComponentTrackingTypes.Consumable).ToList();
        foreach (var line in perUnitLines)
        {
            var count = 0;
            if (unitsByLine.TryGetValue(line.BorrowItemId, out var chosen))
                count = chosen.Count;
            if (count != line.Quantity)
                errors.Add($"{line.Component.ComponentName}: cần {line.Quantity} con, đã chọn {count}");
        }
        if (errors.Count > 0)
            throw new BadRequestException("Chưa chọn đúng số con cần giao", new Dictionary<string, string[]> { ["units"] = errors.ToArray() });

        var allItemIds = unitsByLine.Values.SelectMany(ids => ids).ToList();
        var units = await LoadUnitsAsync(allItemIds, ct);
        foreach (var line in perUnitLines)
        {
            errors.AddRange(CheckUnits(units, unitsByLine[line.BorrowItemId], line.ComponentId,
                ComponentItemStatuses.Available, header.RoomId, "không nằm ở lab của đơn"));
        }
        if (errors.Count > 0)
            throw new BadRequestException("Có con không giao được", new Dictionary<string, string[]> { ["units"] = errors.ToArray() });

        if (allItemIds.Count > 0)
        {
            var borrowed = await _uow.Repository<ComponentItem>().Query()
                .Where(i => allItemIds.Contains(i.ItemId)
                            && i.Status == ComponentItemStatuses.Available
                            && i.Cabinet.RoomId == header.RoomId
                            && !i.IssueReports.Any(r => r.Status == IssueReportStatuses.Open))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.Status, ComponentItemStatuses.Borrowed)
                    .SetProperty(i => i.UpdatedAt, now), ct);
            if (borrowed != allItemIds.Count)
                throw new ConflictException(StockChangedMessage);
        }

        var borrowItems = _uow.Repository<BorrowItem>();
        var transactions = _uow.Repository<InventoryTransaction>();
        foreach (var line in lines)
        {
            if (line.Component.TrackingType == ComponentTrackingTypes.Consumable)
            {
                var taken = await TakeConsumableAsync(line.ComponentId, header.RoomId, line.Quantity, now, ct);
                foreach (var (cabinetId, quantity) in taken)
                    await transactions.AddAsync(NewTransaction(InventoryTransactionTypes.Borrow, line.ComponentId, cabinetId, null,
                        -quantity, borrowRequestId, header.RequestCode, userId, now), ct);

                line.Status = BorrowItemStatuses.Issued;
                line.IssuedAt = now;
                continue;
            }

            var itemIds = unitsByLine[line.BorrowItemId];
            for (var index = 0; index < itemIds.Count; index++)
            {
                var unit = units.First(u => u.ItemId == itemIds[index]);

                var target = line;
                if (index > 0)
                {
                    target = new BorrowItem
                    {
                        BorrowRequestId = line.BorrowRequestId,
                        ComponentId = line.ComponentId,
                    };
                    await borrowItems.AddAsync(target, ct);
                }

                target.ComponentItemId = unit.ItemId;
                target.Quantity = 1;
                target.Status = BorrowItemStatuses.Issued;
                target.IssuedAt = now;

                await transactions.AddAsync(NewTransaction(InventoryTransactionTypes.Borrow, line.ComponentId, unit.CabinetId, unit.ItemId,
                    -1, borrowRequestId, header.RequestCode, userId, now), ct);
            }
        }

        await SaveStockChangesAsync(ct);

        await _uow.Repository<BorrowRequest>().Query()
            .Where(r => r.BorrowRequestId == borrowRequestId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, BorrowRequestStatuses.Borrowing), ct);

        await _auditLogger.AddAsync(AuditActions.IssueBorrow, nameof(BorrowRequest), borrowRequestId.ToString(),
            newValue: new { header.RequestCode, OverrideReason = request.OverrideReason?.Trim() }, ct: ct);
        await _uow.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        await RemoveUnusedIssuePhotosAsync(borrowRequestId, request.PhotoId, ct);
        await _notifier.IssuedAsync(borrowRequestId, ct);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);

        return await GetRequestByIdAsync(borrowRequestId, ct);
    }

    public async Task DeletePhotoAsync(Guid borrowRequestId, Guid photoId, CancellationToken ct = default)
    {
        var photo = await _uow.Repository<BorrowHandoverPhoto>().Query()
                        .Include(p => p.BorrowRequest)
                        .FirstOrDefaultAsync(p => p.PhotoId == photoId && p.BorrowRequestId == borrowRequestId, ct)
                    ?? throw new NotFoundException("Không tìm thấy ảnh của đơn này");
        await EnsurePickupStaffAsync(photo.BorrowRequest.RoomId, ct);

        if (photo.PhotoType == HandoverPhotoTypes.Issue)
        {
            if (photo.BorrowRequest.Status != BorrowRequestStatuses.Ready)
                throw new ConflictException("Ảnh này đã dùng để bàn giao, không gỡ được");
        }
        else
        {
            var used = await _uow.Repository<BorrowItem>().QueryNoTracking()
                           .AnyAsync(i => i.ReturnPhotoId == photoId, ct)
                       || await _uow.Repository<IssueReport>().QueryNoTracking()
                           .AnyAsync(r => r.ImageUrl == photo.PhotoUrl, ct);
            if (used)
                throw new ConflictException("Ảnh này đã dùng để ghi nhận trả, không gỡ được");
        }

        _uow.Repository<BorrowHandoverPhoto>().Remove(photo);
        await _uow.SaveChangesAsync(ct);
        await TryDeleteStoredFileAsync(photo.StorageKey);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);
    }

    /// <summary>
    /// After the first handover only the photo it used is kept: photos taken again or left from a cancelled try are
    /// removed with their files, so the request shows the one photo of the handover.
    /// </summary>
    private async Task RemoveUnusedIssuePhotosAsync(Guid borrowRequestId, Guid usedPhotoId, CancellationToken ct)
    {
        var unused = await _uow.Repository<BorrowHandoverPhoto>().Query()
            .Where(p => p.BorrowRequestId == borrowRequestId
                        && p.PhotoType == HandoverPhotoTypes.Issue
                        && p.PhotoId != usedPhotoId)
            .ToListAsync(ct);
        if (unused.Count == 0)
            return;

        foreach (var photo in unused)
            _uow.Repository<BorrowHandoverPhoto>().Remove(photo);
        await _uow.SaveChangesAsync(ct);
        foreach (var photo in unused)
            await TryDeleteStoredFileAsync(photo.StorageKey);
    }

    /// <summary>
    /// Records one return at the pickup lab with a Return photo. Per-unit: Good → Available, Damaged → Retired,
    /// Lost → Lost; a Damaged unit needs its own photo, kept in its issue report. A Good unit's Open issue reports are Rejected. CONSUMABLE: the quantity brought back goes into a pickup lab cabinet, the rest counts as used up.
    /// Stock back on the shelf is logged as Return. When nothing is still out and no replacement is pending the request
    /// becomes Returned.
    /// </summary>
    public async Task<BorrowRequestDetailResponse> ReturnAsync(
        Guid borrowRequestId, ReturnBorrowRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var now = DateTime.UtcNow;

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await LockRequestAsync(borrowRequestId, BorrowedStatuses, "Chỉ nhận trả cho đơn đang mượn", ct);
        var header = await GetHeaderAsync(borrowRequestId, ct);
        await EnsurePickupStaffAsync(header.RoomId, ct);

        if (request.ReturnSlipId == null)
            throw new BadRequestException("Chỉ nhận trả theo phiếu trả của sinh viên đã được lab duyệt");
        await EnsureApprovedSlipAsync(request.ReturnSlipId.Value, borrowRequestId, ct);
        await EnsureLinesOnSlipAsync(request.ReturnSlipId.Value, request.Lines.Select(l => l.BorrowItemId).ToList(), ct);

        var photoOk = await _uow.Repository<BorrowHandoverPhoto>().QueryNoTracking()
            .AnyAsync(p => p.PhotoId == request.PhotoId
                           && p.BorrowRequestId == borrowRequestId
                           && p.PhotoType == HandoverPhotoTypes.Return, ct);
        if (!photoOk)
            throw new BadRequestException("Không tìm thấy ảnh nhận trả của đơn này. Hãy chụp ảnh đồ trả về trước khi nhận.");

        var damagePhotoIds = request.Lines
            .Where(l => l.DamagePhotoId.HasValue)
            .Select(l => l.DamagePhotoId!.Value)
            .Distinct()
            .ToList();
        var damagePhotos = await _uow.Repository<BorrowHandoverPhoto>().QueryNoTracking()
            .Where(p => damagePhotoIds.Contains(p.PhotoId)
                        && p.BorrowRequestId == borrowRequestId
                        && p.PhotoType == HandoverPhotoTypes.Return)
            .ToDictionaryAsync(p => p.PhotoId, p => p.PhotoUrl, ct);

        var lineIds = request.Lines.Select(l => l.BorrowItemId).ToList();
        var lines = await _uow.Repository<BorrowItem>().Query()
            .Include(i => i.Component)
            .Where(i => i.BorrowRequestId == borrowRequestId && lineIds.Contains(i.BorrowItemId))
            .ToListAsync(ct);
        if (lines.Count != lineIds.Count)
            throw new BadRequestException("Có dòng linh kiện không thuộc đơn mượn này");

        var errors = new List<string>();
        foreach (var line in lines)
        {
            var input = request.Lines.First(l => l.BorrowItemId == line.BorrowItemId);
            if (line.Status == BorrowItemStatuses.Pending)
                errors.Add($"{line.Component.ComponentName}: món thay thế chưa giao nên chưa trả được");
            else if (line.Status != BorrowItemStatuses.Issued)
                errors.Add($"{line.Component.ComponentName}: dòng này đã được trả");
            else if (line.Component.TrackingType == ComponentTrackingTypes.Consumable)
            {
                if (input.ReturnedQuantity == null || input.ReturnedQuantity > line.Quantity)
                    errors.Add($"{line.Component.ComponentName}: số lượng trả phải từ 0 đến {line.Quantity}");
            }
            else if (ReturnConditions.Normalize(input.Condition) == null)
            {
                errors.Add($"{line.Component.ComponentName}: phải chọn tình trạng {string.Join(" / ", ReturnConditions.All)}");
            }
            else if (ReturnConditions.Normalize(input.Condition) == ReturnConditions.Damaged
                     && (input.DamagePhotoId == null || !damagePhotos.ContainsKey(input.DamagePhotoId.Value)))
            {
                errors.Add($"{line.Component.ComponentName}: phải chụp ảnh thiết bị bị hỏng");
            }
        }
        if (errors.Count > 0)
            throw new BadRequestException("Thông tin trả chưa hợp lệ", new Dictionary<string, string[]> { ["lines"] = errors.ToArray() });

        var consumableBack = lines
            .Where(l => l.Component.TrackingType == ComponentTrackingTypes.Consumable)
            .Sum(l => request.Lines.First(r => r.BorrowItemId == l.BorrowItemId).ReturnedQuantity!.Value);
        if (consumableBack > 0)
        {
            var cabinetOk = request.CabinetId.HasValue
                            && await _uow.Repository<StorageCabinet>().QueryNoTracking()
                                .AnyAsync(c => c.CabinetId == request.CabinetId.Value
                                               && c.RoomId == header.RoomId
                                               && c.Status == CabinetStatuses.Active, ct);
            if (!cabinetOk)
                throw new BadRequestException("Phải chọn tủ đang hoạt động thuộc lab của đơn để cất vật tư tiêu hao trả về");

            var returnedIds = lines
                .Where(l => l.Component.TrackingType == ComponentTrackingTypes.Consumable
                            && request.Lines.First(r => r.BorrowItemId == l.BorrowItemId).ReturnedQuantity > 0)
                .Select(l => l.ComponentId)
                .ToList();
            await CabinetRules.EnsureAcceptsAsync(_uow, request.CabinetId!.Value, returnedIds, ct);
        }

        var unitIds = lines.Where(l => l.ComponentItemId != null).Select(l => l.ComponentItemId!.Value).ToList();
        var unitCabinets = await _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => unitIds.Contains(i.ItemId))
            .ToDictionaryAsync(i => i.ItemId, i => i.CabinetId, ct);

        var transactions = _uow.Repository<InventoryTransaction>();
        foreach (var line in lines)
        {
            var input = request.Lines.First(l => l.BorrowItemId == line.BorrowItemId);

            if (line.Component.TrackingType == ComponentTrackingTypes.Consumable)
            {
                line.ReturnedAt = now;
                var quantity = input.ReturnedQuantity!.Value;
                if (quantity > 0)
                {
                    await AddConsumableAsync(line.ComponentId, request.CabinetId!.Value, quantity, now, ct);
                    await transactions.AddAsync(NewTransaction(InventoryTransactionTypes.Return, line.ComponentId, request.CabinetId.Value, null,
                        quantity, borrowRequestId, header.RequestCode, userId, now), ct);
                }

                line.Status = BorrowItemStatuses.Returned;
                line.ReturnedQuantity = quantity;
                line.ReturnPhotoId = request.PhotoId;
                continue;
            }

            var condition = ReturnConditions.Normalize(input.Condition)!;
            var unitId = line.ComponentItemId!.Value;

            if (condition == ReturnConditions.Good)
            {
                var updated = await _uow.Repository<ComponentItem>().Query()
                    .Where(i => i.ItemId == unitId && i.Status == ComponentItemStatuses.Borrowed)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(i => i.Status, ComponentItemStatuses.Available)
                        .SetProperty(i => i.UpdatedAt, now), ct);
                if (updated == 0)
                    throw new ConflictException(StockChangedMessage);

                await transactions.AddAsync(NewTransaction(InventoryTransactionTypes.Return, line.ComponentId, unitCabinets[unitId], unitId,
                    1, borrowRequestId, header.RequestCode, userId, now), ct);
                await _issueReports.RejectOpenReportsOnGoodReturnAsync(line.BorrowItemId, ct);

                line.Status = BorrowItemStatuses.Returned;
                line.ReturnedQuantity = 1;
                line.ReturnPhotoId = request.PhotoId;
            }
            else
            {
                string? imageUrl = null;
                if (condition == ReturnConditions.Damaged)
                    imageUrl = damagePhotos[input.DamagePhotoId!.Value];

                await _issueReports.ConfirmReturnIssueAsync(new ConfirmBorrowingReturnIssueCommand
                {
                    BorrowItemId = line.BorrowItemId,
                    IssueType = condition,
                    Description = ReturnIssueDescription(condition, header.RequestCode),
                    ImageUrl = imageUrl,
                }, ct);

                if (condition == ReturnConditions.Damaged)
                {
                    line.Status = BorrowItemStatuses.Damaged;
                    line.ReturnedQuantity = 1;
                    line.ReturnPhotoId = input.DamagePhotoId;
                }
                else
                {
                    line.Status = BorrowItemStatuses.Lost;
                    line.ReturnedQuantity = 0;
                    line.ReturnPhotoId = null;
                }
            }

            line.ReturnedAt = now;
            line.ReturnCondition = condition;
        }

        await SaveStockChangesAsync(ct);
        await CompleteSlipsAsync(s => s.ReturnSlipId == request.ReturnSlipId, userId, now, ct);
        await CloseWhenAllBackAsync(borrowRequestId, now, ct);

        await _auditLogger.AddAsync(AuditActions.ReturnBorrow, nameof(BorrowRequest), borrowRequestId.ToString(),
            newValue: new { LineCount = lineIds.Count }, ct: ct);
        await _uow.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        await _notifier.ReturnedAsync(borrowRequestId, lineIds, ct);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);

        return await GetRequestByIdAsync(borrowRequestId, ct);
    }

    public async Task<BorrowRequestDetailResponse> CloseAsLostAsync(
        Guid borrowRequestId, CloseBorrowLostRequest request, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var reason = request.Reason.Trim();

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await LockRequestAsync(borrowRequestId, BorrowedStatuses, "Chỉ chốt mất cho đơn quá hạn", ct);
        var header = await GetHeaderAsync(borrowRequestId, ct);
        await EnsurePickupStaffAsync(header.RoomId, ct);

        var overdueBefore = OverdueBefore();
        var isOverdue = await _uow.Repository<BorrowRequest>().QueryNoTracking()
            .AnyAsync(r => r.BorrowRequestId == borrowRequestId
                           && (r.Status == BorrowRequestStatuses.Overdue || r.DueDate < overdueBefore), ct);
        if (!isOverdue)
            throw new ConflictException("Chỉ chốt mất cho đơn đã quá hạn trả");

        var issuedLines = await _uow.Repository<BorrowItem>().Query()
            .Include(i => i.Component)
            .Where(i => i.BorrowRequestId == borrowRequestId && i.Status == BorrowItemStatuses.Issued)
            .ToListAsync(ct);

        if (issuedLines.Count == 0)
            throw new ConflictException("Đơn mượn không còn linh kiện đang mượn để chốt mất");

        foreach (var line in issuedLines)
        {
            if (line.Component.TrackingType == ComponentTrackingTypes.Consumable)
            {
                // Vật tư tiêu hao không bắt buộc hoàn trả nên không đánh dấu thất lạc (tính như đã dùng hết).
                line.ReturnedAt = now;
                line.Status = BorrowItemStatuses.Returned;
                line.ReturnedQuantity = 0;
                line.ReturnCondition = null;
                continue;
            }

            if (line.ComponentItemId != null)
            {
                await _issueReports.ConfirmReturnIssueAsync(new ConfirmBorrowingReturnIssueCommand
                {
                    BorrowItemId = line.BorrowItemId,
                    IssueType = IssueTypes.Lost,
                    Description = $"Chốt mất đơn {header.RequestCode}: {reason}",
                }, ct);
            }

            line.ReturnedAt = now;
            line.Status = BorrowItemStatuses.Lost;
            line.ReturnedQuantity = 0;
            line.ReturnCondition = ReturnConditions.Lost;
        }

        await _auditLogger.AddAsync(AuditActions.CloseBorrowLost, nameof(BorrowRequest), borrowRequestId.ToString(),
            newValue: new { Reason = reason, ClosedLineCount = issuedLines.Count }, ct: ct);

        await SaveStockChangesAsync(ct);
        await CloseWhenAllBackAsync(borrowRequestId, now, ct);

        await tx.CommitAsync(ct);

        await _notifier.ClosedAsLostAsync(borrowRequestId, reason, ct);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);

        return await GetRequestByIdAsync(borrowRequestId, ct);
    }

    public async Task<RecordLoanIssueResult> RecordLoanIssueAsync(RecordLoanIssueCommand command, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var borrowRequestId = await _uow.Repository<BorrowItem>().QueryNoTracking()
                                  .Where(i => i.BorrowItemId == command.BorrowItemId)
                                  .Select(i => (Guid?)i.BorrowRequestId)
                                  .FirstOrDefaultAsync(ct)
                              ?? throw new NotFoundException("Không tìm thấy dòng linh kiện trong đơn mượn");

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await LockRequestAsync(borrowRequestId, BorrowedStatuses, "Chỉ ghi nhận sự cố cho đơn đang mượn", ct);
        var header = await GetHeaderAsync(borrowRequestId, ct);
        await EnsurePickupStaffAsync(header.RoomId, ct);

        var result = await CloseBrokenLineAsync(borrowRequestId, header.RoomId, command, now, ct);

        await tx.CommitAsync(ct);

        if (command.Replace)
            await _notifier.ReplacementAsync(borrowRequestId, command.BorrowItemId, result.ReplacementBorrowItemId, ct);
        else
            await _notifier.IssueRecordedAsync(borrowRequestId, command.BorrowItemId, ct);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);

        return result;
    }

    /// <summary>
    /// Confirms the issue of one lent unit through Issue Reports (Damaged / Burnt → Retired, Lost → Lost), closes its line
    /// and adds a Pending replacement line when asked for and the lab has a free unit. Call inside the caller's transaction,
    /// after locking the request and checking the staff.
    /// </summary>
    private async Task<RecordLoanIssueResult> CloseBrokenLineAsync(
        Guid borrowRequestId, Guid roomId, RecordLoanIssueCommand command, DateTime now, CancellationToken ct)
    {
        var line = await _uow.Repository<BorrowItem>().Query()
                       .Include(i => i.Component)
                       .FirstOrDefaultAsync(i => i.BorrowItemId == command.BorrowItemId && i.BorrowRequestId == borrowRequestId, ct)
                   ?? throw new NotFoundException("Không tìm thấy dòng linh kiện trong đơn mượn");
        if (line.Component.TrackingType == ComponentTrackingTypes.Consumable || line.ComponentItemId == null)
            throw new BadRequestException("Chỉ ghi nhận được hàng theo từng con, không áp dụng cho vật tư tiêu hao");
        if (line.Status != BorrowItemStatuses.Issued)
            throw new ConflictException($"{line.Component.ComponentName}: dòng này không còn đang mượn");

        if (command.Replace)
            await RoomStock.LockAllRoomsAsync(_uow, ct);

        var issue = await _issueReports.ConfirmReturnIssueAsync(new ConfirmBorrowingReturnIssueCommand
        {
            BorrowItemId = line.BorrowItemId,
            IssueType = command.IssueType,
            Description = command.Description,
            ImageUrl = command.ImageUrl,
        }, ct);

        line.ReturnedAt = now;
        if (issue.IssueType == IssueTypes.Lost)
        {
            line.Status = BorrowItemStatuses.Lost;
            line.ReturnedQuantity = 0;
            line.ReturnCondition = ReturnConditions.Lost;
        }
        else
        {
            line.Status = BorrowItemStatuses.Damaged;
            line.ReturnedQuantity = 1;
            line.ReturnCondition = ReturnConditions.Damaged;
        }

        BorrowItem? replacement = null;
        if (command.Replace && await HasFreeUnitAsync(line.ComponentId, roomId, ct))
        {
            replacement = new BorrowItem
            {
                BorrowRequestId = borrowRequestId,
                ComponentId = line.ComponentId,
                Status = BorrowItemStatuses.Pending,
                Quantity = 1,
            };
            await _uow.Repository<BorrowItem>().AddAsync(replacement, ct);
        }

        await SaveStockChangesAsync(ct);
        await CloseWhenAllBackAsync(borrowRequestId, now, ct);

        return new RecordLoanIssueResult
        {
            IssueReportId = issue.IssueReportId,
            ReplacementBorrowItemId = replacement?.BorrowItemId,
        };
    }

    /// <summary>
    /// Hands a replacement unit over, with an Issue photo taken after the last broken unit was swapped
    /// (the staff gives a reason when the AI did not confirm the card). The unit becomes Borrowed, logged as Borrow.
    /// The due date does not change.
    /// </summary>
    public async Task<BorrowRequestDetailResponse> IssueReplacementAsync(
        Guid borrowRequestId, IssueReplacementRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var now = DateTime.UtcNow;

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await LockRequestAsync(borrowRequestId, BorrowedStatuses, "Chỉ giao món thay thế cho đơn đang mượn", ct);
        var header = await GetHeaderAsync(borrowRequestId, ct);
        await EnsurePickupStaffAsync(header.RoomId, ct);

        var line = await FindReplacementAsync(borrowRequestId, request.BorrowItemId, ct);
        var lastSwapAt = await _uow.Repository<BorrowItem>().QueryNoTracking()
            .Where(i => i.BorrowRequestId == borrowRequestId && i.Status == BorrowItemStatuses.Damaged)
            .MaxAsync(i => i.ReturnedAt, ct);

        var photo = await _uow.Repository<BorrowHandoverPhoto>().Query()
                        .FirstOrDefaultAsync(p => p.PhotoId == request.PhotoId
                                                  && p.BorrowRequestId == borrowRequestId
                                                  && p.PhotoType == HandoverPhotoTypes.Issue
                                                  && p.TakenAt >= lastSwapAt, ct)
                    ?? throw new BadRequestException(
                        "Không tìm thấy ảnh giao món thay thế. Hãy chụp ảnh con thay thế kèm thẻ sinh viên trước khi giao.");
        if (photo.AiResult != StudentCardCheckResults.Match)
        {
            var reason = CleanText(request.OverrideReason)
                         ?? throw new BadRequestException(
                             "AI chưa xác nhận thẻ sinh viên khớp người mượn. Hãy kiểm tra thẻ và ghi lý do để vẫn giao đồ.");
            photo.OverrideReason = reason;
        }

        await RoomStock.LockRoomAsync(_uow, header.RoomId, ct);

        var itemIds = new List<Guid> { request.ItemId };
        var units = await LoadUnitsAsync(itemIds, ct);
        var errors = CheckUnits(units, itemIds, line.ComponentId, ComponentItemStatuses.Available, header.RoomId,
            "không nằm ở lab của đơn");
        if (errors.Count > 0)
            throw new BadRequestException("Con này không giao được", new Dictionary<string, string[]> { ["itemId"] = errors.ToArray() });

        var borrowed = await _uow.Repository<ComponentItem>().Query()
            .Where(i => i.ItemId == request.ItemId
                        && i.Status == ComponentItemStatuses.Available
                        && i.Cabinet.RoomId == header.RoomId
                        && !i.IssueReports.Any(r => r.Status == IssueReportStatuses.Open))
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Status, ComponentItemStatuses.Borrowed)
                .SetProperty(i => i.UpdatedAt, now), ct);
        if (borrowed == 0)
            throw new ConflictException(StockChangedMessage);

        line.ComponentItemId = request.ItemId;
        line.Status = BorrowItemStatuses.Issued;
        line.IssuedAt = now;

        var unit = units[0];
        await _uow.Repository<InventoryTransaction>().AddAsync(NewTransaction(InventoryTransactionTypes.Borrow, line.ComponentId,
            unit.CabinetId, unit.ItemId, -1, borrowRequestId, header.RequestCode, userId, now), ct);

        await SaveStockChangesAsync(ct);

        await tx.CommitAsync(ct);

        await _notifier.ReplacementIssuedAsync(borrowRequestId, line.BorrowItemId, ct);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);

        return await GetRequestByIdAsync(borrowRequestId, ct);
    }

    /// <summary>
    /// Drops a replacement not handed over yet, with a reason emailed to the borrower (e.g. the free unit turned out broken
    /// too). The request becomes Returned if nothing else is out.
    /// </summary>
    public async Task<BorrowRequestDetailResponse> CancelReplacementAsync(
        Guid borrowRequestId, CancelReplacementRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var now = DateTime.UtcNow;

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await LockRequestAsync(borrowRequestId, BorrowedStatuses, "Chỉ hủy món thay thế của đơn đang mượn", ct);
        var header = await GetHeaderAsync(borrowRequestId, ct);
        await EnsurePickupStaffAsync(header.RoomId, ct);

        var line = await FindReplacementAsync(borrowRequestId, request.BorrowItemId, ct);
        var componentName = line.Component.ComponentName;

        _uow.Repository<BorrowItem>().Remove(line);
        await _uow.SaveChangesAsync(ct);
        await CloseWhenAllBackAsync(borrowRequestId, now, ct);

        await tx.CommitAsync(ct);

        await _notifier.ReplacementCancelledAsync(borrowRequestId, componentName, request.Reason.Trim(), ct);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);

        return await GetRequestByIdAsync(borrowRequestId, ct);
    }

    /// <summary>
    /// The pickup lab checked the goods after the lecturer approved: Approved becomes Ready and the student is told to come.
    /// If the goods are not usable, staff cancel the request instead (<see cref="CancelAsync"/>).
    /// </summary>
    public async Task<BorrowRequestDetailResponse> LabAcceptAsync(
        Guid borrowRequestId, LabAcceptRequest request, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        await using var tx = await _uow.BeginTransactionAsync(ct);

        await LockRequestAsync(borrowRequestId, new[] { BorrowRequestStatuses.Approved },
            "Chỉ chấp nhận đơn đã được giảng viên duyệt", ct);
        var header = await GetHeaderAsync(borrowRequestId, ct);
        await EnsurePickupStaffAsync(header.RoomId, ct);

        var pickupDate = VietnamDay.StartUtc(request.PickupDate ?? now);
        await EnsurePickupDateAsync(borrowRequestId, pickupDate, now, ct);

        await _uow.Repository<BorrowRequest>().Query()
            .Where(r => r.BorrowRequestId == borrowRequestId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, BorrowRequestStatuses.Ready)
                .SetProperty(r => r.BorrowDate, pickupDate), ct);

        await _auditLogger.AddAsync(AuditActions.LabAcceptBorrow, nameof(BorrowRequest), borrowRequestId.ToString(),
            newValue: new { header.RequestCode, PickupDate = pickupDate }, ct: ct);
        await _uow.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        await _notifier.ReadyAsync(borrowRequestId, ct);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);

        return await GetRequestByIdAsync(borrowRequestId, ct);
    }

    public async Task<BorrowRequestDetailResponse> ChangePickupDateAsync(
        Guid borrowRequestId, ChangePickupDateRequest request, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var pickupDate = VietnamDay.StartUtc(request.PickupDate!.Value);

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await LockRequestAsync(borrowRequestId, new[] { BorrowRequestStatuses.Ready },
            "Chỉ đổi ngày hẹn nhận khi đơn đã sẵn sàng và chưa giao", ct);
        var header = await GetHeaderAsync(borrowRequestId, ct);
        await EnsurePickupStaffAsync(header.RoomId, ct);
        await EnsurePickupDateAsync(borrowRequestId, pickupDate, now, ct);

        var changed = await _uow.Repository<BorrowRequest>().Query()
            .Where(r => r.BorrowRequestId == borrowRequestId && r.BorrowDate != pickupDate)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.BorrowDate, pickupDate), ct);

        await tx.CommitAsync(ct);

        if (changed > 0)
        {
            await _notifier.PickupDateChangedAsync(borrowRequestId, ct);
            await _changes.BorrowRequestChangedAsync(borrowRequestId);
        }

        return await GetRequestByIdAsync(borrowRequestId, ct);
    }

    /// <summary>Today or later, and not after the due date unless that day has already passed.</summary>
    private async Task EnsurePickupDateAsync(Guid borrowRequestId, DateTime pickupDate, DateTime now, CancellationToken ct)
    {
        var dueDate = await _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.BorrowRequestId == borrowRequestId)
            .Select(r => r.DueDate)
            .FirstAsync(ct);

        var today = VietnamDay.StartUtc(now);
        var lastDay = VietnamDay.StartUtc(dueDate);

        if (pickupDate < today)
            throw new BadRequestException("Ngày hẹn nhận không được ở quá khứ");
        if (lastDay >= today && pickupDate > lastDay)
            throw new BadRequestException($"Ngày hẹn nhận không được sau hạn trả {VietnamDay.Text(lastDay)}");
    }

    /// <summary>
    /// Cancels an Approved or Ready request (nothing handed over yet): the borrower, staff of the pickup lab or an Admin.
    /// Staff must give a reason (e.g. the lab found components broken or lost after approval); it is saved in
    /// RejectReason and emailed to the borrower. The reservation ends. When no other approved request of the project is left, the project goes back to Draft (and a supplementary
    /// request still waiting is cancelled) so the team can change it and submit again; cancelling a supplementary request
    /// while the first one stands keeps the project Approved.
    /// </summary>
    public async Task<BorrowRequestDetailResponse> CancelAsync(
        Guid borrowRequestId, CancelBorrowRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var info = await _uow.Repository<BorrowRequest>().QueryNoTracking()
                       .Where(r => r.BorrowRequestId == borrowRequestId)
                       .Select(r => new
                       {
                           r.RequesterId,
                           r.RoomId,
                           r.ProjectId,
                           LeaderUserId = r.Project != null && r.Project.Team != null ? (Guid?)r.Project.Team.Leader.UserId : null,
                       })
                       .FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Không tìm thấy đơn mượn");

        var byBorrower = info.RequesterId == userId || info.LeaderUserId == userId;
        if (!byBorrower && !await IsPickupStaffAsync(info.RoomId, ct))
            throw new ForbiddenException("Chỉ người mượn, trưởng nhóm hoặc nhân viên lab của đơn được hủy đơn này");

        var reason = CleanText(request.Reason);
        if (!byBorrower && reason == null)
            throw new BadRequestException("Nhân viên hủy đơn phải ghi lý do để gửi cho sinh viên");

        var now = DateTime.UtcNow;
        await using var tx = await _uow.BeginTransactionAsync(ct);

        var cancelled = await _uow.Repository<BorrowRequest>().Query()
            .Where(r => r.BorrowRequestId == borrowRequestId && RoomStock.ReservingStatuses.Contains(r.Status))
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, BorrowRequestStatuses.Cancelled)
                .SetProperty(r => r.RejectReason, reason), ct);
        if (cancelled == 0)
            throw new ConflictException("Chỉ hủy được đơn đã duyệt mà chưa giao đồ");

        if (info.ProjectId.HasValue)
        {
            var otherApproved = await _uow.Repository<BorrowRequest>().QueryNoTracking()
                .AnyAsync(r => r.ProjectId == info.ProjectId.Value
                               && r.BorrowRequestId != borrowRequestId
                               && r.ApprovedAt != null
                               && r.Status != BorrowRequestStatuses.Cancelled, ct);

            if (!otherApproved)
            {
                var reverted = await _uow.Repository<Project>().Query()
                    .Where(p => p.ProjectId == info.ProjectId.Value && p.Status == ProjectStatuses.Approved)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.Status, ProjectStatuses.Draft)
                        .SetProperty(p => p.SubmittedAt, (DateTime?)null)
                        .SetProperty(p => p.UpdatedAt, now), ct);

                if (reverted > 0)
                {
                    await _uow.Repository<BorrowRequest>().Query()
                        .Where(r => r.ProjectId == info.ProjectId.Value && r.Status == BorrowRequestStatuses.Pending)
                        .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, BorrowRequestStatuses.Cancelled), ct);
                }
            }
        }

        await _auditLogger.AddAsync(AuditActions.CancelBorrow, nameof(BorrowRequest), borrowRequestId.ToString(),
            newValue: new { Reason = reason, ByBorrower = byBorrower }, ct: ct);
        await _uow.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        if (!byBorrower)
            await _notifier.CancelledByStaffAsync(borrowRequestId, ct);
        await _notifier.StaffCancelledAsync(borrowRequestId, userId, ct);
        await _changes.BorrowRequestChangedAsync(borrowRequestId);

        return await GetRequestByIdAsync(borrowRequestId, ct);
    }

    private sealed record RequestHeader(Guid RoomId, string RequestCode, string Status);

    /// <summary>
    /// Goods are handed over on the pickup day or later, never before. A student who comes early waits, or staff move
    /// the pickup day to today first.
    /// </summary>
    private async Task EnsurePickupDayReachedAsync(Guid borrowRequestId, DateTime now, CancellationToken ct)
    {
        var pickupDate = await _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.BorrowRequestId == borrowRequestId)
            .Select(r => r.BorrowDate)
            .FirstAsync(ct);
        if (pickupDate == null || now >= pickupDate.Value)
            return;

        throw new ConflictException(
            $"Chưa tới ngày hẹn nhận {VietnamDay.Text(pickupDate.Value)}");
    }

    private Task<RequestHeader> GetHeaderAsync(Guid borrowRequestId, CancellationToken ct)
        => _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.BorrowRequestId == borrowRequestId)
            .Select(r => new RequestHeader(r.RoomId, r.RequestCode, r.Status))
            .FirstAsync(ct);

    /// <summary>The slip must belong to this request and be approved. Call with the request locked.</summary>
    private async Task EnsureApprovedSlipAsync(Guid returnSlipId, Guid borrowRequestId, CancellationToken ct)
    {
        var status = await _uow.Repository<BorrowReturnSlip>().QueryNoTracking()
                         .Where(s => s.ReturnSlipId == returnSlipId && s.BorrowRequestId == borrowRequestId)
                         .Select(s => s.Status)
                         .FirstOrDefaultAsync(ct)
                     ?? throw new BadRequestException("Phiếu trả không thuộc đơn mượn này");
        if (status != ReturnSlipStatuses.Approved)
            throw new ConflictException("Chỉ nhận đồ theo phiếu trả đã duyệt");
    }

    /// <summary>Lab staff receive only the lines the student put on the slip.</summary>
    private async Task EnsureLinesOnSlipAsync(Guid returnSlipId, List<Guid> borrowItemIds, CancellationToken ct)
    {
        var onSlip = await _uow.Repository<BorrowReturnSlipItem>().QueryNoTracking()
            .Where(i => i.ReturnSlipId == returnSlipId)
            .Select(i => i.BorrowItemId)
            .ToListAsync(ct);
        if (borrowItemIds.Any(id => !onSlip.Contains(id)))
            throw new BadRequestException("Có món không nằm trong phiếu trả này");
    }

    /// <summary>
    /// Approved slips matching the filter become Completed. Lines on them that were not brought stay out and can go on a
    /// new slip.
    /// </summary>
    private Task CompleteSlipsAsync(
        Expression<Func<BorrowReturnSlip, bool>> filter, Guid userId, DateTime now, CancellationToken ct)
        => _uow.Repository<BorrowReturnSlip>().Query()
            .Where(filter)
            .Where(s => s.Status == ReturnSlipStatuses.Approved)
            .ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Status, ReturnSlipStatuses.Completed)
                .SetProperty(s => s.ReceivedBy, userId)
                .SetProperty(s => s.ReceivedAt, now)
                .SetProperty(s => s.UpdatedAt, now), ct);

    /// <summary>
    /// Open slips with nothing left out (received without naming the slip, or recorded as damaged or lost): approved ones
    /// become Completed, ones still waiting for approval are Cancelled.
    /// </summary>
    private async Task CloseFinishedSlipsAsync(Guid borrowRequestId, DateTime now, CancellationToken ct)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        await CompleteSlipsAsync(
            s => s.BorrowRequestId == borrowRequestId
                 && s.BorrowReturnSlipItems.All(i => i.BorrowItem.Status != BorrowItemStatuses.Issued),
            userId, now, ct);

        await _uow.Repository<BorrowReturnSlip>().Query()
            .Where(s => s.BorrowRequestId == borrowRequestId
                        && s.Status == ReturnSlipStatuses.Pending
                        && s.BorrowReturnSlipItems.All(i => i.BorrowItem.Status != BorrowItemStatuses.Issued))
            .ExecuteUpdateAsync(u => u
                .SetProperty(s => s.Status, ReturnSlipStatuses.Cancelled)
                .SetProperty(s => s.ReviewComment, "Các món trong phiếu đã được lab xử lý, không cần duyệt")
                .SetProperty(s => s.UpdatedAt, now), ct);
    }

    /// <summary>
    /// Once no line is Issued and no replacement is Pending, the request becomes Returned.
    /// Return slips with nothing left out are closed first. Call inside the caller's transaction after saving the
    /// line changes.
    /// </summary>
    private async Task CloseWhenAllBackAsync(Guid borrowRequestId, DateTime now, CancellationToken ct)
    {
        await CloseFinishedSlipsAsync(borrowRequestId, now, ct);

        var stillOut = await _uow.Repository<BorrowItem>().QueryNoTracking()
            .AnyAsync(i => i.BorrowRequestId == borrowRequestId
                           && (i.Status == BorrowItemStatuses.Issued || i.Status == BorrowItemStatuses.Pending), ct);
        if (stillOut)
            return;

        var hasLost = await _uow.Repository<BorrowItem>().QueryNoTracking()
            .AnyAsync(i => i.BorrowRequestId == borrowRequestId
                           && i.Status == BorrowItemStatuses.Lost, ct);
        var finalStatus = hasLost ? BorrowRequestStatuses.ClosedWithLoss : BorrowRequestStatuses.Returned;

        await _uow.Repository<BorrowRequest>().Query()
            .Where(r => r.BorrowRequestId == borrowRequestId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, finalStatus)
                .SetProperty(r => r.ReturnedAt, now), ct);
    }

    /// <summary>
    /// True when the request's lab has a free unit of the component; otherwise the student goes without, since labs
    /// never pass components to each other. Free means not reserved (see RoomStock). The lab must already be locked.
    /// </summary>
    private async Task<bool> HasFreeUnitAsync(Guid componentId, Guid roomId, CancellationToken ct)
    {
        var byRoom = await RoomStock.GetAvailableByRoomAsync(_uow, new[] { componentId }, ct);

        return byRoom.TryGetValue(roomId, out var room) && room.GetValueOrDefault(componentId) > 0;
    }

    /// <summary>A Pending replacement line of the request (tracked, with its component); otherwise 404 / 409.</summary>
    private async Task<BorrowItem> FindReplacementAsync(Guid borrowRequestId, Guid borrowItemId, CancellationToken ct)
    {
        var line = await _uow.Repository<BorrowItem>().Query()
                       .Include(i => i.Component)
                       .FirstOrDefaultAsync(i => i.BorrowItemId == borrowItemId && i.BorrowRequestId == borrowRequestId, ct)
                   ?? throw new NotFoundException("Không tìm thấy dòng linh kiện trong đơn mượn");
        if (line.Status != BorrowItemStatuses.Pending)
            throw new ConflictException("Dòng này không phải món thay thế đang chờ giao");

        return line;
    }

    /// <summary>Locks the request row while it is in one of <paramref name="statuses"/>; otherwise 404 / 409.</summary>
    private async Task LockRequestAsync(Guid borrowRequestId, string[] statuses, string wrongStatusMessage, CancellationToken ct)
    {
        var locked = await _uow.Repository<BorrowRequest>().Query()
            .Where(r => r.BorrowRequestId == borrowRequestId && statuses.Contains(r.Status))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, r => r.Status), ct);
        if (locked > 0)
            return;

        if (!await _uow.Repository<BorrowRequest>().QueryNoTracking().AnyAsync(r => r.BorrowRequestId == borrowRequestId, ct))
            throw new NotFoundException("Không tìm thấy đơn mượn");

        throw new ConflictException(wrongStatusMessage);
    }

    /// <summary>Admin, or a staff member assigned to the pickup lab (lab_room_staff).</summary>
    private static string ReturnIssueDescription(string condition, string requestCode)
    {
        if (condition == ReturnConditions.Lost)
            return $"Báo mất khi nhận trả đơn {requestCode}";

        return $"Phát hiện hỏng khi nhận trả đơn {requestCode}";
    }

    private async Task EnsurePickupStaffAsync(Guid roomId, CancellationToken ct)
    {
        if (!await IsPickupStaffAsync(roomId, ct))
            throw new ForbiddenException("Chỉ nhân viên phụ trách lab của đơn được thao tác với đơn này");
    }

    private async Task<bool> IsPickupStaffAsync(Guid roomId, CancellationToken ct)
    {
        if (_currentUser.IsInRole(RoleNames.Admin))
            return true;

        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        return await _uow.Repository<LabRoomStaff>().QueryNoTracking()
            .AnyAsync(s => s.RoomId == roomId && s.UserId == userId, ct);
    }

    private IQueryable<Guid> MyRoomIds()
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        return _uow.Repository<LabRoomStaff>().QueryNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => s.RoomId);
    }

    /// <summary>
    /// Admin sees every request; others see their own and their team's, their classes', the ones they approve, and
    /// (staff) those of the labs they are assigned to.
    /// </summary>
    private IQueryable<BorrowRequest> VisibleRequests()
    {
        var requests = _uow.Repository<BorrowRequest>().QueryNoTracking();
        if (_currentUser.IsInRole(RoleNames.Admin))
            return requests;

        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var isStaff = _currentUser.HasPermission(PermissionCodes.BorrowIssue);
        var myRooms = MyRoomIds();

        return requests.Where(r =>
            r.RequesterId == userId
            || (r.Project != null && r.Project.Team != null
                && (r.Project.Team.Leader.UserId == userId
                    || r.Project.Team.TeamMembers.Any(tm => tm.Student.UserId == userId
                                                            && tm.Status == TeamMemberStatuses.Accepted)))
            || (r.Class != null && r.Class.Instructor != null && r.Class.Instructor.UserId == userId)
            || r.ReviewedBy == userId
            || (isStaff && myRooms.Contains(r.RoomId)));
    }

    private static IQueryable<BorrowRequest> Filter(IQueryable<BorrowRequest> requests, BorrowRequestQueryParams query)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            requests = requests.Where(r => r.RequestCode.ToLower().Contains(keyword)
                                           || r.Requester.FullName.ToLower().Contains(keyword)
                                           || (r.Requester.StudentProfile != null
                                               && r.Requester.StudentProfile.StudentCode.ToLower().Contains(keyword))
                                           || (r.Project != null && r.Project.Title.ToLower().Contains(keyword))
                                           || (r.Project != null && r.Project.Team != null
                                               && (r.Project.Team.Leader.StudentCode.ToLower().Contains(keyword)
                                                   || r.Project.Team.TeamMembers.Any(tm =>
                                                       tm.Status == TeamMemberStatuses.Accepted
                                                       && tm.Student.StudentCode.ToLower().Contains(keyword)))));
        }

        var status = BorrowRequestStatuses.Normalize(query.Status);
        if (status != null)
            requests = requests.Where(r => r.Status == status);

        if (query.Overdue == true)
        {
            var overdueBefore = OverdueBefore();
            requests = requests.Where(r => BorrowedStatuses.Contains(r.Status) && r.DueDate < overdueBefore);
        }

        if (query.SemesterId.HasValue)
            requests = requests.Where(r => r.Class != null && r.Class.SemesterId == query.SemesterId.Value);

        return requests;
    }

    /// <summary>
    /// due_date is the start (00:00 Vietnam time) of the last day to return, so a request is overdue only once that whole
    /// day has passed: due_date is before this moment.
    /// </summary>
    private static DateTime OverdueBefore() => DateTime.UtcNow.AddDays(-1);

    private static Task<PagedResult<BorrowRequestResponse>> ToPagedResponses(
        IQueryable<BorrowRequest> requests, PageParams paging, CancellationToken ct, bool oldestFirst = false)
    {
        var overdueBefore = OverdueBefore();
        var ordered = oldestFirst
            ? requests.OrderBy(r => r.RequestDate).ThenBy(r => r.BorrowRequestId)
            : requests.OrderByDescending(r => r.RequestDate).ThenBy(r => r.BorrowRequestId);
        var result = ordered
            .Select(r => new BorrowRequestResponse
            {
                BorrowRequestId = r.BorrowRequestId,
                RequestCode = r.RequestCode,
                Status = r.Status,
                IsOverdue = BorrowedStatuses.Contains(r.Status) && r.DueDate < overdueBefore,
                RequesterId = r.RequesterId,
                RequesterName = r.Requester.FullName,
                ClassId = r.ClassId,
                ClassCode = r.Class != null ? r.Class.ClassCode : null,
                ProjectId = r.ProjectId,
                ProjectTitle = r.Project != null ? r.Project.Title : null,
                TeamName = r.Project != null && r.Project.Team != null ? r.Project.Team.TeamName : null,
                IsSupplementary = r.Purpose != null && r.Purpose.StartsWith(BorrowPurposes.SupplementaryPrefix),
                RoomId = r.RoomId,
                RoomCode = r.Room.RoomCode,
                RoomName = r.Room.RoomName,
                RequestDate = r.RequestDate,
                ApprovedAt = r.ApprovedAt,
                BorrowDate = r.BorrowDate,
                DueDate = r.DueDate,
                ReturnedAt = r.ReturnedAt,
                ItemCount = r.BorrowItems.Select(i => i.ComponentId).Distinct().Count(),
                HasLostItems = r.BorrowItems.Any(i => i.Status == BorrowItemStatuses.Lost),
                AllItemsLost = r.BorrowItems.Any() && r.BorrowItems.All(i => i.Status == BorrowItemStatuses.Lost),
            });

        return PagedResult<BorrowRequestResponse>.CreateAsync(result, paging, ct);
    }

    private sealed record UnitRow(Guid ItemId, string ItemCode, Guid ComponentId, string Status, Guid CabinetId, Guid RoomId,
        bool HasOpenIssue);

    private Task<List<UnitRow>> LoadUnitsAsync(List<Guid> itemIds, CancellationToken ct)
        => _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => itemIds.Contains(i.ItemId))
            .Select(i => new UnitRow(i.ItemId, i.ItemCode, i.ComponentId, i.Status, i.CabinetId, i.Cabinet.RoomId,
                i.IssueReports.Any(r => r.Status == IssueReportStatuses.Open)))
            .ToListAsync(ct);

    /// <summary>
    /// Error messages for chosen units that are unknown, of another component, in the wrong status or lab, or with an Open
    /// issue report.
    /// </summary>
    private static List<string> CheckUnits(
        List<UnitRow> units, List<Guid> chosen, Guid componentId, string status, Guid roomId, string wrongRoomText)
    {
        var errors = new List<string>();
        foreach (var itemId in chosen)
        {
            var unit = units.FirstOrDefault(u => u.ItemId == itemId);
            if (unit == null)
                errors.Add($"Không tìm thấy con có id {itemId}");
            else if (unit.ComponentId != componentId)
                errors.Add($"{unit.ItemCode}: không phải linh kiện của dòng này");
            else if (unit.Status != status)
                errors.Add($"{unit.ItemCode}: đang ở trạng thái {unit.Status}");
            else if (unit.RoomId != roomId)
                errors.Add($"{unit.ItemCode}: {wrongRoomText}");
            else if (unit.HasOpenIssue)
                errors.Add($"{unit.ItemCode}: đang có báo cáo sự cố chờ xử lý");
        }

        return errors;
    }

    /// <summary>
    /// Takes a CONSUMABLE quantity out of a lab, fullest cabinets first. Each cabinet update only succeeds while it still
    /// holds enough, so a parallel change gives 409 instead of negative stock.
    /// </summary>
    private async Task<List<(Guid CabinetId, int Quantity)>> TakeConsumableAsync(
        Guid componentId, Guid roomId, int quantity, DateTime now, CancellationToken ct)
    {
        var stocks = _uow.Repository<ConsumableStock>();
        var rows = await stocks.QueryNoTracking()
            .Where(s => s.ComponentId == componentId && s.Cabinet.RoomId == roomId && s.Quantity > 0)
            .OrderByDescending(s => s.Quantity).ThenBy(s => s.CabinetId)
            .Select(s => new { s.CabinetId, s.Quantity })
            .ToListAsync(ct);

        var taken = new List<(Guid CabinetId, int Quantity)>();
        var left = quantity;
        foreach (var row in rows)
        {
            if (left == 0)
                break;

            var take = Math.Min(left, row.Quantity);
            var updated = await stocks.Query()
                .Where(s => s.ComponentId == componentId && s.CabinetId == row.CabinetId && s.Quantity >= take)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(st => st.Quantity, st => st.Quantity - take)
                    .SetProperty(st => st.UpdatedAt, now), ct);
            if (updated == 0)
                throw new ConflictException(StockChangedMessage);

            taken.Add((row.CabinetId, take));
            left -= take;
        }

        if (left > 0)
            throw new ConflictException($"Lab chỉ còn {quantity - left}, không đủ {quantity}. {StockChangedMessage}");

        return taken;
    }

    private async Task AddConsumableAsync(Guid componentId, Guid cabinetId, int quantity, DateTime now, CancellationToken ct)
    {
        var stocks = _uow.Repository<ConsumableStock>();
        var added = await stocks.Query()
            .Where(s => s.ComponentId == componentId && s.CabinetId == cabinetId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(st => st.Quantity, st => st.Quantity + quantity)
                .SetProperty(st => st.UpdatedAt, now), ct);
        if (added > 0)
            return;

        await stocks.AddAsync(new ConsumableStock
        {
            ComponentId = componentId,
            CabinetId = cabinetId,
            Quantity = quantity,
            UpdatedAt = now,
        }, ct);
    }

    private static InventoryTransaction NewTransaction(
        string type, Guid componentId, Guid cabinetId, Guid? itemId, int quantityChange,
        Guid borrowRequestId, string requestCode, Guid userId, DateTime now) => new()
    {
        Type = type,
        ComponentId = componentId,
        CabinetId = cabinetId,
        ItemId = itemId,
        QuantityChange = quantityChange,
        Reason = $"Đơn mượn {requestCode}",
        BorrowRequestId = borrowRequestId,
        CreatedBy = userId,
        CreatedAt = now,
    };

    /// <summary>Components to check in handover photo (Pending for Issue, Issued for Return), one line per component.</summary>
    private async Task<List<HandoverPhotoCheck.Line>> LoadPhotoLinesAsync(Guid borrowRequestId, string itemStatus, CancellationToken ct)
    {
        var items = await _uow.Repository<BorrowItem>().QueryNoTracking()
            .Where(i => i.BorrowRequestId == borrowRequestId && i.Status == itemStatus)
            .Select(i => new PhotoItem(
                i.Component.ComponentCode,
                i.Component.ComponentName,
                i.Component.Unit,
                i.Component.TrackingType,
                i.Quantity))
            .ToListAsync(ct);

        return GroupPhotoLines(items);
    }

    /// <summary>
    /// Components to check in a return photo: the still-issued lines on the given approved return slip
    /// (or on every approved slip of the request when none is given), with the quantity on the slip;
    /// every issued line when no such slip line is found.
    /// </summary>
    private async Task<List<HandoverPhotoCheck.Line>> LoadReturnPhotoLinesAsync(
        Guid borrowRequestId, Guid? returnSlipId, CancellationToken ct)
    {
        var query = _uow.Repository<BorrowReturnSlipItem>().QueryNoTracking()
            .Where(s => s.ReturnSlip.BorrowRequestId == borrowRequestId
                        && s.ReturnSlip.Status == ReturnSlipStatuses.Approved
                        && s.BorrowItem.Status == BorrowItemStatuses.Issued);
        if (returnSlipId != null)
            query = query.Where(s => s.ReturnSlipId == returnSlipId);

        var items = await query
            .Select(s => new PhotoItem(
                s.BorrowItem.Component.ComponentCode,
                s.BorrowItem.Component.ComponentName,
                s.BorrowItem.Component.Unit,
                s.BorrowItem.Component.TrackingType,
                s.Quantity))
            .ToListAsync(ct);

        if (items.Count == 0)
            return await LoadPhotoLinesAsync(borrowRequestId, BorrowItemStatuses.Issued, ct);

        return GroupPhotoLines(items);
    }

    private sealed record PhotoItem(string ComponentCode, string ComponentName, string Unit, string TrackingType, int Quantity);

    private static List<HandoverPhotoCheck.Line> GroupPhotoLines(List<PhotoItem> items)
        => items
            .GroupBy(i => new { i.ComponentCode, i.ComponentName, i.Unit, i.TrackingType })
            .Select(g => new HandoverPhotoCheck.Line(
                g.Key.ComponentCode, g.Key.ComponentName, g.Key.Unit, g.Key.TrackingType, g.Sum(i => i.Quantity)))
            .OrderBy(l => l.ComponentName)
            .ToList();

    /// <summary>Student code on the card vs the borrower's (spaces and case ignored).</summary>
    private static string CompareStudentCard(StudentCardReading? reading, string? expectedStudentCode)
    {
        if (reading == null || !reading.IsStudentCard
                            || string.IsNullOrWhiteSpace(reading.StudentCode)
                            || string.IsNullOrWhiteSpace(expectedStudentCode))
            return StudentCardCheckResults.Unreadable;

        if (NormalizeCode(reading.StudentCode) == NormalizeCode(expectedStudentCode))
            return StudentCardCheckResults.Match;

        return StudentCardCheckResults.Mismatch;
    }

    private static string NormalizeCode(string code) => code.Replace(" ", string.Empty).Trim().ToUpperInvariant();

    private async Task SaveStockChangesAsync(CancellationToken ct)
    {
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException(StockChangedMessage);
        }
    }

    private async Task TryDeleteStoredFileAsync(string key)
    {
        try
        {
            await _fileStorage.DeleteAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete orphan handover photo {Key}", key);
        }
    }

    private static string? CleanText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        return text.Trim();
    }
}
