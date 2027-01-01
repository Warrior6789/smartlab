using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Common;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.Interfaces.AuditLogs;
using SmartLab.BLL.Interfaces.Inventory;
using SmartLab.BLL.Interfaces.Notifications;
using SmartLab.BLL.Mappings.Inventory;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Inventory;

/// <summary>
/// Inventory count of one cabinet: only lab staff of the cabinet's lab count it (InProgress) and submit the result
/// (Submitted); an approver (INVENTORY_AUDIT_APPROVE, not the person who counted) accepts it (Completed: stock is
/// adjusted, missing units become Lost, every change goes to inventory_transactions with the audit id) or sends it
/// back for a recount (InProgress again). Stock is never touched before approval.
/// </summary>
public class InventoryAuditService : IInventoryAuditService
{
    private const string RecountHint = "Hãy yêu cầu đếm lại";

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly INotificationSender _notifications;
    private readonly IAuditLogger _auditLogger;

    public InventoryAuditService(
        IUnitOfWork uow, ICurrentUserService currentUser, INotificationSender notifications, IAuditLogger auditLogger)
    {
        _uow = uow;
        _currentUser = currentUser;
        _notifications = notifications;
        _auditLogger = auditLogger;
    }

    private bool IsApprover => _currentUser.HasPermission(PermissionCodes.InventoryAuditApprove);

    public async Task<PagedResult<InventoryAuditResponse>> GetAuditsAsync(
        InventoryAuditQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var audits = _uow.Repository<InventoryAudit>().QueryNoTracking();

        if (!IsApprover)
        {
            var userId = _currentUser.UserId ?? throw new UnauthorizedException();
            audits = audits.Where(a =>
                (a.Room != null && a.Room.LabRoomStaffs.Any(s => s.UserId == userId))
                || (a.Cabinet != null && a.Cabinet.Room.LabRoomStaffs.Any(s => s.UserId == userId)));
        }

        if (query.CabinetId.HasValue)
            audits = audits.Where(a => a.CabinetId == query.CabinetId.Value);

        if (query.RoomId.HasValue)
            audits = audits.Where(a => (a.RoomId ?? a.Cabinet!.RoomId) == query.RoomId.Value);

        if (query.CategoryId.HasValue)
            audits = audits.Where(a => a.CategoryId == query.CategoryId.Value);

        var status = InventoryAuditStatuses.Normalize(query.Status);
        if (status != null)
            audits = audits.Where(a => a.Status == status);

        var result = audits
            .OrderByDescending(a => a.AuditDate).ThenBy(a => a.AuditId)
            .Select(a => new InventoryAuditResponse
            {
                AuditId = a.AuditId,
                CabinetId = a.CabinetId,
                CabinetCode = a.Cabinet != null ? a.Cabinet.CabinetCode : null,
                CabinetName = a.Cabinet != null ? a.Cabinet.CabinetName : null,
                RoomId = a.RoomId ?? a.Cabinet!.RoomId,
                RoomCode = a.Room != null ? a.Room.RoomCode : a.Cabinet!.Room.RoomCode,
                TrackingType = a.TrackingType,
                CategoryId = a.CategoryId,
                CategoryName = a.Category != null ? a.Category.CategoryName : null,
                AuditorId = a.AuditorId,
                AuditorName = a.Auditor.FullName,
                AuditDate = a.AuditDate,
                Status = a.Status,
                Note = a.Note,
                SubmittedAt = a.SubmittedAt,
                ReviewedById = a.ReviewedBy,
                ReviewedByName = a.ReviewedByNavigation != null ? a.ReviewedByNavigation.FullName : null,
                ReviewedAt = a.ReviewedAt,
                ReviewNote = a.ReviewNote,
                DifferenceCount = a.Status == InventoryAuditStatuses.Completed
                    ? a.InventoryTransactions.Count
                    : a.InventoryAuditCounts.Count(c => c.CountedQuantity != c.SystemQuantity && c.Component.TrackingType == ComponentTrackingTypes.Consumable) + a.Items.Count,
            });

        var page = await PagedResult<InventoryAuditResponse>.CreateAsync(result, paging, ct);
        var completedIds = page.Items
            .Where(a => a.Status == InventoryAuditStatuses.Completed)
            .Select(a => a.AuditId)
            .ToList();
        if (completedIds.Count > 0)
        {
            var unresolved = await CountUnresolvedExtrasAsync(completedIds, ct);
            foreach (var item in page.Items)
                item.UnresolvedExtrasCount = unresolved.GetValueOrDefault(item.AuditId);
        }

        return page;
    }

