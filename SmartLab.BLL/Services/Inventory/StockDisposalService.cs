using Microsoft.EntityFrameworkCore;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Common;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.Interfaces.AuditLogs;
using SmartLab.BLL.Interfaces.Inventory;
using SmartLab.BLL.Services.Reports;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Inventory;

public class StockDisposalService : IStockDisposalService
{
    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly IAuditLogger _auditLogger;

    public StockDisposalService(IUnitOfWork uow, ICurrentUserService currentUser, IAuditLogger auditLogger)
    {
        _uow = uow;
        _currentUser = currentUser;
        _auditLogger = auditLogger;
    }

    private bool IsApprover => _currentUser.HasPermission(PermissionCodes.InventoryAuditApprove);

    private bool IsAdmin => _currentUser.Roles.Contains(RoleNames.Admin);

    public async Task<PagedResult<StockDisposalResponse>> GetDisposalsAsync(
        StockDisposalQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var disposals = _uow.Repository<StockDisposal>().QueryNoTracking();

        if (!IsApprover && !IsAdmin)
        {
            var userId = _currentUser.UserId ?? throw new UnauthorizedException();
            disposals = disposals.Where(d => d.Room.LabRoomStaffs.Any(s => s.UserId == userId));
        }

        if (query.RoomId.HasValue)
            disposals = disposals.Where(d => d.RoomId == query.RoomId.Value);

        var status = StockDisposalStatuses.Normalize(query.Status);
        if (status != null)
            disposals = disposals.Where(d => d.Status == status);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            disposals = disposals.Where(d =>
                d.DisposalCode.ToLower().Contains(keyword)
                || d.Reason.ToLower().Contains(keyword));
        }

