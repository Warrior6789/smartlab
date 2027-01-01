using Microsoft.EntityFrameworkCore;
using SmartLab.BLL.Common;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.Interfaces.Inventory;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Inventory;

public class InventoryTransactionService : IInventoryTransactionService
{
    private readonly IUnitOfWork _uow;

    public InventoryTransactionService(IUnitOfWork uow)
    {
        _uow = uow;
    }

    private IQueryable<InventoryTransaction> ApplyFilters(InventoryTransactionQueryParams query)
    {
        var transactions = _uow.Repository<InventoryTransaction>().QueryNoTracking();

        if (query.RoomId.HasValue)
            transactions = transactions.Where(t => t.Cabinet != null && t.Cabinet.RoomId == query.RoomId.Value);

        if (query.ComponentId.HasValue)
            transactions = transactions.Where(t => t.ComponentId == query.ComponentId.Value);

        if (query.CabinetId.HasValue)
            transactions = transactions.Where(t => t.CabinetId == query.CabinetId.Value);

        if (query.ItemId.HasValue)
            transactions = transactions.Where(t => t.ItemId == query.ItemId.Value);

        if (query.ReceiptId.HasValue)
            transactions = transactions.Where(t => t.ReceiptId == query.ReceiptId.Value);

        if (query.AuditId.HasValue)
            transactions = transactions.Where(t => t.AuditId == query.AuditId.Value);

        if (query.CreatedBy.HasValue)
            transactions = transactions.Where(t => t.CreatedBy == query.CreatedBy.Value);

        var type = InventoryTransactionTypes.Normalize(query.Type);
        if (type != null)
            transactions = transactions.Where(t => t.Type == type);

        if (query.FromDate.HasValue)
        {
            var from = VietnamDays.StartUtc(query.FromDate.Value);
            transactions = transactions.Where(t => t.CreatedAt >= from);
        }

        if (query.ToDate.HasValue)
        {
            var toExclusive = VietnamDays.EndExclusiveUtc(query.ToDate.Value);
            transactions = transactions.Where(t => t.CreatedAt < toExclusive);
        }

        return transactions;
    }

    public Task<PagedResult<InventoryTransactionResponse>> GetTransactionsAsync(
        InventoryTransactionQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var transactions = ApplyFilters(query);
        var asc = string.Equals(query.SortOrder, "asc", StringComparison.OrdinalIgnoreCase);
        var ordered = (query.SortBy?.Trim().ToLowerInvariant()) switch
        {
            "type" => asc
                ? transactions.OrderBy(t => t.Type).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId)
                : transactions.OrderByDescending(t => t.Type).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId),
            "componentname" => asc
                ? transactions.OrderBy(t => t.Component.ComponentName).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId)
                : transactions.OrderByDescending(t => t.Component.ComponentName).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId),
            "quantitychange" => asc
                ? transactions.OrderBy(t => t.QuantityChange).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId)
                : transactions.OrderByDescending(t => t.QuantityChange).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId),
            "location" => asc
                ? transactions.OrderBy(t => t.Cabinet != null ? t.Cabinet.Room.RoomCode : "").ThenBy(t => t.Cabinet != null ? t.Cabinet.CabinetCode : "").ThenByDescending(t => t.CreatedAt)
                : transactions.OrderByDescending(t => t.Cabinet != null ? t.Cabinet.Room.RoomCode : "").ThenByDescending(t => t.Cabinet != null ? t.Cabinet.CabinetCode : "").ThenByDescending(t => t.CreatedAt),
            "createdbyname" => asc
                ? transactions.OrderBy(t => t.CreatedByNavigation.FullName).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId)
                : transactions.OrderByDescending(t => t.CreatedByNavigation.FullName).ThenByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId),
            "createdat" => asc
                ? transactions.OrderBy(t => t.CreatedAt).ThenBy(t => t.TransactionId)
                : transactions.OrderByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId),
            _ => transactions.OrderByDescending(t => t.CreatedAt).ThenBy(t => t.TransactionId),
        };
        var result = ToResponses(ordered);
        return PagedResult<InventoryTransactionResponse>.CreateAsync(result, paging, ct);
    }

    public async Task<InventoryTransactionSummaryResponse> GetSummaryAsync(
        InventoryTransactionQueryParams query, CancellationToken ct = default)
    {
        var transactions = ApplyFilters(query);
        var summary = await transactions
            .GroupBy(_ => 1)
            .Select(g => new InventoryTransactionSummaryResponse
            {
                TotalTransactions = g.Count(),
                TotalIncrease = g.Sum(t => t.QuantityChange > 0 ? t.QuantityChange : 0),
                TotalDecrease = g.Sum(t => t.QuantityChange < 0 ? -t.QuantityChange : 0),
                NetChange = g.Sum(t => t.QuantityChange),
            })
            .FirstOrDefaultAsync(ct);

        return summary ?? new InventoryTransactionSummaryResponse();
    }

    internal static IQueryable<InventoryTransactionResponse> ToResponses(IQueryable<InventoryTransaction> transactions) =>
        transactions.Select(t => new InventoryTransactionResponse
        {
            TransactionId = t.TransactionId,
            Type = t.Type,
            ComponentId = t.ComponentId,
            ComponentCode = t.Component.ShortCode ?? t.Component.ComponentCode,
            ComponentName = t.Component.ComponentName,
            CabinetId = t.CabinetId,
            CabinetCode = t.Cabinet != null ? t.Cabinet.CabinetCode : null,
            RoomCode = t.Cabinet != null ? t.Cabinet.Room.RoomCode : null,
            ItemId = t.ItemId,
            ItemCode = t.Item != null ? t.Item.ItemCode : null,
            SerialNumber = t.Item != null ? t.Item.SerialNumber : null,
            QuantityChange = t.QuantityChange,
            Reason = t.Reason,
            ReceiptId = t.ReceiptId,
            ReceiptCode = t.Receipt != null ? t.Receipt.ReceiptCode : null,
            AuditId = t.AuditId,
            CreatedBy = t.CreatedBy,
            CreatedByName = t.CreatedByNavigation.FullName,
            CreatedAt = t.CreatedAt,
        });
}