    public async Task<InventoryAuditDetailResponse> GetAuditByIdAsync(Guid auditId, CancellationToken ct = default)
    {
        var audit = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                        .Where(a => a.AuditId == auditId)
                        .Select(a => new InventoryAuditDetailResponse
                        {
                            AuditId = a.AuditId,
                            CabinetId = a.CabinetId,
                            CabinetCode = a.Cabinet != null ? a.Cabinet.CabinetCode : null,
                            CabinetName = a.Cabinet != null ? a.Cabinet.CabinetName : null,
                            RoomId = a.RoomId ?? a.Cabinet!.RoomId,
                            RoomCode = a.Room != null ? a.Room.RoomCode : a.Cabinet!.Room.RoomCode,
                            TrackingType = a.TrackingType,
                            CategoryId = a.CategoryId,
                            CategoryName = a.Category != null ? a.Category.CategoryName : null,
                            AuditorId = a.AuditorId,
                            AuditorName = a.Auditor.FullName,
                            AuditDate = a.AuditDate,
                            Status = a.Status,
                            Note = a.Note,
                            SubmittedAt = a.SubmittedAt,
                            ReviewedById = a.ReviewedBy,
                            ReviewedByName = a.ReviewedByNavigation != null ? a.ReviewedByNavigation.FullName : null,
                            ReviewedAt = a.ReviewedAt,
                            ReviewNote = a.ReviewNote,
                            DifferenceCount = a.Status == InventoryAuditStatuses.Completed
                                ? a.InventoryTransactions.Count
                                : a.InventoryAuditCounts.Count(c => c.CountedQuantity != c.SystemQuantity && c.Component.TrackingType == ComponentTrackingTypes.Consumable) + a.Items.Count,
                        })
                        .FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Không tìm thấy phiên kiểm kê");

        await EnsureLabStaffOfRoomAsync(audit.RoomId, ct);

        if (audit.Status == InventoryAuditStatuses.InProgress)
        {
            var includeConsumables = audit.TrackingType == null || audit.TrackingType == ComponentTrackingTypes.Consumable;
            if (includeConsumables)
            {
                var stockQuery = _uow.Repository<ConsumableStock>().QueryNoTracking()
                    .Where(st => st.Quantity > 0 && st.Cabinet.RoomId == audit.RoomId);
                if (audit.CabinetId.HasValue)
                    stockQuery = stockQuery.Where(st => st.CabinetId == audit.CabinetId.Value);
                if (audit.CategoryId.HasValue)
                    stockQuery = stockQuery.Where(st => st.Component.CategoryId == audit.CategoryId.Value);

                var stockRows = await stockQuery
                    .Select(st => new
                    {
                        st.ComponentId,
                        ComponentCode = st.Component.ShortCode ?? st.Component.ComponentCode,
                        st.Component.ComponentName,
                        st.Cabinet.CabinetCode,
                        st.Quantity,
                    })
                    .ToListAsync(ct);

                audit.Consumables = stockRows
                    .GroupBy(st => st.ComponentId)
                    .OrderBy(g => g.First().ComponentCode)
                    .Select(g => new AuditConsumableLineResponse
                    {
                        ComponentId = g.Key,
                        ComponentCode = g.First().ComponentCode,
                        ComponentName = g.First().ComponentName,
                        CabinetCode = string.Join(", ", g.Select(x => x.CabinetCode).Distinct()),
                        SystemQuantity = g.Sum(x => x.Quantity),
                    })
                    .ToList();
            }

            var includeTracked = audit.TrackingType == null || audit.TrackingType != ComponentTrackingTypes.Consumable;
            if (includeTracked)
            {
                var itemQuery = _uow.Repository<ComponentItem>().QueryNoTracking()
                    .Where(i => i.Status == ComponentItemStatuses.Available && i.Cabinet.RoomId == audit.RoomId);
                if (audit.CabinetId.HasValue)
                    itemQuery = itemQuery.Where(i => i.CabinetId == audit.CabinetId.Value);
                if (!string.IsNullOrEmpty(audit.TrackingType))
                    itemQuery = itemQuery.Where(i => i.Component.TrackingType == audit.TrackingType);
                if (audit.CategoryId.HasValue)
                    itemQuery = itemQuery.Where(i => i.Component.CategoryId == audit.CategoryId.Value);

                audit.Items = await itemQuery
                    .OrderBy(i => i.Component.ComponentCode).ThenBy(i => i.ItemCode)
                    .Select(i => new AuditItemLineResponse
                    {
                        ItemId = i.ItemId,
                        ItemCode = i.ItemCode,
                        SerialNumber = i.SerialNumber,
                        ComponentId = i.ComponentId,
                        ComponentCode = i.Component.ShortCode ?? i.Component.ComponentCode,
                        ComponentName = i.Component.ComponentName,
                        CabinetCode = i.Cabinet.CabinetCode,
                        Status = i.Status,
                    })
                    .ToListAsync(ct);
            }

            var draft = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                .Where(a => a.AuditId == auditId)
                .Select(a => new { a.Draft, a.DraftSavedAt })
                .FirstAsync(ct);
            audit.Draft = InventoryAuditDraftMappings.FromJson(draft.Draft, draft.DraftSavedAt);
        }
        else if (audit.Status == InventoryAuditStatuses.Submitted || audit.Status == InventoryAuditStatuses.Completed)
        {
            audit.SubmittedCounts = await _uow.Repository<InventoryAuditCount>().QueryNoTracking()
                .Where(c => c.AuditId == auditId)
                .OrderBy(c => c.Component.ComponentCode)
                .Select(c => new AuditSubmittedCountResponse
                {
                    ComponentId = c.ComponentId,
                    ComponentCode = c.Component.ShortCode ?? c.Component.ComponentCode,
                    ComponentName = c.Component.ComponentName,
                    Unit = c.Component.Unit,
                    SystemQuantity = c.SystemQuantity,
                    CountedQuantity = c.CountedQuantity,
                    Difference = c.CountedQuantity - c.SystemQuantity,
                })
                .ToListAsync(ct);

            audit.MissingItems = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                .Where(a => a.AuditId == auditId)
                .SelectMany(a => a.Items)
                .OrderBy(i => i.Component.ComponentCode).ThenBy(i => i.ItemCode)
                .Select(i => new AuditItemLineResponse
                {
                    ItemId = i.ItemId,
                    ItemCode = i.ItemCode,
                    SerialNumber = i.SerialNumber,
                    ComponentId = i.ComponentId,
                    ComponentCode = i.Component.ShortCode ?? i.Component.ComponentCode,
                    ComponentName = i.Component.ComponentName,
                    Unit = i.Component.Unit,
                    UnitPrice = i.PurchasePrice ?? (i.ReceiptItem != null ? (decimal?)i.ReceiptItem.UnitPrice : null),
                    Status = i.Status,
                })
                .ToListAsync(ct);

            var includeTracked = audit.TrackingType == null || audit.TrackingType != ComponentTrackingTypes.Consumable;
            if (includeTracked)
            {
                var missingIds = audit.MissingItems.Select(m => m.ItemId).ToList();
                var itemQuery = _uow.Repository<ComponentItem>().QueryNoTracking()
                    .Where(i => (i.Status == ComponentItemStatuses.Available || missingIds.Contains(i.ItemId))
                                && i.Cabinet.RoomId == audit.RoomId);
                if (audit.CabinetId.HasValue)
                    itemQuery = itemQuery.Where(i => i.CabinetId == audit.CabinetId.Value);
                if (!string.IsNullOrEmpty(audit.TrackingType))
                    itemQuery = itemQuery.Where(i => i.Component.TrackingType == audit.TrackingType);
                if (audit.CategoryId.HasValue)
                    itemQuery = itemQuery.Where(i => i.Component.CategoryId == audit.CategoryId.Value);

                var trackedGroups = await itemQuery
                    .GroupBy(i => new
                    {
                        i.ComponentId,
                        Code = i.Component.ShortCode ?? i.Component.ComponentCode,
                        i.Component.ComponentName,
                        i.Component.Unit,
                    })
                    .OrderBy(g => g.Key.Code)
                    .Select(g => new
                    {
                        g.Key.ComponentId,
                        g.Key.Code,
                        g.Key.ComponentName,
                        g.Key.Unit,
                        SystemQuantity = g.Count(),
                    })
                    .ToListAsync(ct);

                var missingByComponent = audit.MissingItems
                    .GroupBy(m => m.ComponentId)
                    .ToDictionary(g => g.Key, g => g.Count());

                var existingIds = audit.SubmittedCounts.Select(s => s.ComponentId).ToHashSet();
                foreach (var group in trackedGroups)
                {
                    if (existingIds.Contains(group.ComponentId)) continue;
                    var missing = missingByComponent.GetValueOrDefault(group.ComponentId);
                    var counted = Math.Max(0, group.SystemQuantity - missing);
                    audit.SubmittedCounts.Add(new AuditSubmittedCountResponse
                    {
                        ComponentId = group.ComponentId,
                        ComponentCode = group.Code,
                        ComponentName = group.ComponentName,
                        Unit = group.Unit,
                        SystemQuantity = group.SystemQuantity,
                        CountedQuantity = counted,
                        Difference = counted - group.SystemQuantity,
                    });
                }
            }

            if (audit.SubmittedCounts.Count > 0)
            {
                var compIds = audit.SubmittedCounts.Select(s => s.ComponentId).Distinct().ToList();
                var receiptPrices = await _uow.Repository<StockReceiptItem>().QueryNoTracking()
                    .Where(ri => compIds.Contains(ri.ComponentId) && ri.Receipt.Status == StockReceiptStatuses.Completed)
                    .OrderByDescending(ri => ri.Receipt.ReceivedAt)
                    .Select(ri => new { ri.ComponentId, ri.UnitPrice })
                    .ToListAsync(ct);
                var priceByComp = new Dictionary<Guid, decimal>();
                foreach (var rp in receiptPrices)
                    priceByComp.TryAdd(rp.ComponentId, rp.UnitPrice);

                var missingByCompPrices = audit.MissingItems
                    .GroupBy(m => m.ComponentId)
                    .ToDictionary(g => g.Key, g => g.ToList());

                foreach (var sc in audit.SubmittedCounts)
                {
                    if (missingByCompPrices.TryGetValue(sc.ComponentId, out var missingList) && missingList.Count > 0)
                    {
                        var knownPrices = missingList.Where(m => m.UnitPrice.HasValue).Select(m => m.UnitPrice!.Value).ToList();
                        sc.UnitPrice = knownPrices.Count > 0
                            ? knownPrices[0]
                            : (priceByComp.TryGetValue(sc.ComponentId, out var p) ? p : (decimal?)null);
                        sc.DifferenceValue = knownPrices.Count > 0
                            ? -knownPrices.Sum()
                            : (sc.UnitPrice.HasValue ? sc.Difference * sc.UnitPrice.Value : (decimal?)null);
                    }
                    else
                    {
                        sc.UnitPrice = priceByComp.TryGetValue(sc.ComponentId, out var p) ? p : (decimal?)null;
                        sc.DifferenceValue = sc.UnitPrice.HasValue ? sc.Difference * sc.UnitPrice.Value : (decimal?)null;
                    }
                }
            }
        }

        if (audit.Status != InventoryAuditStatuses.InProgress && audit.Status != InventoryAuditStatuses.Submitted)
        {
            audit.Differences = await InventoryTransactionService.ToResponses(
                    _uow.Repository<InventoryTransaction>().QueryNoTracking()
                        .Where(t => t.AuditId == auditId)
                        .OrderBy(t => t.Component.ComponentCode)
                        .ThenBy(t => t.Item != null ? t.Item.ItemCode : null)
                        .ThenBy(t => t.TransactionId))
                .ToListAsync(ct);
        }

        if (audit.Status != InventoryAuditStatuses.InProgress)
            audit.Extras = await LoadExtrasAsync(auditId, audit.CabinetId, audit.RoomId, ct);

        if (audit.Status == InventoryAuditStatuses.Completed)
            audit.UnresolvedExtrasCount = audit.Extras.Count(IsExtraUnresolved);

        return audit;
    }

