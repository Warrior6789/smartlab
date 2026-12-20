using Microsoft.EntityFrameworkCore;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Common;
using SmartLab.BLL.DTOs.Reports;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.Interfaces.Reports;
using SmartLab.BLL.Services.Settings;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Reports;

public class ReportService : IReportService
{
    private static readonly string[] BorrowedStatuses = { BorrowRequestStatuses.Borrowing, BorrowRequestStatuses.Overdue };

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;

    public ReportService(IUnitOfWork uow, ICurrentUserService currentUser)
    {
        _uow = uow;
        _currentUser = currentUser;
    }

    public async Task<PagedResult<StockSummaryResponse>> GetStockSummaryAsync(
        StockSummaryQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesStock(scope);
        var rooms = InventoryRooms(scope, query.RoomId);

        var summary = StockSummary(query, rooms);
        var status = StockStatusFilters.Normalize(query.Status);
        if (status == StockStatusFilters.Stocked)
            summary = summary.Where(s => s.IsStocked);
        else if (status == StockStatusFilters.OutOfStock)
            summary = summary.Where(s => s.Available == 0);
        else if (status == StockStatusFilters.LowStock)
            summary = summary.Where(s => s.IsLowStock);

        var result = summary.OrderBy(s => s.ComponentCode);
        return await PagedResult<StockSummaryResponse>.CreateAsync(result, paging, ct);
    }

    public async Task<PagedResult<LowStockResponse>> GetLowStockAsync(
        StockSummaryQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesStock(scope);
        var rooms = InventoryRooms(scope, query.RoomId);
        var receiptItems = CompletedReceiptItems();

        var result = StockSummary(query, rooms)
            .Where(s => s.IsLowStock)
            .Select(s => new LowStockResponse
            {
                ComponentId = s.ComponentId,
                ComponentCode = s.ComponentCode,
                ComponentName = s.ComponentName,
                CategoryName = s.CategoryName,
                TrackingType = s.TrackingType,
                Unit = s.Unit,
                Available = s.Available,
                SystemQuantity = s.SystemQuantity,
                MinStock = s.MinStock!.Value,
                Shortage = s.MinStock!.Value - s.SystemQuantity,
                LastUnitPrice = receiptItems
                    .Where(ri => ri.ComponentId == s.ComponentId)
                    .OrderByDescending(ri => ri.Receipt.ReceivedAt)
                    .Select(ri => (decimal?)ri.UnitPrice)
                    .FirstOrDefault(),
            })
            .OrderByDescending(s => s.Shortage).ThenBy(s => s.ComponentCode);

        var page = await PagedResult<LowStockResponse>.CreateAsync(result, paging, ct);
        if (!scope.SeesAll)
        {
            foreach (var item in page.Items)
                item.LastUnitPrice = null;
        }

        return page;
    }

    public async Task<StockMovementResponse> GetStockMovementsAsync(StockMovementQueryParams query, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesStock(scope);
        var rooms = InventoryRooms(scope, query.RoomId);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);
        var componentId = query.ComponentId!.Value;