        var result = disposals
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new StockDisposalResponse
            {
                DisposalId = d.DisposalId,
                DisposalCode = d.DisposalCode,
                RoomId = d.RoomId,
                RoomCode = d.Room.RoomCode,
                RoomName = d.Room.RoomName,
                Reason = d.Reason,
                Note = d.Note,
                Status = d.Status,
                CreatedBy = d.CreatedBy,
                CreatedByName = d.CreatedByNavigation.FullName,
                CreatedAt = d.CreatedAt,
                ReviewedBy = d.ReviewedBy,
                ReviewedByName = d.ReviewedByNavigation != null ? d.ReviewedByNavigation.FullName : null,
                ReviewedAt = d.ReviewedAt,
                ReviewNote = d.ReviewNote,
                ItemCount = d.StockDisposalItems.Count,
                TotalQuantity = d.StockDisposalItems.Sum(i => (int?)i.Quantity) ?? 0,
                TotalValue = d.StockDisposalItems.Sum(i =>
                    (decimal?)i.Quantity * (i.Item != null
                        ? (i.Item.PurchasePrice ?? (i.Item.ReceiptItem != null ? (decimal?)i.Item.ReceiptItem.UnitPrice : null))
                        : null)),
                ComponentSummary = d.StockDisposalItems
                    .OrderBy(i => i.DisposalItemId)
                    .Select(i => i.Component.ComponentName)
                    .FirstOrDefault(),
            });

        return await EnrichDisposalsValueAsync(await PagedResult<StockDisposalResponse>.CreateAsync(result, paging, ct), ct);
    }

    private async Task<PagedResult<StockDisposalResponse>> EnrichDisposalsValueAsync(
        PagedResult<StockDisposalResponse> page, CancellationToken ct)
    {
        if (page.Items.Count == 0) return page;
        var ids = page.Items.Select(x => x.DisposalId).ToList();
        var itemRows = await _uow.Repository<StockDisposalItem>().QueryNoTracking()
            .Where(i => ids.Contains(i.DisposalId))
            .Select(i => new
            {
                i.DisposalId,
                i.ComponentId,
                i.Quantity,
                ExactPrice = i.Item != null
                    ? (i.Item.PurchasePrice ?? (i.Item.ReceiptItem != null ? (decimal?)i.Item.ReceiptItem.UnitPrice : null))
                    : null,
                IsUntracked = i.ItemId == null,
            })
            .ToListAsync(ct);

        var untrackedCompIds = itemRows.Where(r => r.IsUntracked && r.ExactPrice == null).Select(r => r.ComponentId).Distinct().ToList();
        var fallbackPrices = await GetLatestReceiptPricesAsync(untrackedCompIds, ct);

        var byDisposal = itemRows.GroupBy(r => r.DisposalId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var d in page.Items)
        {
            if (!byDisposal.TryGetValue(d.DisposalId, out var lines)) continue;
            decimal sum = 0;
            var hasAny = false;
            foreach (var line in lines)
            {
                var price = line.ExactPrice ?? (line.IsUntracked && fallbackPrices.TryGetValue(line.ComponentId, out var fp) ? fp : (decimal?)null);
                if (price.HasValue)
                {
                    sum += price.Value * line.Quantity;
                    hasAny = true;
                }
            }
            d.TotalValue = hasAny ? sum : null;
        }
        return page;
    }

    private async Task<Dictionary<Guid, decimal>> GetLatestReceiptPricesAsync(List<Guid> componentIds, CancellationToken ct)
    {
        if (componentIds.Count == 0) return new Dictionary<Guid, decimal>();
        var rows = await _uow.Repository<StockReceiptItem>().QueryNoTracking()
            .Where(ri => componentIds.Contains(ri.ComponentId) && ri.Receipt.Status == StockReceiptStatuses.Completed)
            .OrderByDescending(ri => ri.Receipt.ReceivedAt)
            .Select(ri => new { ri.ComponentId, ri.UnitPrice })
            .ToListAsync(ct);
        var map = new Dictionary<Guid, decimal>();
        foreach (var row in rows)
            map.TryAdd(row.ComponentId, row.UnitPrice);
        return map;
    }

    public async Task<StockDisposalDetailResponse> GetDisposalByIdAsync(Guid disposalId, CancellationToken ct = default)
    {
        var disposal = await _uow.Repository<StockDisposal>().QueryNoTracking()
                           .Where(d => d.DisposalId == disposalId)
                           .Select(d => new StockDisposalDetailResponse
                           {
                               DisposalId = d.DisposalId,
                               DisposalCode = d.DisposalCode,
                               RoomId = d.RoomId,
                               RoomCode = d.Room.RoomCode,
                               RoomName = d.Room.RoomName,
                               Reason = d.Reason,
                               Note = d.Note,
                               Status = d.Status,
                               CreatedBy = d.CreatedBy,
                               CreatedByName = d.CreatedByNavigation.FullName,
                               CreatedAt = d.CreatedAt,
                               ReviewedBy = d.ReviewedBy,
                               ReviewedByName = d.ReviewedByNavigation != null ? d.ReviewedByNavigation.FullName : null,
                               ReviewedAt = d.ReviewedAt,
                               ReviewNote = d.ReviewNote,
                               ItemCount = d.StockDisposalItems.Count,
                               Items = d.StockDisposalItems
                                   .OrderBy(i => i.Component.ComponentCode)
                                   .Select(i => new StockDisposalItemResponse
                                   {
                                       DisposalItemId = i.DisposalItemId,
                                       ComponentId = i.ComponentId,
                                       ComponentCode = i.Component.ShortCode ?? i.Component.ComponentCode,
                                       ComponentName = i.Component.ComponentName,
                                       TrackingType = i.Component.TrackingType,
                                       CabinetId = i.CabinetId,
                                       CabinetCode = i.Cabinet.CabinetCode,
                                       ItemId = i.ItemId,
                                       ItemCode = i.Item != null ? i.Item.ItemCode : null,
                                       SerialNumber = i.Item != null ? i.Item.SerialNumber : null,
                                       Quantity = i.Quantity,
                                       UnitPrice = i.Item != null
                                           ? (i.Item.PurchasePrice ?? (i.Item.ReceiptItem != null ? (decimal?)i.Item.ReceiptItem.UnitPrice : null))
                                           : null,
                                       Note = i.Note,
                                   })
                                   .ToList(),
                           })
                           .FirstOrDefaultAsync(ct)
                       ?? throw new NotFoundException("Không tìm thấy phiếu xuất hủy");

        var needFallbackIds = disposal.Items
            .Where(i => i.ItemId == null && i.UnitPrice == null)
            .Select(i => i.ComponentId)
            .Distinct()
            .ToList();
        if (needFallbackIds.Count > 0)
        {
            var fallbackPrices = await GetLatestReceiptPricesAsync(needFallbackIds, ct);
            foreach (var item in disposal.Items)
            {
                if (item.ItemId == null && item.UnitPrice == null && fallbackPrices.TryGetValue(item.ComponentId, out var fp))
                    item.UnitPrice = fp;
            }
        }

        if (!IsApprover && !IsAdmin)
        {
            var userId = _currentUser.UserId ?? throw new UnauthorizedException();
            var isStaff = await _uow.Repository<LabRoomStaff>().QueryNoTracking()
                .AnyAsync(s => s.RoomId == disposal.RoomId && s.UserId == userId, ct);
            if (!isStaff)
                throw new ForbiddenException("Bạn không phụ trách phòng lab của phiếu xuất hủy này");
        }

        var unitIds = disposal.Items
            .Where(i => i.ItemId.HasValue)
            .Select(i => i.ItemId!.Value)
            .Distinct()
            .ToList();
        if (unitIds.Count > 0)
        {
            var borrowLinks = await _uow.Repository<IssueReport>().QueryNoTracking()
                .Where(r => unitIds.Contains(r.ComponentItemId)
                            && r.BorrowItemId != null
                            && r.Status != IssueReportStatuses.Rejected)
                .OrderByDescending(r => r.CreatedAt)
                .Select(r => new
                {
                    r.ComponentItemId,
                    BorrowRequestId = r.BorrowItem!.BorrowRequestId,
                    BorrowRequestCode = r.BorrowItem.BorrowRequest.RequestCode,
                    BorrowerName = r.BorrowItem.BorrowRequest.Requester.FullName,
                    BorrowerCode = r.BorrowItem.BorrowRequest.Requester.StudentProfile != null
                        ? r.BorrowItem.BorrowRequest.Requester.StudentProfile.StudentCode
                        : null,
                })
                .ToListAsync(ct);

            var linkByItem = new Dictionary<Guid, (Guid RequestId, string RequestCode, string BorrowerName, string? BorrowerCode)>();
            foreach (var row in borrowLinks)
                linkByItem.TryAdd(row.ComponentItemId, (row.BorrowRequestId, row.BorrowRequestCode, row.BorrowerName, row.BorrowerCode));

            foreach (var item in disposal.Items)
            {
                if (item.ItemId.HasValue && linkByItem.TryGetValue(item.ItemId.Value, out var link))
                {
                    item.BorrowRequestId = link.RequestId;
                    item.BorrowRequestCode = link.RequestCode;
                    item.BorrowerName = link.BorrowerName;
                    item.BorrowerCode = link.BorrowerCode;
                }
            }
        }

        return disposal;
    }

    public async Task<int> GetLostDisposalWaitDaysAsync(CancellationToken ct = default)
    {
        var days = await SystemSettingValues.GetIntAsync(_uow, SystemSettingKeys.LostDisposalWaitDays, ct);
        return Math.Max(0, days ?? 7);
    }

    public async Task<StockDisposalDetailResponse> CreateDisposalAsync(
        CreateStockDisposalRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var roomExists = await _uow.Repository<LabRoom>().QueryNoTracking()
            .AnyAsync(r => r.RoomId == request.RoomId, ct);
        if (!roomExists)
            throw new NotFoundException("Không tìm thấy phòng lab");

        if (!IsApprover && !IsAdmin)
        {
            var isStaff = await _uow.Repository<LabRoomStaff>().QueryNoTracking()
                .AnyAsync(s => s.RoomId == request.RoomId && s.UserId == userId, ct);
            if (!isStaff)
                throw new ForbiddenException("Bạn không phụ trách phòng lab này");
        }

        var cabinetIds = request.Items.Select(i => i.CabinetId).Distinct().ToList();
        var cabinets = await _uow.Repository<StorageCabinet>().QueryNoTracking()
            .Where(c => cabinetIds.Contains(c.CabinetId))
            .ToDictionaryAsync(c => c.CabinetId, ct);

        var componentIds = request.Items.Select(i => i.ComponentId).Distinct().ToList();
        var components = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => componentIds.Contains(c.ComponentId))
            .ToDictionaryAsync(c => c.ComponentId, ct);

        var itemIds = request.Items.Where(i => i.ItemId.HasValue).Select(i => i.ItemId!.Value).Distinct().ToList();
        var trackedItems = itemIds.Count > 0
            ? await _uow.Repository<ComponentItem>().QueryNoTracking()
                .Where(i => itemIds.Contains(i.ItemId))
                .ToDictionaryAsync(i => i.ItemId, ct)
            : new Dictionary<Guid, ComponentItem>();

        if (itemIds.Count != request.Items.Count(i => i.ItemId.HasValue))
            throw new BadRequestException("Có thiết bị bị trùng lặp trong cùng một phiếu xuất hủy");

        var now = DateTime.UtcNow;
        var disposal = new StockDisposal
        {
            DisposalId = Guid.NewGuid(),
            DisposalCode = $"XH-{now:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..4].ToUpperInvariant()}",
            RoomId = request.RoomId,
            Reason = request.Reason.Trim(),
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            Status = StockDisposalStatuses.Completed,
            CreatedBy = userId,
            CreatedAt = now,
            ReviewedBy = userId,
            ReviewedAt = now,
        };

        foreach (var line in request.Items)
        {
            if (!cabinets.TryGetValue(line.CabinetId, out var cabinet) || cabinet.RoomId != request.RoomId)
                throw new BadRequestException("Tủ lưu trữ không thuộc phòng lab đã chọn");

            if (!components.TryGetValue(line.ComponentId, out var component))
                throw new NotFoundException("Không tìm thấy linh kiện");

            if (component.TrackingType == ComponentTrackingTypes.Consumable)
            {
                if (line.ItemId.HasValue)
                    throw new BadRequestException($"Vật tư tiêu hao {component.ComponentName} không có mã con");
            }
            else
            {
                if (!line.ItemId.HasValue)
                    throw new BadRequestException($"Thiết bị {component.ComponentName} phải chọn mã con cụ thể");
                if (line.Quantity != 1)
                    throw new BadRequestException("Mỗi dòng thiết bị theo mã con chỉ có số lượng 1");

                if (!trackedItems.TryGetValue(line.ItemId.Value, out var item))
                    throw new NotFoundException("Không tìm thấy mã thiết bị");
                if (item.ComponentId != line.ComponentId || item.CabinetId != line.CabinetId)
                    throw new BadRequestException("Mã thiết bị không khớp linh kiện hoặc tủ lưu trữ");
                if (item.Status == ComponentItemStatuses.Borrowed)
                    throw new ConflictException($"Thiết bị {item.ItemCode} đang được mượn");
                if (item.Status == ComponentItemStatuses.Lost || item.Status == ComponentItemStatuses.Retired)
                {
                    var alreadyDisposed = await _uow.Repository<StockDisposalItem>().QueryNoTracking()
                        .AnyAsync(sdi => sdi.ItemId == item.ItemId && sdi.Disposal.Status != StockDisposalStatuses.Cancelled, ct);
                    if (alreadyDisposed)
                        throw new ConflictException($"Thiết bị {item.ItemCode} đã được lập phiếu xuất hủy / xuất giảm kho");

                    if (item.Status == ComponentItemStatuses.Lost)
                    {
                        var waitDays = await GetLostDisposalWaitDaysAsync(ct);
                        if (waitDays > 0)
                        {
                            var lostAuditAt = await _uow.Repository<InventoryTransaction>().QueryNoTracking()
                                .Where(t => t.ItemId == item.ItemId && t.Type == InventoryTransactionTypes.Retire && t.AuditId != null)
                                .OrderByDescending(t => t.CreatedAt)
                                .Select(t => (DateTime?)t.CreatedAt)
                                .FirstOrDefaultAsync(ct);
                            var lostIssueAt = await _uow.Repository<IssueReport>().QueryNoTracking()
                                .Where(r => r.ComponentItemId == item.ItemId && r.IssueType == IssueTypes.Lost && r.Status != IssueReportStatuses.Rejected)
                                .OrderByDescending(r => r.CreatedAt)
                                .Select(r => (DateTime?)r.CreatedAt)
                                .FirstOrDefaultAsync(ct);
                            var lostAt = lostAuditAt ?? lostIssueAt ?? item.UpdatedAt;
                            var eligibleAt = lostAt.AddDays(waitDays);
                            if (now < eligibleAt)
                            {
                                var eligibleVn = eligibleAt.AddHours(7);
                                throw new ConflictException(
                                    $"Thiết bị {item.ItemCode} đang trong thời gian chờ tìm kiếm ({waitDays} ngày từ khi báo thất lạc). Có thể lập phiếu xuất hủy sau {eligibleVn:dd/MM/yyyy HH:mm}");
                            }
                        }
                    }
                }
            }

            disposal.StockDisposalItems.Add(new StockDisposalItem
            {
                DisposalItemId = Guid.NewGuid(),
                DisposalId = disposal.DisposalId,
                ComponentId = line.ComponentId,
                CabinetId = line.CabinetId,
                ItemId = line.ItemId,
                Quantity = line.Quantity,
                Note = string.IsNullOrWhiteSpace(line.Note) ? null : line.Note.Trim(),
            });
        }

        await using var tx = await _uow.BeginTransactionAsync(ct);

        await _uow.Repository<StockDisposal>().AddAsync(disposal, ct);
        await ApplyDisposalStockChangesAsync(disposal, components, userId, now, ct);
        await _auditLogger.AddAsync(AuditActions.CreateStockDisposal, nameof(StockDisposal), disposal.DisposalId.ToString(),
            newValue: new { disposal.DisposalCode, disposal.RoomId, disposal.Reason, disposal.Status, ItemCount = disposal.StockDisposalItems.Count }, ct: ct);

        await _uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await GetDisposalByIdAsync(disposal.DisposalId, ct);
    }

    public async Task<StockDisposalDetailResponse> ApproveDisposalAsync(
        Guid disposalId, ReviewStockDisposalRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var now = DateTime.UtcNow;

        await using var tx = await _uow.BeginTransactionAsync(ct);

        var disposal = await _uow.Repository<StockDisposal>().Query()
                           .Include(d => d.StockDisposalItems)
                           .ThenInclude(i => i.Component)
                           .FirstOrDefaultAsync(d => d.DisposalId == disposalId, ct)
                       ?? throw new NotFoundException("Không tìm thấy phiếu xuất hủy");

        if (disposal.Status != StockDisposalStatuses.Pending)
            throw new ConflictException($"Phiếu xuất hủy đang ở trạng thái {disposal.Status}");

        if (disposal.CreatedBy == userId && !IsAdmin)
            throw new ForbiddenException("Người duyệt phiếu xuất hủy phải khác người tạo");

        var removals = new List<StockRemoval>();

        foreach (var line in disposal.StockDisposalItems)
        {
            if (line.Component.TrackingType == ComponentTrackingTypes.Consumable)
            {
                removals.Add(new StockRemoval(line.ComponentId, line.CabinetId, line.Quantity));
            }
            else if (line.ItemId.HasValue)
            {
                var unit = await _uow.Repository<ComponentItem>().QueryNoTracking()
                    .Where(i => i.ItemId == line.ItemId.Value)
                    .Select(i => new { i.Status })
                    .FirstOrDefaultAsync(ct);

                if (unit == null)
                    throw new NotFoundException("Không tìm thấy mã thiết bị trong phiếu");
                if (unit.Status == ComponentItemStatuses.Borrowed || unit.Status == ComponentItemStatuses.Retired)
                    throw new ConflictException($"Thiết bị đang ở trạng thái {unit.Status}, không thể xuất hủy");
                if (unit.Status == ComponentItemStatuses.Available)
                    removals.Add(new StockRemoval(line.ComponentId, line.CabinetId, 1));
            }
        }

        if (removals.Count > 0)
            await RoomStock.EnsureNotReservedAsync(_uow, removals, ct);

        var componentMap = disposal.StockDisposalItems
            .GroupBy(i => i.ComponentId)
            .ToDictionary(g => g.Key, g => g.First().Component);
        await ApplyDisposalStockChangesAsync(disposal, componentMap, userId, now, ct);

        disposal.Status = StockDisposalStatuses.Completed;
        disposal.ReviewedBy = userId;
        disposal.ReviewedAt = now;
        disposal.ReviewNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        disposal.UpdatedAt = now;

        await _auditLogger.AddAsync(AuditActions.ApproveStockDisposal, nameof(StockDisposal), disposal.DisposalId.ToString(),
            newValue: new { disposal.DisposalCode, disposal.Status, disposal.ReviewNote }, ct: ct);

        await _uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await GetDisposalByIdAsync(disposal.DisposalId, ct);
    }

    private async Task ApplyDisposalStockChangesAsync(
        StockDisposal disposal,
        IReadOnlyDictionary<Guid, Component> components,
        Guid userId,
        DateTime now,
        CancellationToken ct)
    {
        var transactions = _uow.Repository<InventoryTransaction>();
        var reasonText = $"Xuất hủy ({disposal.DisposalCode}): {disposal.Reason}";

        foreach (var line in disposal.StockDisposalItems)
        {
            var component = components[line.ComponentId];
            if (component.TrackingType == ComponentTrackingTypes.Consumable)
            {
                var updated = await _uow.Repository<ConsumableStock>().Query()
                    .Where(s => s.ComponentId == line.ComponentId
                                && s.CabinetId == line.CabinetId
                                && s.Quantity >= line.Quantity)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.Quantity, x => x.Quantity - line.Quantity)
                        .SetProperty(x => x.UpdatedAt, now), ct);
                if (updated == 0)
                    throw new ConflictException($"Tồn kho vật tư {component.ComponentName} không đủ để xuất hủy");

                await transactions.AddAsync(new InventoryTransaction
                {
                    Type = InventoryTransactionTypes.Retire,
                    ComponentId = line.ComponentId,
                    CabinetId = line.CabinetId,
                    QuantityChange = -line.Quantity,
                    Reason = reasonText,
                    CreatedBy = userId,
                    CreatedAt = now,
                }, ct);
            }
            else if (line.ItemId.HasValue)
            {
                var updated = await _uow.Repository<ComponentItem>().Query()
                    .Where(i => i.ItemId == line.ItemId.Value
                                && i.CabinetId == line.CabinetId
                                && i.Status != ComponentItemStatuses.Borrowed
                                && i.Status != ComponentItemStatuses.Retired)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.Status, ComponentItemStatuses.Retired)
                        .SetProperty(x => x.UpdatedAt, now), ct);
                if (updated > 0)
                {
                    // Tính số dư sổ kho hiện tại của đúng mã thiết bị này:
                    // - Nếu đã bị trừ trước đó (mượn chưa trả / chốt mất khi đang mượn / mất qua kiểm kê) thì số dư = 0 -> xuất hủy ghi 0 (tránh trừ 2 lần).
                    // - Nếu đang còn trong sổ (sẵn sàng / hỏng / báo mất qua sự cố / mất kiểm kê nhưng đã tìm thấy đưa về kho) thì số dư = 1 -> xuất hủy ghi -1.
                    var currentBalance = await transactions.QueryNoTracking()
                        .Where(t => t.ItemId == line.ItemId.Value)
                        .SumAsync(t => (int?)t.QuantityChange, ct) ?? 0;
                    var quantityChange = currentBalance > 0 ? -currentBalance : 0;

                    await transactions.AddAsync(new InventoryTransaction
                    {
                        Type = InventoryTransactionTypes.Retire,
                        ComponentId = line.ComponentId,
                        CabinetId = line.CabinetId,
                        ItemId = line.ItemId.Value,
                        QuantityChange = quantityChange,
                        Reason = reasonText,
                        CreatedBy = userId,
                        CreatedAt = now,
                    }, ct);
                }
                else
                {
                    var currentStatus = await _uow.Repository<ComponentItem>().QueryNoTracking()
                        .Where(i => i.ItemId == line.ItemId.Value)
                        .Select(i => i.Status)
                        .FirstOrDefaultAsync(ct);
                    if (currentStatus != ComponentItemStatuses.Retired)
                        throw new ConflictException("Có thiết bị vừa bị thay đổi trạng thái, không thể xuất hủy");
                }
            }
        }
    }

    public async Task<StockDisposalDetailResponse> RejectDisposalAsync(
        Guid disposalId, ReviewStockDisposalRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        if (string.IsNullOrWhiteSpace(request.Note))
            throw new BadRequestException("Vui lòng nhập lý do từ chối phiếu xuất hủy");

        var disposal = await _uow.Repository<StockDisposal>().Query()
                           .FirstOrDefaultAsync(d => d.DisposalId == disposalId, ct)
                       ?? throw new NotFoundException("Không tìm thấy phiếu xuất hủy");

        if (disposal.Status != StockDisposalStatuses.Pending)
            throw new ConflictException($"Phiếu xuất hủy đang ở trạng thái {disposal.Status}");

        var now = DateTime.UtcNow;
        disposal.Status = StockDisposalStatuses.Rejected;
        disposal.ReviewedBy = userId;
        disposal.ReviewedAt = now;
        disposal.ReviewNote = request.Note.Trim();
        disposal.UpdatedAt = now;

        await _auditLogger.AddAsync(AuditActions.RejectStockDisposal, nameof(StockDisposal), disposal.DisposalId.ToString(),
            newValue: new { disposal.DisposalCode, disposal.Status, disposal.ReviewNote }, ct: ct);
        await _uow.SaveChangesAsync(ct);

        return await GetDisposalByIdAsync(disposal.DisposalId, ct);
    }

    public async Task<StockDisposalDetailResponse> CancelDisposalAsync(
        Guid disposalId, ReviewStockDisposalRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        if (!IsApprover && !IsAdmin)
            throw new ForbiddenException("Chỉ quản lý kho hoặc Admin mới có quyền hủy phiếu xuất hủy");

        if (string.IsNullOrWhiteSpace(request.Note))
            throw new BadRequestException("Vui lòng nhập lý do hủy phiếu xuất hủy");

        var now = DateTime.UtcNow;
        var reason = request.Note.Trim();

        await using var tx = await _uow.BeginTransactionAsync(ct);

        var disposal = await _uow.Repository<StockDisposal>().Query()
                           .Include(d => d.StockDisposalItems)
                           .ThenInclude(i => i.Component)
                           .FirstOrDefaultAsync(d => d.DisposalId == disposalId, ct)
                       ?? throw new NotFoundException("Không tìm thấy phiếu xuất hủy");

        if (disposal.Status != StockDisposalStatuses.Completed && disposal.Status != StockDisposalStatuses.Pending)
            throw new ConflictException($"Phiếu xuất hủy đang ở trạng thái {disposal.Status}, không thể hủy");

        if (disposal.Status == StockDisposalStatuses.Completed)
        {
            var transactions = _uow.Repository<InventoryTransaction>();
            var reasonText = $"Hủy phiếu xuất hủy ({disposal.DisposalCode}): {reason}";

            foreach (var line in disposal.StockDisposalItems)
            {
                if (line.Component.TrackingType == ComponentTrackingTypes.Consumable)
                {
                    var updated = await _uow.Repository<ConsumableStock>().Query()
                        .Where(s => s.ComponentId == line.ComponentId && s.CabinetId == line.CabinetId)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(x => x.Quantity, x => x.Quantity + line.Quantity)
                            .SetProperty(x => x.UpdatedAt, now), ct);
                    if (updated == 0)
                    {
                        await _uow.Repository<ConsumableStock>().AddAsync(new ConsumableStock
                        {
                            ComponentId = line.ComponentId,
                            CabinetId = line.CabinetId,
                            Quantity = line.Quantity,
                            UpdatedAt = now,
                        }, ct);
                    }

                    await transactions.AddAsync(new InventoryTransaction
                    {
                        Type = InventoryTransactionTypes.Adjust,
                        ComponentId = line.ComponentId,
                        CabinetId = line.CabinetId,
                        QuantityChange = line.Quantity,
                        Reason = reasonText,
                        CreatedBy = userId,
                        CreatedAt = now,
                    }, ct);
                }
                else if (line.ItemId.HasValue)
                {
                    var hasLostIssue = await _uow.Repository<IssueReport>().QueryNoTracking()
                        .AnyAsync(r => r.ComponentItemId == line.ItemId.Value
                                       && r.Status == IssueReportStatuses.Confirmed
                                       && r.IssueType == IssueTypes.Lost, ct);
                    var hasLostAudit = await transactions.QueryNoTracking()
                        .AnyAsync(t => t.ItemId == line.ItemId.Value
                                       && t.Type == InventoryTransactionTypes.Retire
                                       && t.AuditId != null, ct);
                    var hasDamageIssue = await _uow.Repository<IssueReport>().QueryNoTracking()
                        .AnyAsync(r => r.ComponentItemId == line.ItemId.Value
                                       && r.Status == IssueReportStatuses.Confirmed
                                       && (r.IssueType == IssueTypes.Damaged || r.IssueType == IssueTypes.Burnt), ct);
                    var restoredStatus = (hasLostIssue || hasLostAudit)
                        ? ComponentItemStatuses.Lost
                        : hasDamageIssue
                            ? ComponentItemStatuses.Damaged
                            : ComponentItemStatuses.Available;

                    var updated = await _uow.Repository<ComponentItem>().Query()
                        .Where(i => i.ItemId == line.ItemId.Value
                                    && i.CabinetId == line.CabinetId
                                    && i.Status == ComponentItemStatuses.Retired)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(x => x.Status, restoredStatus)
                            .SetProperty(x => x.UpdatedAt, now), ct);
                    if (updated == 0)
                        throw new ConflictException("Có thiết bị đã thay đổi trạng thái sau khi xuất hủy, không thể hủy phiếu");

                    var disposalReasonPrefix = $"Xuất hủy ({disposal.DisposalCode}):";
                    var originalChange = await transactions.QueryNoTracking()
                        .Where(t => t.ItemId == line.ItemId.Value
                                    && t.Type == InventoryTransactionTypes.Retire
                                    && t.Reason != null
                                    && t.Reason.StartsWith(disposalReasonPrefix))
                        .OrderByDescending(t => t.CreatedAt)
                        .Select(t => (int?)t.QuantityChange)
                        .FirstOrDefaultAsync(ct) ?? (hasLostAudit ? 0 : -1);

                    await transactions.AddAsync(new InventoryTransaction
                    {
                        Type = InventoryTransactionTypes.Adjust,
                        ComponentId = line.ComponentId,
                        CabinetId = line.CabinetId,
                        ItemId = line.ItemId.Value,
                        QuantityChange = -originalChange,
                        Reason = reasonText,
                        CreatedBy = userId,
                        CreatedAt = now,
                    }, ct);
                }
            }
        }

        disposal.Status = StockDisposalStatuses.Cancelled;
        disposal.ReviewedBy = userId;
        disposal.ReviewedAt = now;
        disposal.ReviewNote = reason;
        disposal.UpdatedAt = now;

        await _auditLogger.AddAsync(AuditActions.RejectStockDisposal, nameof(StockDisposal), disposal.DisposalId.ToString(),
            newValue: new { disposal.DisposalCode, disposal.Status, disposal.ReviewNote }, ct: ct);

        await _uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await GetDisposalByIdAsync(disposal.DisposalId, ct);
    }

    public async Task<ExportFileResponse> ExportDisposalAsync(Guid disposalId, CancellationToken ct = default)
    {
        var disposal = await GetDisposalByIdAsync(disposalId, ct);
        return ExcelExport.BuildStockDisposal(disposal);
    }
}