    public async Task<InventoryAuditDetailResponse> StartAuditAsync(
        StartInventoryAuditRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var trackingType = ComponentTrackingTypes.Normalize(request.TrackingType);
        Guid? categoryId = request.CategoryId.HasValue && request.CategoryId.Value != Guid.Empty
            ? request.CategoryId.Value
            : null;
        if (categoryId.HasValue)
        {
            var categoryExists = await _uow.Repository<ComponentCategory>().QueryNoTracking()
                .AnyAsync(c => c.CategoryId == categoryId.Value, ct);
            if (!categoryExists)
                throw new NotFoundException("Không tìm thấy danh mục linh kiện");
        }

        Guid roomId;
        Guid? cabinetId = request.CabinetId.HasValue && request.CabinetId.Value != Guid.Empty
            ? request.CabinetId.Value
            : null;

        if (cabinetId.HasValue)
        {
            var cab = await _uow.Repository<StorageCabinet>().QueryNoTracking()
                          .Where(c => c.CabinetId == cabinetId.Value)
                          .Select(c => new { c.Status, c.RoomId })
                          .FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Không tìm thấy tủ");
            if (cab.Status != CabinetStatuses.Active)
                throw new BadRequestException("Tủ đã ngừng hoạt động");
            roomId = cab.RoomId;
        }
        else if (request.RoomId.HasValue && request.RoomId.Value != Guid.Empty)
        {
            var roomExists = await _uow.Repository<LabRoom>().QueryNoTracking()
                .AnyAsync(r => r.RoomId == request.RoomId.Value, ct);
            if (!roomExists)
                throw new NotFoundException("Không tìm thấy phòng lab");
            roomId = request.RoomId.Value;
        }
        else
        {
            throw new BadRequestException("Vui lòng chọn phòng lab để kiểm kê");
        }

        await EnsureCountedByLabStaffOfRoomAsync(roomId, ct);

        var hasConsumables = (trackingType == null || trackingType == ComponentTrackingTypes.Consumable)
            && await _uow.Repository<ConsumableStock>().QueryNoTracking()
                .AnyAsync(st => st.Quantity > 0
                                && st.Cabinet.RoomId == roomId
                                && (!cabinetId.HasValue || st.CabinetId == cabinetId.Value)
                                && (!categoryId.HasValue || st.Component.CategoryId == categoryId.Value), ct);

        var hasUnits = (trackingType == null || trackingType != ComponentTrackingTypes.Consumable)
            && await _uow.Repository<ComponentItem>().QueryNoTracking()
                .AnyAsync(i => i.Status == ComponentItemStatuses.Available
                               && i.Cabinet.RoomId == roomId
                               && (!cabinetId.HasValue || i.CabinetId == cabinetId.Value)
                               && (trackingType == null || i.Component.TrackingType == trackingType)
                               && (!categoryId.HasValue || i.Component.CategoryId == categoryId.Value), ct);

        if (!hasConsumables && !hasUnits)
            throw new BadRequestException("Phạm vi kiểm kê đang trống, không có linh kiện nào để kiểm");

        await using var tx = await _uow.BeginTransactionAsync(ct);

        var audits = _uow.Repository<InventoryAudit>();
        var open = await audits.QueryNoTracking()
            .AnyAsync(a => (a.RoomId ?? a.Cabinet!.RoomId) == roomId
                           && a.CabinetId == cabinetId
                           && a.TrackingType == trackingType
                           && a.CategoryId == categoryId
                           && (a.Status == InventoryAuditStatuses.InProgress || a.Status == InventoryAuditStatuses.Submitted), ct);
        if (open)
            throw new ConflictException("Phạm vi này đang có phiên kiểm kê chưa xong (đang kiểm hoặc chờ duyệt)");

        var audit = new InventoryAudit
        {
            CabinetId = cabinetId,
            RoomId = roomId,
            TrackingType = trackingType,
            CategoryId = categoryId,
            AuditorId = userId,
            AuditDate = DateTime.UtcNow,
            Status = InventoryAuditStatuses.InProgress,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
        };
        await audits.AddAsync(audit, ct);
        await _uow.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        return await GetAuditByIdAsync(audit.AuditId, ct);
    }