        var component = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => c.ComponentId == componentId)
            .Select(c => new { c.ComponentCode, c.ShortCode, c.ComponentName, c.Unit })
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Không tìm thấy linh kiện");

        var transactions = _uow.Repository<InventoryTransaction>().QueryNoTracking()
            .Where(t => t.ComponentId == componentId);
        if (rooms != null)
            transactions = transactions.Where(t => t.CabinetId != null && rooms.Contains(t.Cabinet!.RoomId));

        var opening = await transactions
            .Where(t => t.CreatedAt < period.FromUtc)
            .SumAsync(t => t.QuantityChange, ct);

        var lines = await transactions
            .Where(t => t.CreatedAt >= period.FromUtc && t.CreatedAt < period.ToExclusiveUtc)
            .OrderBy(t => t.CreatedAt)
            .Select(t => new MovementLine
            {
                TransactionId = t.TransactionId,
                Type = t.Type,
                QuantityChange = t.QuantityChange,
                ItemId = t.ItemId,
                ReceiptId = t.ReceiptId,
                CreatedAt = t.CreatedAt,
                Reason = t.Reason,
                CabinetCode = t.Cabinet != null ? t.Cabinet.CabinetCode : null,
                RoomName = t.Cabinet != null ? t.Cabinet.Room.RoomName : null,
                PerformedByName = t.CreatedByNavigation != null ? t.CreatedByNavigation.FullName : null,
                ReceiptCode = t.Receipt != null ? t.Receipt.ReceiptCode : null,
                ItemCode = t.Item != null ? t.Item.ItemCode : null,
            })
            .ToListAsync(ct);

        var netLines = NetMovements(lines, rooms != null)
            .OrderBy(m => m.CreatedAt)
            .ThenBy(m => m.TransactionId)
            .ToList();

        var running = opening;
        var entries = new List<StockMovementEntryResponse>(netLines.Count);
        foreach (var m in netLines)
        {
            running += m.QuantityChange;
            entries.Add(new StockMovementEntryResponse
            {
                TransactionId = m.TransactionId,
                CreatedAt = m.CreatedAt,
                Type = m.Type,
                QuantityChange = m.QuantityChange,
                BalanceAfter = running,
                CabinetCode = m.CabinetCode,
                RoomName = m.RoomName,
                ReceiptId = m.ReceiptId,
                ReceiptCode = m.ReceiptCode,
                ItemCode = m.ItemCode,
                PerformedByName = m.PerformedByName,
                Reason = m.Reason,
            });
        }
        entries.Reverse();

        var types = netLines
            .GroupBy(m => m.Type)
            .Select(g => new StockMovementTypeResponse
            {
                Type = g.Key,
                QuantityIn = g.Where(m => m.QuantityChange > 0).Sum(m => m.QuantityChange),
                QuantityOut = -g.Where(m => m.QuantityChange < 0).Sum(m => m.QuantityChange),
            })
            .OrderBy(t => t.Type)
            .ToList();

        var totalIn = types.Sum(t => t.QuantityIn);
        var totalOut = types.Sum(t => t.QuantityOut);

        return new StockMovementResponse
        {
            ComponentId = componentId,
            ComponentCode = component.ShortCode ?? component.ComponentCode,
            ComponentName = component.ComponentName,
            Unit = component.Unit,
            FromDate = period.FromDate,
            ToDate = period.ToDate,
            OpeningBalance = opening,
            TotalIn = totalIn,
            TotalOut = totalOut,
            ClosingBalance = opening + totalIn - totalOut,
            Types = types,
            Entries = entries,
        };
    }

    public async Task<StockValueResponse> GetStockValueAsync(Guid? roomId, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesMoney(scope);

        return await BuildStockValueAsync(roomId, ct);
    }

    public async Task<ReceiptReportResponse> GetReceiptReportAsync(ReceiptReportQueryParams query, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesMoney(scope);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);

        var groupBy = "month";
        if (!string.IsNullOrWhiteSpace(query.GroupBy))
            groupBy = query.GroupBy.Trim().ToLower();

        var lines = CompletedReceiptItems()
            .Where(ri => ri.Receipt.ReceivedAt >= period.FromUtc && ri.Receipt.ReceivedAt < period.ToExclusiveUtc);
        if (query.RoomId.HasValue)
            lines = lines.Where(ri => ri.Cabinet.RoomId == query.RoomId.Value);

        List<ReceiptGroupResponse> groups;
        if (groupBy == "supplier")
        {
            groups = await lines
                .GroupBy(ri => ri.Receipt.SupplierName)
                .Select(g => new ReceiptGroupResponse
                {
                    Key = g.Key,
                    ReceiptCount = g.Select(ri => ri.ReceiptId).Distinct().Count(),
                    Amount = g.Sum(ri => ri.SubTotal),
                })
                .OrderByDescending(g => g.Amount)
                .ToListAsync(ct);
        }
        else if (groupBy == "category")
        {
            groups = await lines
                .GroupBy(ri => ri.Component.Category.CategoryName)
                .Select(g => new ReceiptGroupResponse
                {
                    Key = g.Key,
                    ReceiptCount = g.Select(ri => ri.ReceiptId).Distinct().Count(),
                    Amount = g.Sum(ri => ri.SubTotal),
                })
                .OrderByDescending(g => g.Amount)
                .ToListAsync(ct);
        }
        else
        {
            var rows = await lines.Select(ri => new { ri.ReceiptId, ri.Receipt.ReceivedAt, ri.SubTotal }).ToListAsync(ct);
            groups = rows
                .GroupBy(r => (r.ReceivedAt + ReportPeriod.VietnamUtcOffset).ToString("yyyy-MM"))
                .Select(g => new ReceiptGroupResponse
                {
                    Key = g.Key,
                    ReceiptCount = g.Select(r => r.ReceiptId).Distinct().Count(),
                    Amount = g.Sum(r => r.SubTotal),
                })
                .OrderBy(g => g.Key)
                .ToList();
        }

        return new ReceiptReportResponse
        {
            FromDate = period.FromDate,
            ToDate = period.ToDate,
            GroupBy = groupBy,
            ReceiptCount = await lines.Select(ri => ri.ReceiptId).Distinct().CountAsync(ct),
            TotalAmount = await lines.SumAsync(ri => ri.SubTotal, ct),
            Groups = groups,
        };
    }

    public async Task<LossReportResponse> GetLossesAsync(ReportPeriodQueryParams query, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesMoney(scope);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);

        var transactions = _uow.Repository<InventoryTransaction>().QueryNoTracking()
            .Where(t => t.CreatedAt >= period.FromUtc && t.CreatedAt < period.ToExclusiveUtc);

        if (query.RoomId.HasValue)
            transactions = transactions.Where(t => t.CabinetId != null && t.Cabinet!.RoomId == query.RoomId.Value);

        var units = await transactions
            .Where(t => t.Type == InventoryTransactionTypes.Retire
                        && t.ItemId != null
                        && (t.Item!.Status == ComponentItemStatuses.Lost || t.Item.Status == ComponentItemStatuses.Retired))
            .Select(t => new { t.ItemId, t.ComponentId, t.Item!.Status, Price = t.Item.PurchasePrice ?? 0 })
            .Distinct()
            .ToListAsync(ct);

        var adjustments = await transactions
            .Where(t => t.Type == InventoryTransactionTypes.Adjust && t.QuantityChange < 0)
            .GroupBy(t => t.ComponentId)
            .Select(g => new { ComponentId = g.Key, Quantity = -g.Sum(t => t.QuantityChange) })
            .ToListAsync(ct);

        var componentIds = units.Select(u => u.ComponentId).Concat(adjustments.Select(a => a.ComponentId)).Distinct().ToList();
        var components = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => componentIds.Contains(c.ComponentId))
            .ToDictionaryAsync(c => c.ComponentId, ct);
        var prices = await LastUnitPricesAsync(adjustments.Select(a => a.ComponentId).ToList(), ct);

        var lines = new List<LossLineResponse>();
        foreach (var componentId in componentIds)
        {
            var component = components[componentId];
            var componentUnits = units.Where(u => u.ComponentId == componentId).ToList();
            var adjustedOut = adjustments.Where(a => a.ComponentId == componentId).Sum(a => a.Quantity);

            var adjustedValue = 0m;
            if (adjustedOut > 0)
                adjustedValue = adjustedOut * prices[componentId];

            lines.Add(new LossLineResponse
            {
                ComponentId = componentId,
                ComponentCode = component.ShortCode ?? component.ComponentCode,
                ComponentName = component.ComponentName,
                TrackingType = component.TrackingType,
                LostUnits = componentUnits.Count(u => u.Status == ComponentItemStatuses.Lost),
                RetiredUnits = componentUnits.Count(u => u.Status != ComponentItemStatuses.Lost),
                AdjustedOutQuantity = adjustedOut,
                Value = componentUnits.Sum(u => u.Price) + adjustedValue,
            });
        }

        return new LossReportResponse
        {
            FromDate = period.FromDate,
            ToDate = period.ToDate,
            LostUnits = lines.Sum(l => l.LostUnits),
            RetiredUnits = lines.Sum(l => l.RetiredUnits),
            AdjustedOutQuantity = lines.Sum(l => l.AdjustedOutQuantity),
            TotalValue = lines.Sum(l => l.Value),
            Items = lines.OrderByDescending(l => l.Value).ThenBy(l => l.ComponentCode).ToList(),
        };
    }

    public async Task<PagedResult<WarrantyExpiringResponse>> GetWarrantyExpiringAsync(
        WarrantyQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesStock(scope);
        var rooms = InventoryRooms(scope, query.RoomId);

        var today = DateTime.SpecifyKind(ReportPeriod.VietnamToday(), DateTimeKind.Utc);
        var until = today.AddDays(query.Days);

        var items = _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => i.Component.TrackingType == ComponentTrackingTypes.HighValue
                        && i.WarrantyExpiresAt != null
                        && i.WarrantyExpiresAt >= today
                        && i.WarrantyExpiresAt <= until
                        && (i.Status == ComponentItemStatuses.Available || i.Status == ComponentItemStatuses.Borrowed));
        if (rooms != null)
            items = items.Where(i => rooms.Contains(i.Cabinet.RoomId));

        var result = items
            .OrderBy(i => i.WarrantyExpiresAt).ThenBy(i => i.ItemCode)
            .Select(i => new WarrantyExpiringResponse
            {
                ItemId = i.ItemId,
                ItemCode = i.ItemCode,
                SerialNumber = i.SerialNumber,
                ComponentCode = i.Component.ShortCode ?? i.Component.ComponentCode,
                ComponentName = i.Component.ComponentName,
                CabinetCode = i.Cabinet.CabinetCode,
                RoomCode = i.Cabinet.Room.RoomCode,
                Status = i.Status,
                WarrantyExpiresAt = i.WarrantyExpiresAt!.Value,
            });

        var page = await PagedResult<WarrantyExpiringResponse>.CreateAsync(result, paging, ct);
        foreach (var item in page.Items)
            item.DaysLeft = (item.WarrantyExpiresAt.Date - today).Days;

        return page;
    }

    public async Task<BorrowSummaryResponse> GetBorrowSummaryAsync(BorrowReportQueryParams query, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);

        var requests = FilterRequests(BorrowRequests(scope), query.RoomId, query.ClassId)
            .Where(r => r.RequestDate >= period.FromUtc && r.RequestDate < period.ToExclusiveUtc);

        var byStatus = await requests
            .GroupBy(r => r.Status)
            .Select(g => new CountGroupResponse { Key = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .ToListAsync(ct);

        var byRoom = await requests
            .GroupBy(r => r.Room.RoomCode)
            .Select(g => new CountGroupResponse { Key = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .ToListAsync(ct);

        var byClass = await requests
            .Where(r => r.ClassId != null)
            .GroupBy(r => r.Class!.ClassCode)
            .Select(g => new CountGroupResponse { Key = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .ToListAsync(ct);

        var approved = await requests.CountAsync(r => r.ApprovedAt != null, ct);
        var rejected = await requests.CountAsync(r => r.Status == BorrowRequestStatuses.Rejected, ct);
        double? rejectionRate = null;
        if (approved + rejected > 0)
            rejectionRate = Math.Round(100.0 * rejected / (approved + rejected), 1);

        var decisions = await requests
            .Where(r => r.ReviewedAt != null)
            .Select(r => new { CreatedAt = r.RequestDate, DecidedAt = r.ReviewedAt!.Value })
            .ToListAsync(ct);

        return new BorrowSummaryResponse
        {
            FromDate = period.FromDate,
            ToDate = period.ToDate,
            TotalRequests = byStatus.Sum(g => g.Count),
            ByStatus = byStatus,
            ByRoom = byRoom,
            ByClass = byClass,
            RejectionRate = rejectionRate,
            AverageApprovalHours = AverageHours(decisions.Select(d => d.DecidedAt - d.CreatedAt)),
        };
    }

    public async Task<IReadOnlyList<ClassUsageResponse>> GetClassUsageAsync(
        BorrowReportQueryParams query, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);

        var from = period.FromUtc;
        var to = period.ToExclusiveUtc;
        var stats = await FilterRequests(BorrowRequests(scope), query.RoomId, query.ClassId)
            .Where(r => r.ClassId != null)
            .SelectMany(r => r.BorrowItems)
            .Where(i => i.Status == BorrowItemStatuses.Issued
                        || (i.IssuedAt >= from && i.IssuedAt < to)
                        || (i.ReturnedAt >= from && i.ReturnedAt < to))
            .GroupBy(i => i.BorrowRequest.ClassId!.Value)
            .Select(g => new
            {
                ClassId = g.Key,
                RequestCount = g.Where(i => i.IssuedAt >= from && i.IssuedAt < to).Select(i => i.BorrowRequestId).Distinct().Count(),
                TeamCount = g.Where(i => i.IssuedAt >= from && i.IssuedAt < to && i.BorrowRequest.Project!.TeamId != null)
                    .Select(i => i.BorrowRequest.Project!.TeamId).Distinct().Count(),
                IssuedQuantity = g.Where(i => i.IssuedAt >= from && i.IssuedAt < to).Sum(i => i.Quantity),
                ReturnedQuantity = g.Where(i => i.Status == BorrowItemStatuses.Returned && i.ReturnedAt >= from && i.ReturnedAt < to)
                    .Sum(i => i.ReturnedQuantity ?? 0),
                HoldingQuantity = g.Where(i => i.Status == BorrowItemStatuses.Issued).Sum(i => i.Quantity),
                DamagedUnits = g.Count(i => i.ReturnCondition == ReturnConditions.Damaged && i.ReturnedAt >= from && i.ReturnedAt < to),
                LostUnits = g.Count(i => i.ReturnCondition == ReturnConditions.Lost && i.ReturnedAt >= from && i.ReturnedAt < to),
            })
            .ToListAsync(ct);

        var classIds = stats.Select(s => s.ClassId).ToList();
        var classCodes = await _uow.Repository<Class>().QueryNoTracking()
            .Where(c => classIds.Contains(c.ClassId))
            .ToDictionaryAsync(c => c.ClassId, c => c.ClassCode, ct);

        return stats
            .Select(s => new ClassUsageResponse
            {
                ClassId = s.ClassId,
                ClassCode = classCodes[s.ClassId],
                RequestCount = s.RequestCount,
                TeamCount = s.TeamCount,
                IssuedQuantity = s.IssuedQuantity,
                ReturnedQuantity = s.ReturnedQuantity,
                HoldingQuantity = s.HoldingQuantity,
                DamagedUnits = s.DamagedUnits,
                LostUnits = s.LostUnits,
            })
            .OrderByDescending(s => s.IssuedQuantity).ThenBy(s => s.ClassCode)
            .ToList();
    }

    public async Task<PagedResult<DamageResponse>> GetDamagesAsync(
        BorrowReportQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);

        var result = FilterRequests(BorrowRequests(scope), query.RoomId, query.ClassId)
            .SelectMany(r => r.BorrowItems)
            .Where(i => (i.ReturnCondition == ReturnConditions.Damaged || i.ReturnCondition == ReturnConditions.Lost)
                        && i.ReturnedAt >= period.FromUtc && i.ReturnedAt < period.ToExclusiveUtc)
            .OrderByDescending(i => i.ReturnedAt).ThenBy(i => i.BorrowItemId)
            .Select(i => new DamageResponse
            {
                BorrowRequestId = i.BorrowRequestId,
                RequestCode = i.BorrowRequest.RequestCode,
                RequesterName = i.BorrowRequest.Requester.FullName,
                RequesterUsername = i.BorrowRequest.Requester.Username,
                ClassCode = i.BorrowRequest.Class != null ? i.BorrowRequest.Class.ClassCode : null,
                ComponentCode = i.Component.ShortCode ?? i.Component.ComponentCode,
                ComponentName = i.Component.ComponentName,
                ItemCode = i.ComponentItem != null ? i.ComponentItem.ItemCode : null,
                ReturnCondition = i.ReturnCondition!,
                ReturnedAt = i.ReturnedAt!.Value,
            });

        return await PagedResult<DamageResponse>.CreateAsync(result, paging, ct);
    }

    public async Task<IssueSummaryResponse> GetIssueSummaryAsync(ReportPeriodQueryParams query, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        var rooms = InventoryRooms(scope, query.RoomId);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);

        var issues = _uow.Repository<IssueReport>().QueryNoTracking()
            .Where(r => r.CreatedAt >= period.FromUtc && r.CreatedAt < period.ToExclusiveUtc
                        && r.Status != IssueReportStatuses.Rejected && r.Status != IssueReportStatuses.Cancelled);
        if (rooms != null)
            issues = issues.Where(r => rooms.Contains(r.ComponentItem.Cabinet.RoomId));

        var byStatus = await issues
            .GroupBy(r => r.Status)
            .Select(g => new CountGroupResponse { Key = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .ToListAsync(ct);

        var byType = await issues
            .GroupBy(r => r.IssueType)
            .Select(g => new CountGroupResponse { Key = g.Key, Count = g.Count() })
            .OrderByDescending(g => g.Count)
            .ToListAsync(ct);

        var topComponents = await issues
            .GroupBy(r => new
            {
                Code = r.ComponentItem.Component.ShortCode ?? r.ComponentItem.Component.ComponentCode,
                r.ComponentItem.Component.ComponentName,
            })
            .Select(g => new CountGroupResponse { Key = g.Key.Code, Name = g.Key.ComponentName, Count = g.Count() })
            .OrderByDescending(g => g.Count).ThenBy(g => g.Key)
            .Take(10)
            .ToListAsync(ct);

        var resolved = await issues
            .Where(r => r.ResolvedAt != null)
            .Select(r => new { r.CreatedAt, ResolvedAt = r.ResolvedAt!.Value })
            .ToListAsync(ct);

        return new IssueSummaryResponse
        {
            FromDate = period.FromDate,
            ToDate = period.ToDate,
            TotalIssues = byStatus.Sum(g => g.Count),
            ByStatus = byStatus,
            ByType = byType,
            TopComponents = topComponents,
            AverageResolveHours = AverageHours(resolved.Select(r => r.ResolvedAt - r.CreatedAt)),
        };
    }

    public async Task<PagedResult<OverdueBorrowResponse>> GetOverdueBorrowsAsync(
        OverdueBorrowQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        var now = DateTime.UtcNow;
        var overdueBefore = OverdueBefore(now);

        var requests = FilterRequests(BorrowRequests(scope), query.RoomId, query.ClassId)
            .Where(r => BorrowedStatuses.Contains(r.Status) && r.DueDate < overdueBefore);

        var result = requests
            .OrderBy(r => r.DueDate).ThenBy(r => r.RequestCode)
            .Select(r => new OverdueBorrowResponse
            {
                BorrowRequestId = r.BorrowRequestId,
                RequestCode = r.RequestCode,
                RequesterName = r.Requester.FullName,
                RequesterUsername = r.Requester.Username,
                ClassCode = r.Class != null ? r.Class.ClassCode : null,
                ProjectTitle = r.Project != null ? r.Project.Title : null,
                RoomCode = r.Room.RoomCode,
                DueDate = r.DueDate,
                OutstandingItems = r.BorrowItems
                    .Where(i => i.Status == BorrowItemStatuses.Issued)
                    .OrderBy(i => i.Component.ComponentCode)
                    .Select(i => new OverdueItemResponse
                    {
                        ComponentCode = i.Component.ShortCode ?? i.Component.ComponentCode,
                        ComponentName = i.Component.ComponentName,
                        ItemCode = i.ComponentItem != null ? i.ComponentItem.ItemCode : null,
                        Quantity = i.Quantity,
                    })
                    .ToList(),
            });

        var page = await PagedResult<OverdueBorrowResponse>.CreateAsync(result, paging, ct);
        foreach (var item in page.Items)
            item.DaysOverdue = (int)(now - item.DueDate.AddDays(1)).TotalDays + 1;

        return page;
    }

    public async Task<IReadOnlyList<TopComponentResponse>> GetTopComponentsAsync(
        TopComponentQueryParams query, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);

        var stats = await FilterRequests(BorrowRequests(scope), query.RoomId, query.ClassId)
            .SelectMany(r => r.BorrowItems)
            .Where(i => i.IssuedAt != null && i.IssuedAt >= period.FromUtc && i.IssuedAt < period.ToExclusiveUtc)
            .GroupBy(i => i.ComponentId)
            .Select(g => new
            {
                ComponentId = g.Key,
                TimesBorrowed = g.Select(i => i.BorrowRequestId).Distinct().Count(),
                TotalQuantity = g.Sum(i => i.Quantity),
            })
            .OrderByDescending(s => s.TimesBorrowed).ThenByDescending(s => s.TotalQuantity)
            .Take(query.Top)
            .ToListAsync(ct);

        var componentIds = stats.Select(s => s.ComponentId).ToList();
        var components = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => componentIds.Contains(c.ComponentId))
            .ToDictionaryAsync(c => c.ComponentId, ct);

        return stats.Select(s => new TopComponentResponse
        {
            ComponentId = s.ComponentId,
            ComponentCode = components[s.ComponentId].ShortCode ?? components[s.ComponentId].ComponentCode,
            ComponentName = components[s.ComponentId].ComponentName,
            Unit = components[s.ComponentId].Unit,
            TimesBorrowed = s.TimesBorrowed,
            TotalQuantity = s.TotalQuantity,
        }).ToList();
    }

    public async Task<DashboardResponse> GetDashboardAsync(CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        var dashboard = new DashboardResponse();

        if (scope.SeesAll || scope.IsLabStaff)
        {
            List<Guid>? rooms = null;
            if (!scope.SeesAll)
                rooms = scope.RoomIds;

            var summary = StockSummary(new StockSummaryQueryParams(), rooms);
            dashboard.TotalComponents = await summary.CountAsync(ct);
            dashboard.LowStockCount = await summary.CountAsync(s => s.IsLowStock, ct);
            dashboard.StockedComponents = await summary.CountAsync(s => s.IsStocked, ct);
            dashboard.OutOfStockCount = await summary.CountAsync(s => s.Available == 0, ct);
            dashboard.BelowMinStockCount = await summary.CountAsync(s => s.IsLowStock && s.Available > 0, ct);
        }

        if (scope.SeesAll)
        {
            var stockValue = await BuildStockValueAsync(null, ct);
            dashboard.StockValue = stockValue.TotalValue;

            var today = ReportPeriod.VietnamToday();
            var monthStart = ReportPeriod.StartOfVietnamDay(new DateTime(today.Year, today.Month, 1));
            var receipts = _uow.Repository<StockReceipt>().QueryNoTracking()
                .Where(r => r.Status == StockReceiptStatuses.Completed && r.ReceivedAt >= monthStart);
            dashboard.ReceiptsThisMonth = await receipts.CountAsync(ct);
            dashboard.ReceiptAmountThisMonth = await receipts.SumAsync(r => r.TotalAmount, ct);
        }

        var requests = BorrowRequests(scope);

        if (scope.SeesAll)
        {
            dashboard.PendingApprovals = await requests.CountAsync(r => r.Status == BorrowRequestStatuses.Pending, ct);
        }
        else if (scope.IsLecturer)
        {
            var userId = _currentUser.UserId ?? throw new UnauthorizedException();
            dashboard.PendingApprovals = await _uow.Repository<BorrowRequest>().QueryNoTracking()
                .CountAsync(r => r.Status == BorrowRequestStatuses.Pending
                                 && r.Class != null && r.Class.Instructor != null
                                 && r.Class.Instructor.UserId == userId, ct);
        }

        if (scope.SeesAll || scope.IsLabStaff)
            dashboard.ReadyToIssue = await requests.CountAsync(r => r.Status == BorrowRequestStatuses.Ready, ct);

        var overdueBefore = OverdueBefore(DateTime.UtcNow);
        dashboard.BorrowingCount = await requests.CountAsync(r => BorrowedStatuses.Contains(r.Status), ct);
        dashboard.OverdueCount = await requests.CountAsync(r => BorrowedStatuses.Contains(r.Status) && r.DueDate < overdueBefore, ct);

        return dashboard;
    }

    /// <summary>
    /// What really came in and out: moves inside the labs of the report and cancelled receipts add up to nothing.
    /// A unit found again counts under Retire; without a lab filter nothing can move between labs, so a move that does
    /// not balance (stock older than the ledger) counts as an adjustment.
    /// </summary>
    private static IEnumerable<MovementLine> NetMovements(List<MovementLine> lines, bool limitedToLabs)
    {
        var result = new List<MovementLine>();

        foreach (var line in lines)
        {
            if (line.Type == InventoryTransactionTypes.Move && IsFoundAgain(line))
                result.Add(new MovementLine
                {
                    TransactionId = line.TransactionId,
                    Type = InventoryTransactionTypes.Retire,
                    QuantityChange = line.QuantityChange,
                    CreatedAt = line.CreatedAt,
                    Reason = line.Reason,
                    CabinetCode = line.CabinetCode,
                    RoomName = line.RoomName,
                    PerformedByName = line.PerformedByName,
                    ItemCode = line.ItemCode,
                });
            else if (line.Type != InventoryTransactionTypes.Move && !IsReceiptLine(line))
                result.Add(line);
        }

        var moveType = InventoryTransactionTypes.Adjust;
        if (limitedToLabs)
            moveType = InventoryTransactionTypes.Move;
        foreach (var move in lines
                     .Where(l => l.Type == InventoryTransactionTypes.Move && !IsFoundAgain(l))
                     .GroupBy(l => new { l.CreatedAt, l.ItemId }))
        {
            var first = move.First();
            result.Add(new MovementLine
            {
                TransactionId = first.TransactionId,
                Type = moveType,
                QuantityChange = move.Sum(l => l.QuantityChange),
                CreatedAt = first.CreatedAt,
                Reason = first.Reason,
                CabinetCode = first.CabinetCode,
                RoomName = first.RoomName,
                PerformedByName = first.PerformedByName,
                ItemCode = first.ItemCode,
            });
        }

        foreach (var receipt in lines.Where(IsReceiptLine).GroupBy(l => l.ReceiptId))
        {
            var first = receipt.First();
            var change = receipt.Sum(l => l.QuantityChange);
            var type = InventoryTransactionTypes.Receipt;
            if (change < 0)
                type = InventoryTransactionTypes.ReceiptCancel;
            result.Add(new MovementLine
            {
                TransactionId = first.TransactionId,
                Type = type,
                QuantityChange = change,
                CreatedAt = first.CreatedAt,
                ReceiptId = first.ReceiptId,
                ReceiptCode = first.ReceiptCode,
                CabinetCode = first.CabinetCode,
                RoomName = first.RoomName,
                PerformedByName = first.PerformedByName,
                Reason = first.Reason,
            });
        }

        return result.Where(l => l.QuantityChange != 0);
    }

    private static bool IsFoundAgain(MovementLine line) =>
        line.Reason != null && line.Reason.StartsWith($"{ComponentItemStatuses.Lost} -> ");

    private static bool IsReceiptLine(MovementLine line) =>
        line.Type == InventoryTransactionTypes.Receipt || line.Type == InventoryTransactionTypes.ReceiptCancel;

    /// <summary>Per-component stock in the given labs (null = all labs), as SQL.</summary>
    private IQueryable<StockSummaryResponse> StockSummary(StockSummaryQueryParams query, List<Guid>? rooms)
    {
        var components = _uow.Repository<Component>().QueryNoTracking().Where(c => c.IsActive);
        var items = _uow.Repository<ComponentItem>().QueryNoTracking();
        var stocks = _uow.Repository<ConsumableStock>().QueryNoTracking();
        var allItems = items;
        var allStocks = stocks;

        if (rooms != null)
        {
            items = items.Where(i => rooms.Contains(i.Cabinet.RoomId));
            stocks = stocks.Where(s => rooms.Contains(s.Cabinet.RoomId));
            // Include configured components with no stock yet, but not unrelated labs' catalog entries.
            components = components.Where(c => c.LabRoomComponents.Any(l => rooms.Contains(l.RoomId))
                                                || items.Any(i => i.ComponentId == c.ComponentId)
                                                || stocks.Any(s => s.ComponentId == c.ComponentId));
        }

        if (query.CategoryId.HasValue)
            components = components.Where(c => c.CategoryId == query.CategoryId.Value);

        if (!string.IsNullOrWhiteSpace(query.TrackingType))
        {
            var trackingType = query.TrackingType.Trim().ToUpper();
            components = components.Where(c => c.TrackingType == trackingType);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            components = components.Where(c => c.ComponentCode.ToLower().Contains(keyword)
                                            || (c.ShortCode != null && c.ShortCode.ToLower().Contains(keyword))
                                            || c.ComponentName.ToLower().Contains(keyword));
        }

        return components.Select(c => new StockSummaryResponse
        {
            ComponentId = c.ComponentId,
            ComponentCode = c.ShortCode ?? c.ComponentCode,
            ComponentName = c.ComponentName,
            CategoryName = c.Category.CategoryName,
            TrackingType = c.TrackingType,
            Unit = c.Unit,
            Available = stocks.Where(s => s.ComponentId == c.ComponentId).Sum(s => s.Quantity)
                        + items.Count(i => i.ComponentId == c.ComponentId && i.Status == ComponentItemStatuses.Available),
            Borrowed = items.Count(i => i.ComponentId == c.ComponentId && i.Status == ComponentItemStatuses.Borrowed),
            LostOrRetired = items.Count(i => i.ComponentId == c.ComponentId
                                             && (i.Status == ComponentItemStatuses.Lost || i.Status == ComponentItemStatuses.Retired)),
            SystemQuantity = allStocks.Where(s => s.ComponentId == c.ComponentId).Sum(s => s.Quantity)
                             + allItems.Count(i => i.ComponentId == c.ComponentId
                                                   && (i.Status == ComponentItemStatuses.Available
                                                       || i.Status == ComponentItemStatuses.Borrowed)),
            MinStock = c.MinStock,
            IsStocked = items.Any(i => i.ComponentId == c.ComponentId) || stocks.Any(s => s.ComponentId == c.ComponentId),
            IsLowStock = c.MinStock != null
                         && (items.Any(i => i.ComponentId == c.ComponentId) || stocks.Any(s => s.ComponentId == c.ComponentId))
                         && allStocks.Where(s => s.ComponentId == c.ComponentId).Sum(s => s.Quantity)
                            + allItems.Count(i => i.ComponentId == c.ComponentId
                                                  && (i.Status == ComponentItemStatuses.Available
                                                      || i.Status == ComponentItemStatuses.Borrowed))
                            < c.MinStock,
        });
    }

    /// <summary>Units in stock or lent out at their purchase price, plus consumables at the latest receipt price.</summary>
    private async Task<StockValueResponse> BuildStockValueAsync(Guid? roomId, CancellationToken ct)
    {
        var units = await _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => i.Status == ComponentItemStatuses.Available || i.Status == ComponentItemStatuses.Borrowed)
            .Where(i => roomId == null || i.Cabinet.RoomId == roomId)
            .GroupBy(i => new { i.Component.Category.CategoryName, i.Cabinet.Room.RoomCode })
            .Select(g => new { g.Key.CategoryName, g.Key.RoomCode, Value = g.Sum(i => i.PurchasePrice ?? 0) })
            .ToListAsync(ct);

        var receiptItems = CompletedReceiptItems();
        var consumables = await _uow.Repository<ConsumableStock>().QueryNoTracking()
            .Where(s => s.Quantity > 0 && (roomId == null || s.Cabinet.RoomId == roomId))
            .Select(s => new
            {
                s.ComponentId,
                s.Component.Category.CategoryName,
                s.Cabinet.Room.RoomCode,
                s.Quantity,
                UnitPrice = receiptItems
                    .Where(ri => ri.ComponentId == s.ComponentId)
                    .OrderByDescending(ri => ri.Receipt.ReceivedAt)
                    .Select(ri => (decimal?)ri.UnitPrice)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        var lines = units
            .Select(u => new { u.CategoryName, u.RoomCode, u.Value, IsUnit = true })
            .Concat(consumables.Select(c => new
            {
                c.CategoryName, c.RoomCode, Value = c.Quantity * (c.UnitPrice ?? 0), IsUnit = false,
            }))
            .ToList();

        return new StockValueResponse
        {
            TotalValue = lines.Sum(l => l.Value),
            UnitValue = lines.Where(l => l.IsUnit).Sum(l => l.Value),
            ConsumableValue = lines.Where(l => !l.IsUnit).Sum(l => l.Value),
            UnpricedComponents = consumables.Where(c => c.UnitPrice == null).Select(c => c.ComponentId).Distinct().Count(),
            ByCategory = lines.GroupBy(l => l.CategoryName)
                .Select(g => new ValueGroupResponse { Key = g.Key, Value = g.Sum(l => l.Value) })
                .OrderByDescending(g => g.Value).ToList(),
            ByRoom = lines.GroupBy(l => l.RoomCode)
                .Select(g => new ValueGroupResponse { Key = g.Key, Value = g.Sum(l => l.Value) })
                .OrderByDescending(g => g.Value).ToList(),
        };
    }

    /// <summary>Last unit price on a completed receipt, per component.</summary>
    private async Task<Dictionary<Guid, decimal>> LastUnitPricesAsync(List<Guid> componentIds, CancellationToken ct)
    {
        var receiptItems = CompletedReceiptItems();
        var prices = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => componentIds.Contains(c.ComponentId))
            .Select(c => new
            {
                c.ComponentId,
                UnitPrice = receiptItems
                    .Where(ri => ri.ComponentId == c.ComponentId)
                    .OrderByDescending(ri => ri.Receipt.ReceivedAt)
                    .Select(ri => (decimal?)ri.UnitPrice)
                    .FirstOrDefault(),
            })
            .ToListAsync(ct);

        return prices.ToDictionary(p => p.ComponentId, p => p.UnitPrice ?? 0);
    }

    internal static IQueryable<BorrowRequest> FilterRequests(IQueryable<BorrowRequest> requests, Guid? roomId, Guid? classId)
    {
        if (roomId.HasValue)
            requests = requests.Where(r => r.RoomId == roomId.Value);

        if (classId.HasValue)
            requests = requests.Where(r => r.ClassId == classId.Value);

        return requests;
    }

    /// <summary>Stock reports (stock, low stock, stock card, warranty) are for Admin and inventory managers only.</summary>
    private static void EnsureSeesStock(ReportScope scope)
    {
        if (!scope.SeesAll)
            throw new ForbiddenException("Chỉ Admin và quản lý kho được xem báo cáo tồn kho");
    }

    private static void EnsureSeesMoney(ReportScope scope)
    {
        if (!scope.SeesAll)
            throw new ForbiddenException("Chỉ Admin và quản lý kho được xem báo cáo giá trị tiền");
    }

    private static double? AverageHours(IEnumerable<TimeSpan> durations)
    {
        var list = durations.ToList();
        if (list.Count == 0)
            return null;

        return Math.Round(list.Average(d => d.TotalHours), 2);
    }

    private IQueryable<StockReceiptItem> CompletedReceiptItems() =>
        _uow.Repository<StockReceiptItem>().QueryNoTracking()
            .Where(ri => ri.Receipt.Status == StockReceiptStatuses.Completed);

    /// <summary>All requests for Admin/InventoryManager; otherwise those of the user's labs (LabStaff) and classes (Lecturer).</summary>
    private IQueryable<BorrowRequest> BorrowRequests(ReportScope scope)
    {
        var requests = _uow.Repository<BorrowRequest>().QueryNoTracking();
        if (scope.SeesAll)
            return requests;

        if (!scope.IsLabStaff && !scope.IsLecturer)
            throw new ForbiddenException("Bạn không có quyền xem báo cáo mượn trả");

        var rooms = scope.RoomIds;
        var classes = scope.ClassIds;
        return requests.Where(r => rooms.Contains(r.RoomId) || (r.ClassId != null && classes.Contains(r.ClassId.Value)));
    }

    /// <summary>Labs an inventory report covers: null = all labs.</summary>
    private static List<Guid>? InventoryRooms(ReportScope scope, Guid? roomId)
    {
        if (!scope.SeesAll && !scope.IsLabStaff)
            throw new ForbiddenException("Chỉ Admin, quản lý kho và nhân viên lab được xem báo cáo kho");

        if (roomId.HasValue)
        {
            if (!scope.SeesAll && !scope.RoomIds.Contains(roomId.Value))
                throw new ForbiddenException("Bạn không phụ trách lab này");

            return new List<Guid> { roomId.Value };
        }

        if (scope.SeesAll)
            return null;

        return scope.RoomIds;
    }

    private async Task<ReportScope> GetScopeAsync(CancellationToken ct)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();
        var seesAll = _currentUser.IsInRole(RoleNames.Admin) || _currentUser.IsInRole(RoleNames.InventoryManager);
        var isLabStaff = _currentUser.IsInRole(RoleNames.LabStaff);
        var isLecturer = _currentUser.IsInRole(RoleNames.Lecturer);

        var roomIds = new List<Guid>();
        if (!seesAll && isLabStaff)
        {
            roomIds = await _uow.Repository<LabRoomStaff>().QueryNoTracking()
                .Where(s => s.UserId == userId)
                .Select(s => s.RoomId)
                .ToListAsync(ct);
        }

        var classIds = new List<Guid>();
        if (!seesAll && isLecturer)
        {
            classIds = await _uow.Repository<Class>().QueryNoTracking()
                .Where(c => c.Instructor != null && c.Instructor.UserId == userId)
                .Select(c => c.ClassId)
                .ToListAsync(ct);
        }

        return new ReportScope
        {
            SeesAll = seesAll,
            IsLabStaff = isLabStaff,
            IsLecturer = isLecturer,
            RoomIds = roomIds,
            ClassIds = classIds,
        };
    }

    /// <summary>
    /// due_date is the start (00:00 Vietnam time) of the last day to return, so a request is overdue only once that whole
    /// day has passed: due_date is before this moment.
    /// </summary>
    public async Task<ExportFileResponse> ExportStockSummaryAsync(
        StockSummaryQueryParams query, CancellationToken ct = default)
    {
        var page = await GetStockSummaryAsync(query, new PageParams { Page = 1, Size = 5000 }, ct);
        return ExcelExport.BuildStockSummary(page.Items);
    }

    public async Task<InOutBalanceReportResponse> GetInOutBalanceAsync(
        InOutBalanceQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesStock(scope);
        var rooms = InventoryRooms(scope, query.RoomId);
        var period = ReportPeriod.Create(query.FromDate, query.ToDate);

        var compQuery = _uow.Repository<Component>().QueryNoTracking().Where(c => c.IsActive);
        if (query.CategoryId.HasValue)
            compQuery = compQuery.Where(c => c.CategoryId == query.CategoryId.Value);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            compQuery = compQuery.Where(c =>
                c.ComponentName.Contains(term)
                || c.ComponentCode.Contains(term)
                || (c.ShortCode != null && c.ShortCode.Contains(term)));
        }

        if (rooms != null)
        {
            var itemsInRooms = _uow.Repository<ComponentItem>().QueryNoTracking().Where(i => rooms.Contains(i.Cabinet.RoomId));
            var stocksInRooms = _uow.Repository<ConsumableStock>().QueryNoTracking().Where(s => rooms.Contains(s.Cabinet.RoomId));
            compQuery = compQuery.Where(c =>
                c.LabRoomComponents.Any(l => rooms.Contains(l.RoomId))
                || itemsInRooms.Any(i => i.ComponentId == c.ComponentId)
                || stocksInRooms.Any(s => s.ComponentId == c.ComponentId));
        }

        var components = await compQuery
            .OrderBy(c => c.ComponentName)
            .Select(c => new
            {
                c.ComponentId,
                Code = c.ShortCode ?? c.ComponentCode,
                c.ComponentName,
                CategoryName = c.Category != null ? c.Category.CategoryName : null,
                c.Unit,
                c.TrackingType,
            })
            .ToListAsync(ct);

        if (components.Count == 0)
        {
            return new InOutBalanceReportResponse
            {
                FromDate = period.FromDate,
                ToDate = period.ToDate,
                TotalClosingValue = scope.SeesAll ? 0m : null,
                Items = new PagedResult<InOutBalanceRowResponse>
                {
                    Items = new List<InOutBalanceRowResponse>(),
                    PageNumber = paging.Page,
                    PageSize = paging.Size,
                    TotalCount = 0,
                },
            };
        }

        var componentIds = components.Select(c => c.ComponentId).ToList();

        var txQuery = _uow.Repository<InventoryTransaction>().QueryNoTracking()
            .Where(t => componentIds.Contains(t.ComponentId));
        if (rooms != null)
            txQuery = txQuery.Where(t => t.CabinetId != null && rooms.Contains(t.Cabinet!.RoomId));

        var openingMap = await txQuery
            .Where(t => t.CreatedAt < period.FromUtc)
            .GroupBy(t => t.ComponentId)
            .Select(g => new { ComponentId = g.Key, Qty = g.Sum(t => t.QuantityChange) })
            .ToDictionaryAsync(x => x.ComponentId, x => x.Qty, ct);

        var periodTx = await txQuery
            .Where(t => t.CreatedAt >= period.FromUtc && t.CreatedAt < period.ToExclusiveUtc)
            .Select(t => new
            {
                t.ComponentId,
                Line = new MovementLine
                {
                    Type = t.Type,
                    QuantityChange = t.QuantityChange,
                    ItemId = t.ItemId,
                    ReceiptId = t.ReceiptId,
                    CreatedAt = t.CreatedAt,
                    Reason = t.Reason,
                },
            })
            .ToListAsync(ct);

        var periodMap = periodTx
            .GroupBy(x => x.ComponentId)
            .ToDictionary(
                g => g.Key,
                g =>
                {
                    var net = NetMovements(g.Select(x => x.Line).ToList(), rooms != null).ToList();
                    var inQty = net.Where(m => m.QuantityChange > 0).Sum(m => m.QuantityChange);
                    var outQty = -net.Where(m => m.QuantityChange < 0).Sum(m => m.QuantityChange);
                    return (InQty: inQty, OutQty: outQty);
                });

        Dictionary<Guid, decimal>? priceMap = null;
        if (scope.SeesAll)
        {
            var latestPrices = await CompletedReceiptItems()
                .Where(ri => componentIds.Contains(ri.ComponentId))
                .Select(ri => new { ri.ComponentId, ri.UnitPrice, ri.Receipt.ReceivedAt })
                .ToListAsync(ct);

            priceMap = latestPrices
                .GroupBy(x => x.ComponentId)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderByDescending(x => x.ReceivedAt).First().UnitPrice);
        }

        var rows = new List<InOutBalanceRowResponse>(components.Count);
        foreach (var c in components)
        {
            var opening = openingMap.GetValueOrDefault(c.ComponentId, 0);
            var (inQty, outQty) = periodMap.GetValueOrDefault(c.ComponentId, (0, 0));
            var closing = opening + inQty - outQty;

            if (query.OnlyWithActivity && opening == 0 && inQty == 0 && outQty == 0 && closing == 0)
                continue;

            decimal? unitPrice = null;
            decimal? closingValue = null;
            if (priceMap != null && priceMap.TryGetValue(c.ComponentId, out var p))
            {
                unitPrice = p;
                closingValue = Math.Max(0, closing) * p;
            }
            else if (scope.SeesAll)
            {
                unitPrice = 0m;
                closingValue = 0m;
            }

            rows.Add(new InOutBalanceRowResponse
            {
                ComponentId = c.ComponentId,
                ComponentCode = c.Code,
                ComponentName = c.ComponentName,
                CategoryName = c.CategoryName,
                Unit = c.Unit,
                TrackingType = c.TrackingType,
                OpeningQty = opening,
                InQty = inQty,
                OutQty = outQty,
                ClosingQty = closing,
                UnitPrice = unitPrice,
                ClosingValue = closingValue,
            });
        }

        var totalOpening = rows.Sum(r => r.OpeningQty);
        var totalIn = rows.Sum(r => r.InQty);
        var totalOut = rows.Sum(r => r.OutQty);
        var totalClosing = rows.Sum(r => r.ClosingQty);
        decimal? totalValue = scope.SeesAll ? rows.Sum(r => r.ClosingValue ?? 0m) : null;

        var pageSize = Math.Clamp(paging.Size, 1, 5000);
        var pageNumber = Math.Clamp(paging.Page, 1, int.MaxValue / pageSize);
        var pageItems = rows
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return new InOutBalanceReportResponse
        {
            FromDate = period.FromDate,
            ToDate = period.ToDate,
            TotalOpeningQty = totalOpening,
            TotalInQty = totalIn,
            TotalOutQty = totalOut,
            TotalClosingQty = totalClosing,
            TotalClosingValue = totalValue,
            Items = new PagedResult<InOutBalanceRowResponse>
            {
                Items = pageItems,
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = rows.Count,
            },
        };
    }

    public async Task<ExportFileResponse> ExportInOutBalanceAsync(
        InOutBalanceQueryParams query, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        var report = await GetInOutBalanceAsync(query, new PageParams { Page = 1, Size = 5000 }, ct);
        return ExcelExport.BuildInOutBalance(report, scope.SeesAll);
    }

    public async Task<ExportFileResponse> ExportLossesAsync(
        ReportPeriodQueryParams query, CancellationToken ct = default)
    {
        var report = await GetLossesAsync(query, ct);
        return ExcelExport.BuildLosses(report);
    }

    public async Task<ExportFileResponse> ExportOverdueBorrowsAsync(
        OverdueBorrowQueryParams query, CancellationToken ct = default)
    {
        var page = await GetOverdueBorrowsAsync(query, new PageParams { Page = 1, Size = 5000 }, ct);
        return ExcelExport.BuildOverdueBorrows(page.Items);
    }

    public async Task<AnnualAuditReportResponse> GetAnnualAuditReportAsync(
        int year, Guid? roomId, CancellationToken ct = default)
    {
        var scope = await GetScopeAsync(ct);
        EnsureSeesMoney(scope);

        var safeYear = Math.Clamp(year, 2000, 2100);
        var fromUtc = DateTime.SpecifyKind(new DateTime(safeYear, 1, 1).AddHours(-7), DateTimeKind.Utc);
        var toExclusiveUtc = DateTime.SpecifyKind(new DateTime(safeYear + 1, 1, 1).AddHours(-7), DateTimeKind.Utc);

        var targetAccuracyPct = Math.Clamp(await SystemSettingValues.GetIntAsync(_uow, SystemSettingKeys.AuditTargetAccuracyPct, ct) ?? 95, 1, 100);
        var maxDiscrepancyPct = Math.Clamp(await SystemSettingValues.GetIntAsync(_uow, SystemSettingKeys.AuditMaxDiscrepancyValuePct, ct) ?? 2, 0, 100);
        var maxLossRatePct = Math.Clamp(await SystemSettingValues.GetIntAsync(_uow, SystemSettingKeys.AuditMaxLossRatePct, ct) ?? 1, 0, 100);
        var plannedAudits = Math.Clamp(await SystemSettingValues.GetIntAsync(_uow, SystemSettingKeys.AuditPlannedPerYear, ct) ?? 4, 1, 50);

        var auditQuery = _uow.Repository<InventoryAudit>().QueryNoTracking()
            .Where(a => a.Status == InventoryAuditStatuses.Completed
                        && a.AuditDate >= fromUtc
                        && a.AuditDate < toExclusiveUtc);
        if (roomId.HasValue)
            auditQuery = auditQuery.Where(a => a.RoomId == roomId.Value);

        var audits = await auditQuery
            .OrderBy(a => a.AuditDate)
            .Select(a => new
            {
                a.AuditId,
                a.AuditDate,
                RoomCode = a.Room != null ? a.Room.RoomCode : "",
                RoomName = a.Room != null ? a.Room.RoomName : "",
                Counts = a.InventoryAuditCounts.Select(c => new
                {
                    c.ComponentId,
                    ComponentCode = c.Component.ShortCode ?? c.Component.ComponentCode,
                    c.Component.ComponentName,
                    c.Component.TrackingType,
                    c.SystemQuantity,
                    c.CountedQuantity,
                }).ToList(),
                Extras = a.InventoryAuditExtras
                    .Where(e => e.ComponentId != null)
                    .Select(e => new
                    {
                        ComponentId = e.ComponentId!.Value,
                        ComponentCode = e.Component!.ShortCode ?? e.Component.ComponentCode,
                        e.Component.ComponentName,
                        e.Component.TrackingType,
                    }).ToList(),
            })
            .ToListAsync(ct);

        var allComponentIds = audits
            .SelectMany(a => a.Counts.Select(c => c.ComponentId).Concat(a.Extras.Select(e => e.ComponentId)))
            .Distinct()
            .ToList();
        var prices = await LastUnitPricesAsync(allComponentIds, ct);

        var rounds = new List<AnnualAuditRoundResponse>();
        var discrepancyMap = new Dictionary<Guid, AnnualAuditDiscrepancyComponentResponse>();
        int totalCheckedLines = 0;
        int matchedLines = 0;
        decimal totalAuditedValue = 0m;
        decimal totalDiscrepancyValue = 0m;

        for (var i = 0; i < audits.Count; i++)
        {
            var audit = audits[i];
            var vnDate = audit.AuditDate.AddHours(7);
            int roundChecked = audit.Counts.Count;
            int roundMatched = 0;
            decimal roundAuditedVal = 0m;
            decimal roundDiscVal = 0m;
            var roundMismatchedComps = new HashSet<Guid>();

            foreach (var c in audit.Counts)
            {
                var unitPrice = prices.GetValueOrDefault(c.ComponentId);
                roundAuditedVal += c.SystemQuantity * unitPrice;

                var diff = c.CountedQuantity - c.SystemQuantity;
                if (diff == 0)
                {
                    roundMatched++;
                    continue;
                }

                var absQty = Math.Abs(diff);
                var lineDiscVal = absQty * unitPrice;
                roundDiscVal += lineDiscVal;

                if (!discrepancyMap.TryGetValue(c.ComponentId, out var entry))
                {
                    entry = new AnnualAuditDiscrepancyComponentResponse
                    {
                        ComponentId = c.ComponentId,
                        ComponentCode = c.ComponentCode,
                        ComponentName = c.ComponentName,
                        TrackingType = c.TrackingType,
                    };
                    discrepancyMap[c.ComponentId] = entry;
                }

                if (roundMismatchedComps.Add(c.ComponentId))
                    entry.MismatchCount++;

                if (diff < 0) entry.TotalShortageQty += absQty;
                else entry.TotalSurplusQty += absQty;

                entry.TotalDiscrepancyValue += lineDiscVal;
            }

            foreach (var extraGroup in audit.Extras.GroupBy(e => e.ComponentId))
            {
                var first = extraGroup.First();
                var qty = extraGroup.Count();
                var unitPrice = prices.GetValueOrDefault(first.ComponentId);
                var extraVal = qty * unitPrice;
                roundDiscVal += extraVal;

                if (!discrepancyMap.TryGetValue(first.ComponentId, out var entry))
                {
                    entry = new AnnualAuditDiscrepancyComponentResponse
                    {
                        ComponentId = first.ComponentId,
                        ComponentCode = first.ComponentCode,
                        ComponentName = first.ComponentName,
                        TrackingType = first.TrackingType,
                    };
                    discrepancyMap[first.ComponentId] = entry;
                }

                if (roundMismatchedComps.Add(first.ComponentId))
                    entry.MismatchCount++;

                entry.TotalSurplusQty += qty;
                entry.TotalDiscrepancyValue += extraVal;
            }

            totalCheckedLines += roundChecked;
            matchedLines += roundMatched;
            totalAuditedValue += roundAuditedVal;
            totalDiscrepancyValue += roundDiscVal;

            rounds.Add(new AnnualAuditRoundResponse
            {
                AuditId = audit.AuditId,
                AuditDate = audit.AuditDate,
                RoomCode = audit.RoomCode,
                RoomName = audit.RoomName,
                Label = string.IsNullOrEmpty(audit.RoomCode)
                    ? $"Đợt {i + 1} ({vnDate:dd/MM})"
                    : $"{audit.RoomCode} ({vnDate:dd/MM})",
                TotalChecked = roundChecked,
                MatchedCount = roundMatched,
                AccuracyPct = roundChecked > 0 ? Math.Round(roundMatched * 100m / roundChecked, 1) : 0m,
                DiscrepancyValue = roundDiscVal,
            });
        }

        // Lost value in the year excluding recovered items (whose status returned to Available)
        var lostTxQuery = _uow.Repository<InventoryTransaction>().QueryNoTracking()
            .Where(t => t.CreatedAt >= fromUtc
                        && t.CreatedAt < toExclusiveUtc
                        && t.Type == InventoryTransactionTypes.Retire
                        && t.ItemId != null
                        && t.Item!.Status == ComponentItemStatuses.Lost);
        if (roomId.HasValue)
            lostTxQuery = lostTxQuery.Where(t => t.CabinetId != null && t.Cabinet!.RoomId == roomId.Value);

        var lostUnits = await lostTxQuery
            .Select(t => new { t.ItemId, Price = t.Item!.PurchasePrice ?? 0m })
            .Distinct()
            .ToListAsync(ct);
        var lostValue = lostUnits.Sum(u => u.Price);

        var stockValueBaseline = (await BuildStockValueAsync(roomId, ct)).TotalValue;

        var completedAudits = audits.Count;
        var accuracyPct = totalCheckedLines > 0 ? Math.Round(matchedLines * 100m / totalCheckedLines, 1) : 0m;
        var discrepancyValuePct = totalAuditedValue > 0 ? Math.Round(totalDiscrepancyValue * 100m / totalAuditedValue, 2) : 0m;
        var lossRatePct = stockValueBaseline > 0 ? Math.Round(lostValue * 100m / stockValueBaseline, 2) : 0m;
        var scheduleCompliancePct = plannedAudits > 0 ? Math.Round(completedAudits * 100m / plannedAudits, 1) : 0m;

        var accuracyPassed = completedAudits > 0 && accuracyPct >= targetAccuracyPct;
        var discrepancyPassed = completedAudits > 0 && discrepancyValuePct <= maxDiscrepancyPct;
        var lossRatePassed = lossRatePct <= maxLossRatePct;
        var schedulePassed = completedAudits >= plannedAudits;

        var failedCount = (!accuracyPassed ? 1 : 0)
            + (!discrepancyPassed ? 1 : 0)
            + (!lossRatePassed ? 1 : 0)
            + (!schedulePassed ? 1 : 0);

        var conclusion = (failedCount >= 2 || !lossRatePassed)
            ? "Failed"
            : failedCount == 1
                ? "NeedsImprovement"
                : "Good";

        return new AnnualAuditReportResponse
        {
            Year = safeYear,
            RoomId = roomId,
            Conclusion = conclusion,
            FailedCount = failedCount,
            Thresholds = new AnnualAuditThresholdsResponse
            {
                TargetAccuracyPct = targetAccuracyPct,
                MaxDiscrepancyValuePct = maxDiscrepancyPct,
                MaxLossRatePct = maxLossRatePct,
                PlannedAuditsPerYear = plannedAudits,
            },
            AccuracyPct = accuracyPct,
            MatchedLines = matchedLines,
            TotalCheckedLines = totalCheckedLines,
            AccuracyPassed = accuracyPassed,
            DiscrepancyValue = totalDiscrepancyValue,
            TotalAuditedValue = totalAuditedValue,
            DiscrepancyValuePct = discrepancyValuePct,
            DiscrepancyPassed = discrepancyPassed,
            LostValue = lostValue,
            StockValueBaseline = stockValueBaseline,
            LossRatePct = lossRatePct,
            LossRatePassed = lossRatePassed,
            CompletedAudits = completedAudits,
            PlannedAudits = plannedAudits,
            ScheduleCompliancePct = scheduleCompliancePct,
            SchedulePassed = schedulePassed,
            Rounds = rounds,
            TopDiscrepancies = discrepancyMap.Values
                .OrderByDescending(d => d.MismatchCount)
                .ThenByDescending(d => d.TotalDiscrepancyValue)
                .Take(10)
                .ToList(),
        };
    }

    private static DateTime OverdueBefore(DateTime now) => now.AddDays(-1);
}