    public async Task<AuditDraftResponse> SaveDraftAsync(
        Guid auditId, SaveInventoryAuditDraftRequest request, CancellationToken ct = default)
    {
        var audit = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                        .Where(a => a.AuditId == auditId)
                        .Select(a => new { RoomId = a.RoomId ?? a.Cabinet!.RoomId, a.Status })
                        .FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Không tìm thấy phiên kiểm kê");
        await EnsureCountedByLabStaffOfRoomAsync(audit.RoomId, ct);
        if (audit.Status != InventoryAuditStatuses.InProgress)
            throw new ConflictException("Phiên kiểm kê không ở trạng thái đang kiểm");

        var json = InventoryAuditDraftMappings.ToJson(request);
        string? note = null;
        if (!string.IsNullOrWhiteSpace(request.Note))
            note = request.Note.Trim();
        var now = DateTime.UtcNow;

        var saved = await _uow.Repository<InventoryAudit>().Query()
            .Where(a => a.AuditId == auditId && a.Status == InventoryAuditStatuses.InProgress)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Draft, json)
                .SetProperty(a => a.DraftSavedAt, now)
                .SetProperty(a => a.Note, note), ct);
        if (saved == 0)
            throw new ConflictException("Phiên kiểm kê vừa được gửi hoặc hủy bởi người khác");

        return InventoryAuditDraftMappings.FromJson(json, now)!;
    }

    public async Task<InventoryAuditDetailResponse> SubmitAuditAsync(
        Guid auditId, SubmitInventoryAuditRequest request, CancellationToken ct = default)
    {
        var audit = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                        .Where(a => a.AuditId == auditId)
                        .Select(a => new { a.CabinetId, RoomId = a.RoomId ?? a.Cabinet!.RoomId, a.TrackingType, a.CategoryId, a.Status, a.Note })
                        .FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Không tìm thấy phiên kiểm kê");
        await EnsureCountedByLabStaffOfRoomAsync(audit.RoomId, ct);
        if (audit.Status != InventoryAuditStatuses.InProgress)
            throw new ConflictException("Phiên kiểm kê không ở trạng thái đang kiểm");

        var countedIds = request.Consumables.Select(l => l.ComponentId).ToList();
        if (countedIds.Count > 0)
        {
            var consumableIds = await _uow.Repository<Component>().QueryNoTracking()
                .Where(c => countedIds.Contains(c.ComponentId) && c.TrackingType == ComponentTrackingTypes.Consumable)
                .Select(c => c.ComponentId)
                .ToListAsync(ct);
            if (consumableIds.Count < countedIds.Count)
                throw new BadRequestException(
                    $"Có {countedIds.Count - consumableIds.Count} dòng vật tư không phải linh kiện tiêu hao, linh kiện theo từng con hãy báo trong danh sách con bị mất");
        }

        var missingIds = request.MissingItemIds;
        var now = DateTime.UtcNow;
        await using var tx = await _uow.BeginTransactionAsync(ct);

        var note = audit.Note;
        if (!string.IsNullOrWhiteSpace(request.Note))
            note = request.Note.Trim();

        var submitted = await _uow.Repository<InventoryAudit>().Query()
            .Where(a => a.AuditId == auditId && a.Status == InventoryAuditStatuses.InProgress)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, InventoryAuditStatuses.Submitted)
                .SetProperty(a => a.SubmittedAt, now)
                .SetProperty(a => a.Note, note)
                .SetProperty(a => a.Draft, (string?)null)
                .SetProperty(a => a.DraftSavedAt, (DateTime?)null), ct);
        if (submitted == 0)
            throw new ConflictException("Phiên kiểm kê vừa được gửi hoặc hủy bởi người khác");

        var tracked = await _uow.Repository<InventoryAudit>().Query()
            .Include(a => a.Items)
            .FirstAsync(a => a.AuditId == auditId, ct);
        tracked.Items.Clear();
        await _uow.Repository<InventoryAuditCount>().Query()
            .Where(c => c.AuditId == auditId)
            .ExecuteDeleteAsync(ct);
        await _uow.Repository<InventoryAuditExtra>().Query()
            .Where(e => e.AuditId == auditId)
            .ExecuteDeleteAsync(ct);

        await AddExtrasAsync(tracked, request.Extras, ct);

        if (missingIds.Count > 0)
        {
            var itemsQuery = _uow.Repository<ComponentItem>().Query()
                .Where(i => missingIds.Contains(i.ItemId)
                            && i.Cabinet.RoomId == audit.RoomId
                            && i.Status == ComponentItemStatuses.Available);
            if (audit.CabinetId.HasValue)
                itemsQuery = itemsQuery.Where(i => i.CabinetId == audit.CabinetId.Value);
            if (audit.CategoryId.HasValue)
                itemsQuery = itemsQuery.Where(i => i.Component.CategoryId == audit.CategoryId.Value);

            var items = await itemsQuery.ToListAsync(ct);
            if (items.Count < missingIds.Count)
                throw new BadRequestException(
                    $"Có {missingIds.Count - items.Count} con không nằm trong phạm vi kiểm kê này hoặc không ở trạng thái {ComponentItemStatuses.Available}");

            foreach (var item in items)
                tracked.Items.Add(item);
        }

        if (countedIds.Count > 0)
        {
            var stockQuery = _uow.Repository<ConsumableStock>().QueryNoTracking()
                .Where(st => st.Cabinet.RoomId == audit.RoomId && countedIds.Contains(st.ComponentId));
            if (audit.CabinetId.HasValue)
                stockQuery = stockQuery.Where(st => st.CabinetId == audit.CabinetId.Value);

            var systemQuantities = await stockQuery
                .GroupBy(st => st.ComponentId)
                .Select(g => new { ComponentId = g.Key, Quantity = g.Sum(x => x.Quantity) })
                .ToDictionaryAsync(x => x.ComponentId, x => x.Quantity, ct);

            if (audit.CabinetId.HasValue)
            {
                var foundMoreIds = request.Consumables
                    .Where(c => c.CountedQuantity > systemQuantities.GetValueOrDefault(c.ComponentId))
                    .Select(c => c.ComponentId)
                    .ToList();
                await CabinetRules.EnsureAcceptsAsync(_uow, audit.CabinetId.Value, foundMoreIds, ct);
            }

            foreach (var count in request.Consumables)
            {
                tracked.InventoryAuditCounts.Add(new InventoryAuditCount
                {
                    ComponentId = count.ComponentId,
                    SystemQuantity = systemQuantities.GetValueOrDefault(count.ComponentId),
                    CountedQuantity = count.CountedQuantity
                                      ?? throw new BadRequestException("Số đếm thực tế là bắt buộc"),
                });
            }
        }

        var includeTrackedSnapshot = audit.TrackingType == null || audit.TrackingType != ComponentTrackingTypes.Consumable;
        if (includeTrackedSnapshot)
        {
            var itemQuery = _uow.Repository<ComponentItem>().QueryNoTracking()
                .Where(i => i.Status == ComponentItemStatuses.Available && i.Cabinet.RoomId == audit.RoomId);
            if (audit.CabinetId.HasValue)
                itemQuery = itemQuery.Where(i => i.CabinetId == audit.CabinetId.Value);
            if (!string.IsNullOrEmpty(audit.TrackingType))
                itemQuery = itemQuery.Where(i => i.Component.TrackingType == audit.TrackingType);

            var trackedGroups = await itemQuery
                .GroupBy(i => i.ComponentId)
                .Select(g => new { ComponentId = g.Key, SystemQuantity = g.Count() })
                .ToListAsync(ct);

            var missingByComp = tracked.Items
                .GroupBy(i => i.ComponentId)
                .ToDictionary(g => g.Key, g => g.Count());

            var alreadyAdded = tracked.InventoryAuditCounts.Select(c => c.ComponentId).ToHashSet();
            foreach (var group in trackedGroups)
            {
                if (alreadyAdded.Contains(group.ComponentId)) continue;
                var missing = missingByComp.GetValueOrDefault(group.ComponentId);
                tracked.InventoryAuditCounts.Add(new InventoryAuditCount
                {
                    ComponentId = group.ComponentId,
                    SystemQuantity = group.SystemQuantity,
                    CountedQuantity = Math.Max(0, group.SystemQuantity - missing),
                });
            }
        }

        await _auditLogger.AddAsync(AuditActions.SubmitAudit, nameof(InventoryAudit), auditId.ToString(),
            newValue: new { Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim() }, ct: ct);
        await _uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await NotifyManagersSubmittedAsync(auditId, audit.RoomId, audit.CabinetId, audit.TrackingType, ct);

        return await GetAuditByIdAsync(auditId, ct);
    }

    public async Task<InventoryAuditDetailResponse> ApproveAuditAsync(
        Guid auditId, ApproveInventoryAuditRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var audit = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                        .Where(a => a.AuditId == auditId)
                        .Select(a => new { a.CabinetId, RoomId = a.RoomId ?? a.Cabinet!.RoomId, a.TrackingType, a.Status, a.AuditorId })
                        .FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Không tìm thấy phiên kiểm kê");
        if (audit.Status != InventoryAuditStatuses.Submitted)
            throw new ConflictException("Chỉ duyệt được phiên kiểm kê đang chờ duyệt");
        if (audit.AuditorId == userId && !_currentUser.IsInRole(RoleNames.Admin))
            throw new ForbiddenException("Người duyệt phải khác người đã kiểm kê");

        var now = DateTime.UtcNow;
        await using var tx = await _uow.BeginTransactionAsync(ct);

        var approved = await _uow.Repository<InventoryAudit>().Query()
            .Where(a => a.AuditId == auditId && a.Status == InventoryAuditStatuses.Submitted)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, InventoryAuditStatuses.Completed)
                .SetProperty(a => a.ReviewedBy, (Guid?)userId)
                .SetProperty(a => a.ReviewedAt, (DateTime?)now)
                .SetProperty(a => a.ReviewNote, string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim()), ct);
        if (approved == 0)
            throw new ConflictException("Phiên kiểm kê vừa được duyệt hoặc trả lại bởi người khác");

        await ApplyConsumableCountsAsync(auditId, audit.RoomId, audit.CabinetId, userId, now, ct);
        await MarkMissingItemsLostAsync(auditId, audit.RoomId, audit.CabinetId, userId, now, ct);
        await _auditLogger.AddAsync(AuditActions.ApproveAudit, nameof(InventoryAudit), auditId.ToString(),
            newValue: new { Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim() }, ct: ct);

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Tồn kho vừa thay đổi bởi thao tác khác, vui lòng thử lại");
        }

        await tx.CommitAsync(ct);

        await NotifyAuditorAsync(auditId, audit.AuditorId, audit.RoomId, audit.CabinetId, audit.TrackingType, "đã được duyệt", ct);

        var detail = await GetAuditByIdAsync(auditId, ct);

        var touchedIds = detail.Differences.Select(d => d.ComponentId).Distinct().ToList();
        detail.ReservationShortages = await RoomStock.GetShortagesAsync(_uow, audit.RoomId, touchedIds, ct);

        return detail;
    }

    public async Task<InventoryAuditDetailResponse> RequestRecountAsync(
        Guid auditId, RecountInventoryAuditRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var audit = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                        .Where(a => a.AuditId == auditId)
                        .Select(a => new { a.CabinetId, RoomId = a.RoomId ?? a.Cabinet!.RoomId, a.TrackingType, a.Status, a.AuditorId })
                        .FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Không tìm thấy phiên kiểm kê");
        if (audit.Status != InventoryAuditStatuses.Submitted)
            throw new ConflictException("Chỉ yêu cầu đếm lại được phiên kiểm kê đang chờ duyệt");

        var now = DateTime.UtcNow;
        await using var tx = await _uow.BeginTransactionAsync(ct);

        var reopened = await _uow.Repository<InventoryAudit>().Query()
            .Where(a => a.AuditId == auditId && a.Status == InventoryAuditStatuses.Submitted)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Status, InventoryAuditStatuses.InProgress)
                .SetProperty(a => a.ReviewedBy, (Guid?)userId)
                .SetProperty(a => a.ReviewedAt, (DateTime?)now)
                .SetProperty(a => a.ReviewNote, request.Reason.Trim()), ct);
        if (reopened == 0)
            throw new ConflictException("Phiên kiểm kê vừa được duyệt hoặc trả lại bởi người khác");

        var tracked = await _uow.Repository<InventoryAudit>().Query()
            .Include(a => a.Items)
            .FirstAsync(a => a.AuditId == auditId, ct);
        tracked.Items.Clear();
        await _uow.Repository<InventoryAuditCount>().Query()
            .Where(c => c.AuditId == auditId)
            .ExecuteDeleteAsync(ct);
        await _uow.Repository<InventoryAuditExtra>().Query()
            .Where(e => e.AuditId == auditId)
            .ExecuteDeleteAsync(ct);

        await _auditLogger.AddAsync(AuditActions.RecountAudit, nameof(InventoryAudit), auditId.ToString(),
            newValue: new { Reason = request.Reason.Trim() }, ct: ct);
        await _uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        await NotifyAuditorAsync(auditId, audit.AuditorId, audit.RoomId, audit.CabinetId, audit.TrackingType, "bị yêu cầu đếm lại", ct);

        return await GetAuditByIdAsync(auditId, ct);
    }

    public async Task CancelAuditAsync(Guid auditId, CancellationToken ct = default)
    {
        var audit = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                        .Where(a => a.AuditId == auditId)
                        .Select(a => new { RoomId = a.RoomId ?? a.Cabinet!.RoomId, a.Status })
                        .FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Không tìm thấy phiên kiểm kê");
        await EnsureCountedByLabStaffOfRoomAsync(audit.RoomId, ct);
        if (audit.Status != InventoryAuditStatuses.InProgress)
            throw new ConflictException("Chỉ hủy được phiên đang kiểm (phiên chờ duyệt phải được duyệt hoặc yêu cầu đếm lại)");

        var deleted = await _uow.Repository<InventoryAudit>().Query()
            .Where(a => a.AuditId == auditId && a.Status == InventoryAuditStatuses.InProgress)
            .ExecuteDeleteAsync(ct);
        if (deleted == 0)
            throw new ConflictException("Phiên kiểm kê vừa được gửi hoặc hủy bởi người khác");
    }

    /// <summary>
    /// Approvers may work on every cabinet; other users (Lab Staff) only on cabinets of a lab they are assigned to.
    /// </summary>
    /// <summary>Viewing an audit: approvers see every cabinet, lab staff only the cabinets of their labs.</summary>
    private async Task AddExtrasAsync(InventoryAudit audit, List<AuditExtraRequest> extras, CancellationToken ct)
    {
        if (extras.Count == 0)
            return;

        var componentIds = extras.Where(e => e.ComponentId.HasValue).Select(e => e.ComponentId!.Value).Distinct().ToList();
        if (componentIds.Count > 0)
        {
            var known = await _uow.Repository<Component>().QueryNoTracking()
                .CountAsync(c => componentIds.Contains(c.ComponentId), ct);
            if (known < componentIds.Count)
                throw new BadRequestException("Có thiết bị thừa chọn linh kiện không tồn tại");

            var roomId = audit.RoomId ?? await _uow.Repository<StorageCabinet>().QueryNoTracking()
                .Where(c => c.CabinetId == audit.CabinetId)
                .Select(c => c.RoomId)
                .FirstAsync(ct);
            await LabComponents.EnsureCountableAsync(_uow, roomId, componentIds, ct);
        }

        var now = DateTime.UtcNow;
        foreach (var extra in extras)
        {
            var code = extra.ItemCode?.Trim().ToUpperInvariant();
            audit.InventoryAuditExtras.Add(new InventoryAuditExtra
            {
                ItemCode = string.IsNullOrEmpty(code) ? null : code,
                ComponentId = extra.ComponentId,
                Note = string.IsNullOrWhiteSpace(extra.Note) ? null : extra.Note.Trim(),
                CreatedAt = now,
            });
        }
    }

    /// <summary>Looks each extra unit up by its label code, so the inventory manager sees what it is and what to do.</summary>
    private async Task<List<AuditExtraResponse>> LoadExtrasAsync(Guid auditId, Guid? cabinetId, Guid roomId, CancellationToken ct)
    {
        var extras = await _uow.Repository<InventoryAuditExtra>().QueryNoTracking()
            .Where(e => e.AuditId == auditId)
            .OrderBy(e => e.CreatedAt).ThenBy(e => e.ExtraId)
            .Select(e => new
            {
                e.ExtraId,
                e.ItemCode,
                e.Note,
                e.ComponentId,
                ComponentName = e.Component != null ? e.Component.ComponentName : null,
                e.ReceiptId,
                ReceiptCode = e.Receipt != null ? e.Receipt.ReceiptCode : null,
            })
            .ToListAsync(ct);

        var codes = extras.Where(e => e.ItemCode != null).Select(e => e.ItemCode!).Distinct().ToList();
        var units = await _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => codes.Contains(i.ItemCode))
            .Select(i => new
            {
                i.ItemId,
                i.ItemCode,
                i.SerialNumber,
                i.Status,
                i.ComponentId,
                i.Component.ComponentName,
                i.CabinetId,
                i.Cabinet.CabinetCode,
                i.Cabinet.RoomId,
                RoomCode = i.Cabinet.Room.RoomCode,
                Loan = i.BorrowItems
                    .Where(b => b.Status == BorrowItemStatuses.Issued)
                    .Select(b => new
                    {
                        b.BorrowRequestId,
                        b.BorrowRequest.RequestCode,
                        Slip = b.BorrowReturnSlipItems
                            .Where(s => s.ReturnSlip.Status == "Pending" || s.ReturnSlip.Status == "Approved")
                            .OrderByDescending(s => s.ReturnSlip.CreatedAt)
                            .Select(s => new { s.ReturnSlipId, s.ReturnSlip.SlipCode })
                            .FirstOrDefault(),
                    })
                    .FirstOrDefault(),
                DisposalReason = i.Status == ComponentItemStatuses.Retired
                    ? i.StockDisposalItems
                        .Where(sdi => sdi.Disposal.Status == StockDisposalStatuses.Completed)
                        .OrderByDescending(sdi => sdi.Disposal.CreatedAt)
                        .Select(sdi => sdi.Disposal.Reason)
                        .FirstOrDefault()
                    : null,
            })
            .ToListAsync(ct);
        var unitByCode = units.ToDictionary(u => u.ItemCode, StringComparer.OrdinalIgnoreCase);
        string? cabinetType = null;
        if (cabinetId.HasValue)
        {
            cabinetType = await _uow.Repository<StorageCabinet>().QueryNoTracking()
                .Where(c => c.CabinetId == cabinetId.Value)
                .Select(c => c.TrackingType)
                .FirstOrDefaultAsync(ct);
        }
        var componentIds = units.Select(u => u.ComponentId)
            .Concat(extras.Where(e => e.ComponentId.HasValue).Select(e => e.ComponentId!.Value))
            .Distinct()
            .ToList();
        var typeOf = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => componentIds.Contains(c.ComponentId))
            .ToDictionaryAsync(c => c.ComponentId, c => c.TrackingType, ct);
        bool Fits(Guid? componentId) =>
            cabinetType == null || (componentId.HasValue && typeOf.GetValueOrDefault(componentId.Value) == cabinetType);

        var result = new List<AuditExtraResponse>();
        foreach (var extra in extras)
        {
            var response = new AuditExtraResponse
            {
                ExtraId = extra.ExtraId,
                ItemCode = extra.ItemCode,
                Note = extra.Note,
                ComponentId = extra.ComponentId,
                ComponentName = extra.ComponentName,
                ReceiptId = extra.ReceiptId,
                ReceiptCode = extra.ReceiptCode,
                Resolution = "NoLabel",
            };
            if (extra.ItemCode != null)
            {
                response.Resolution = "Unknown";
                if (unitByCode.TryGetValue(extra.ItemCode, out var unit))
                {
                    response.ItemId = unit.ItemId;
                    response.SerialNumber = unit.SerialNumber;
                    response.ComponentId = unit.ComponentId;
                    response.ComponentName = unit.ComponentName;
                    response.ItemCabinetId = unit.CabinetId;
                    response.ItemCabinetCode = unit.CabinetCode;
                    response.ItemRoomCode = unit.RoomCode;
                    response.SameLab = unit.RoomId == roomId;
                    response.BorrowRequestId = unit.Loan?.BorrowRequestId;
                    response.BorrowRequestCode = unit.Loan?.RequestCode;
                    response.ReturnSlipId = unit.Loan?.Slip?.ReturnSlipId;
                    response.ReturnSlipCode = unit.Loan?.Slip?.SlipCode;
                    response.Resolution = ExtraResolution(unit.Status, cabinetId.HasValue ? unit.CabinetId == cabinetId.Value : unit.RoomId == roomId);
                    response.RetiredDueToDamage = response.Resolution == "Retired" && IsDamageDisposalReason(unit.DisposalReason);
                }
            }

            response.FitsThisCabinet = Fits(response.ComponentId);

            result.Add(response);
        }

        return result;
    }

    private static bool IsDamageDisposalReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) return false;
        var lower = reason.ToLowerInvariant();
        if (lower.Contains("mất") || lower.Contains("thiếu")) return false;
        return lower.Contains("hư") || lower.Contains("hỏng") || lower.Contains("cháy");
    }

    private static bool IsExtraUnresolved(AuditExtraResponse extra) =>
        extra.Resolution switch
        {
            "NoLabel" or "Unknown" => !extra.ReceiptId.HasValue,
            "Retired" => !extra.RetiredDueToDamage && !extra.ReceiptId.HasValue,
            "Lost" or "Borrowed" => true,
            _ => false,
        };

    private async Task<Dictionary<Guid, int>> CountUnresolvedExtrasAsync(List<Guid> auditIds, CancellationToken ct)
    {
        var extras = await _uow.Repository<InventoryAuditExtra>().QueryNoTracking()
            .Where(e => auditIds.Contains(e.AuditId))
            .Select(e => new { e.AuditId, e.ItemCode, e.ReceiptId })
            .ToListAsync(ct);

        if (extras.Count == 0)
            return new Dictionary<Guid, int>();

        var codes = extras.Where(e => e.ItemCode != null).Select(e => e.ItemCode!).Distinct().ToList();
        var items = codes.Count == 0
            ? new Dictionary<string, (Guid ItemId, string Status)>(StringComparer.OrdinalIgnoreCase)
            : (await _uow.Repository<ComponentItem>().QueryNoTracking()
                    .Where(i => codes.Contains(i.ItemCode))
                    .Select(i => new { i.ItemCode, i.ItemId, i.Status })
                    .ToListAsync(ct))
                .ToDictionary(i => i.ItemCode, i => (i.ItemId, i.Status), StringComparer.OrdinalIgnoreCase);

        var retiredItemIds = items.Values
            .Where(v => v.Status == ComponentItemStatuses.Retired)
            .Select(v => v.ItemId)
            .Distinct()
            .ToList();

        var damagedRetiredIds = new HashSet<Guid>();
        if (retiredItemIds.Count > 0)
        {
            var disposalReasons = await _uow.Repository<StockDisposalItem>().QueryNoTracking()
                .Where(di => di.ItemId != null && retiredItemIds.Contains(di.ItemId.Value) && di.Disposal.Status == StockDisposalStatuses.Completed)
                .OrderByDescending(di => di.Disposal.CreatedAt)
                .Select(di => new { ItemId = di.ItemId!.Value, di.Disposal.Reason })
                .ToListAsync(ct);

            var latestReasonByItem = new Dictionary<Guid, string?>();
            foreach (var dr in disposalReasons)
                latestReasonByItem.TryAdd(dr.ItemId, dr.Reason);

            foreach (var (itemId, reason) in latestReasonByItem)
            {
                if (IsDamageDisposalReason(reason))
                    damagedRetiredIds.Add(itemId);
            }
        }

        var counts = new Dictionary<Guid, int>();
        foreach (var extra in extras)
        {
            bool unresolved;
            if (extra.ItemCode == null || !items.TryGetValue(extra.ItemCode, out var info))
            {
                unresolved = !extra.ReceiptId.HasValue;
            }
            else if (info.Status == ComponentItemStatuses.Retired)
            {
                unresolved = !damagedRetiredIds.Contains(info.ItemId) && !extra.ReceiptId.HasValue;
            }
            else
            {
                unresolved = info.Status == ComponentItemStatuses.Lost || info.Status == ComponentItemStatuses.Borrowed;
            }

            if (unresolved)
                counts[extra.AuditId] = counts.GetValueOrDefault(extra.AuditId) + 1;
        }

        return counts;
    }

    private static string ExtraResolution(string status, bool inThisCabinet)
    {
        if (status == ComponentItemStatuses.Lost)
            return "Lost";
        if (status == ComponentItemStatuses.Borrowed)
            return "Borrowed";
        if (status == ComponentItemStatuses.Retired)
            return "Retired";
        if (inThisCabinet)
            return "InThisCabinet";
        return "OtherCabinet";
    }

    private async Task NotifyManagersSubmittedAsync(Guid auditId, Guid roomId, Guid? cabinetId, string? trackingType, CancellationToken ct)
    {
        var scopeName = await ScopeNameAsync(roomId, cabinetId, trackingType, ct);
        var managerIds = await _uow.Repository<User>().QueryNoTracking()
            .Where(u => u.IsActive && u.UserRoles.Any(r => r.Role.RoleName == RoleNames.InventoryManager))
            .Select(u => u.UserId)
            .ToListAsync(ct);

        foreach (var managerId in managerIds)
            await _notifications.SendAsync(managerId, $"Kiểm kê {scopeName} đang chờ duyệt",
                NotificationRefTypes.InventoryAudit, auditId);
    }

    private async Task NotifyAuditorAsync(Guid auditId, Guid auditorId, Guid roomId, Guid? cabinetId, string? trackingType, string outcome, CancellationToken ct)
    {
        var scopeName = await ScopeNameAsync(roomId, cabinetId, trackingType, ct);
        await _notifications.SendAsync(auditorId, $"Kiểm kê {scopeName} {outcome}",
            NotificationRefTypes.InventoryAudit, auditId);
    }

    private async Task<string> ScopeNameAsync(Guid roomId, Guid? cabinetId, string? trackingType, CancellationToken ct)
    {
        if (cabinetId.HasValue)
        {
            return await _uow.Repository<StorageCabinet>().QueryNoTracking()
                .Where(c => c.CabinetId == cabinetId.Value)
                .Select(c => c.CabinetName + " (" + c.Room.RoomCode + ")")
                .FirstAsync(ct);
        }

        var roomCode = await _uow.Repository<LabRoom>().QueryNoTracking()
            .Where(r => r.RoomId == roomId)
            .Select(r => r.RoomCode)
            .FirstAsync(ct);
        if (!string.IsNullOrEmpty(trackingType))
            return $"phòng {roomCode} ({trackingType})";
        return $"phòng {roomCode}";
    }

    private async Task EnsureLabStaffOfRoomAsync(Guid roomId, CancellationToken ct)
    {
        if (IsApprover)
            return;

        await EnsureCountedByLabStaffOfRoomAsync(roomId, ct);
    }

    private async Task EnsureCountedByLabStaffOfRoomAsync(Guid roomId, CancellationToken ct)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var assigned = await _uow.Repository<LabRoomStaff>().QueryNoTracking()
            .AnyAsync(s => s.RoomId == roomId && s.UserId == userId, ct);
        if (!assigned)
            throw new ForbiddenException("Chỉ nhân viên phụ trách phòng lab này được kiểm kê");
    }

    private async Task ApplyConsumableCountsAsync(Guid auditId, Guid roomId, Guid? cabinetId, Guid userId, DateTime now, CancellationToken ct)
    {
        var counts = await _uow.Repository<InventoryAuditCount>().QueryNoTracking()
            .Where(c => c.AuditId == auditId
                        && c.CountedQuantity != c.SystemQuantity
                        && c.Component.TrackingType == ComponentTrackingTypes.Consumable)
            .ToListAsync(ct);

        var stocks = _uow.Repository<ConsumableStock>();
        var transactions = _uow.Repository<InventoryTransaction>();
        foreach (var count in counts)
        {
            var change = count.CountedQuantity - count.SystemQuantity;
            var targetCabinetId = cabinetId;
            if (!targetCabinetId.HasValue)
            {
                targetCabinetId = await stocks.QueryNoTracking()
                    .Where(st => st.ComponentId == count.ComponentId && st.Cabinet.RoomId == roomId)
                    .OrderByDescending(st => st.Quantity)
                    .Select(st => (Guid?)st.CabinetId)
                    .FirstOrDefaultAsync(ct);
            }

            if (!targetCabinetId.HasValue)
                throw new ConflictException($"Không tìm thấy tủ chứa vật tư trong phòng để điều chỉnh kiểm kê. {RecountHint}");

            var updated = await stocks.Query()
                .Where(st => st.ComponentId == count.ComponentId
                             && st.CabinetId == targetCabinetId.Value
                             && st.Quantity + change >= 0)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(st => st.Quantity, st => st.Quantity + change)
                    .SetProperty(st => st.UpdatedAt, now), ct);

            if (updated == 0)
            {
                var hasRow = await stocks.QueryNoTracking()
                    .AnyAsync(st => st.ComponentId == count.ComponentId && st.CabinetId == targetCabinetId.Value, ct);
                if (hasRow || change < 0)
                    throw new ConflictException(
                        $"Tồn hiện tại không đủ để trừ phần thiếu của kiểm kê (đã có xuất kho sau khi đếm). {RecountHint}");

                await stocks.AddAsync(new ConsumableStock
                {
                    ComponentId = count.ComponentId,
                    CabinetId = targetCabinetId.Value,
                    Quantity = change,
                    UpdatedAt = now,
                }, ct);
            }

            await transactions.AddAsync(new InventoryTransaction
            {
                Type = InventoryTransactionTypes.Adjust,
                ComponentId = count.ComponentId,
                CabinetId = targetCabinetId.Value,
                QuantityChange = change,
                Reason = $"Kiểm kê: hệ thống {count.SystemQuantity}, đếm được {count.CountedQuantity}",
                AuditId = auditId,
                CreatedBy = userId,
                CreatedAt = now,
            }, ct);
        }
    }

    private async Task MarkMissingItemsLostAsync(Guid auditId, Guid roomId, Guid? cabinetId, Guid userId, DateTime now, CancellationToken ct)
    {
        var missing = await _uow.Repository<InventoryAudit>().QueryNoTracking()
            .Where(a => a.AuditId == auditId)
            .SelectMany(a => a.Items)
            .Select(i => new { i.ItemId, i.ComponentId, i.CabinetId })
            .ToListAsync(ct);
        if (missing.Count == 0)
            return;

        var missingIds = missing.Select(m => m.ItemId).ToList();
        var lost = await _uow.Repository<ComponentItem>().Query()
            .Where(i => missingIds.Contains(i.ItemId)
                        && i.Cabinet.RoomId == roomId
                        && (!cabinetId.HasValue || i.CabinetId == cabinetId.Value)
                        && i.Status == ComponentItemStatuses.Available)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Status, ComponentItemStatuses.Lost)
                .SetProperty(i => i.UpdatedAt, now), ct);
        if (lost != missingIds.Count)
            throw new ConflictException(
                $"Có con báo thiếu đã được giao, chuyển tủ hoặc đổi trạng thái sau khi đếm. {RecountHint}");

        var transactions = _uow.Repository<InventoryTransaction>();
        foreach (var item in missing)
        {
            await transactions.AddAsync(new InventoryTransaction
            {
                Type = InventoryTransactionTypes.Retire,
                ComponentId = item.ComponentId,
                CabinetId = item.CabinetId,
                ItemId = item.ItemId,
                QuantityChange = -1,
                Reason = "Thất lạc: kiểm kê không tìm thấy",
                AuditId = auditId,
                CreatedBy = userId,
                CreatedAt = now,
            }, ct);
        }
    }

    public async Task<ExportFileResponse> ExportAuditAsync(Guid auditId, CancellationToken ct = default)
    {
        var audit = await GetAuditByIdAsync(auditId, ct);
        return SmartLab.BLL.Services.Reports.ExcelExport.BuildInventoryAudit(audit);
    }

    public async Task<AuditExtraResponse> LookupExtraAsync(Guid auditId, string itemCode, CancellationToken ct = default)
    {
        var audit = await _uow.Repository<InventoryAudit>().QueryNoTracking()
                        .Where(a => a.AuditId == auditId)
                        .Select(a => new { a.CabinetId, RoomId = a.RoomId ?? a.Cabinet!.RoomId })
                        .FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Không tìm thấy phiên kiểm kê");

        var normalized = itemCode.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(normalized))
            return new AuditExtraResponse { Resolution = "NoLabel" };

        var unit = await _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => i.ItemCode == normalized)
            .Select(i => new
            {
                i.ItemId,
                i.ItemCode,
                i.SerialNumber,
                i.Status,
                i.ComponentId,
                i.Component.ComponentName,
                i.CabinetId,
                i.Cabinet.CabinetCode,
                i.Cabinet.RoomId,
                RoomCode = i.Cabinet.Room.RoomCode,
                Loan = i.BorrowItems
                    .Where(b => b.Status == BorrowItemStatuses.Issued)
                    .Select(b => new
                    {
                        b.BorrowRequestId,
                        b.BorrowRequest.RequestCode,
                        Slip = b.BorrowReturnSlipItems
                            .Where(s => s.ReturnSlip.Status == "Pending" || s.ReturnSlip.Status == "Approved")
                            .OrderByDescending(s => s.ReturnSlip.CreatedAt)
                            .Select(s => new { s.ReturnSlipId, s.ReturnSlip.SlipCode })
                            .FirstOrDefault(),
                    })
                    .FirstOrDefault(),
                DisposalReason = i.Status == ComponentItemStatuses.Retired
                    ? i.StockDisposalItems
                        .Where(sdi => sdi.Disposal.Status == StockDisposalStatuses.Completed)
                        .OrderByDescending(sdi => sdi.Disposal.CreatedAt)
                        .Select(sdi => sdi.Disposal.Reason)
                        .FirstOrDefault()
                    : null,
            })
            .FirstOrDefaultAsync(ct);

        if (unit == null)
            return new AuditExtraResponse { ItemCode = normalized, Resolution = "Unknown" };

        var resolution = ExtraResolution(unit.Status, audit.CabinetId.HasValue ? unit.CabinetId == audit.CabinetId.Value : unit.RoomId == audit.RoomId);
        return new AuditExtraResponse
        {
            ItemCode = unit.ItemCode,
            ItemId = unit.ItemId,
            SerialNumber = unit.SerialNumber,
            ComponentId = unit.ComponentId,
            ComponentName = unit.ComponentName,
            ItemCabinetId = unit.CabinetId,
            ItemCabinetCode = unit.CabinetCode,
            ItemRoomCode = unit.RoomCode,
            SameLab = unit.RoomId == audit.RoomId,
            BorrowRequestId = unit.Loan?.BorrowRequestId,
            BorrowRequestCode = unit.Loan?.RequestCode,
            ReturnSlipId = unit.Loan?.Slip?.ReturnSlipId,
            ReturnSlipCode = unit.Loan?.Slip?.SlipCode,
            Resolution = resolution,
            RetiredDueToDamage = resolution == "Retired" && IsDamageDisposalReason(unit.DisposalReason),
        };
    }
}
