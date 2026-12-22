using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Common;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.External.Storage;
using SmartLab.BLL.Interfaces.AuditLogs;
using SmartLab.BLL.Interfaces.Inventory;
using SmartLab.BLL.Services.Reports;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Inventory;

public class StockReceiptService : IStockReceiptService
{
    private const string InvoiceStorageFolder = "invoices";
    private const string ReceiptCodeUniqueConstraint = "stock_receipts_receipt_code_key";
    private const string ItemCodeUniqueConstraint = "component_items_item_code_key";
    private const string SupplierInvoiceUniqueConstraint = "stock_receipts_supplier_invoice_key";
    private const string SerialUniqueConstraint = "ux_component_items_serial";
    private const string ConsumableStockKey = "consumable_stocks_pkey";
    private const string CancelledReceiptMessage = "Phiếu nhập kho đã bị hủy, không sửa được";

    /// <summary>Each round at least one of the racing receipts is saved, so this covers that many simultaneous receipts.</summary>
    private const int MaxCodeAttempts = 10;

    /// <summary>Vietnam has no DST, so a fixed UTC+7 offset is exact.</summary>
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;
    private readonly IFileStorage _fileStorage;
    private readonly IAuditLogger _auditLogger;
    private readonly ILogger<StockReceiptService> _logger;

    public StockReceiptService(
        IUnitOfWork uow, ICurrentUserService currentUser, IFileStorage fileStorage,
        IAuditLogger auditLogger, ILogger<StockReceiptService> logger)
    {
        _uow = uow;
        _currentUser = currentUser;
        _fileStorage = fileStorage;
        _auditLogger = auditLogger;
        _logger = logger;
    }

    public Task<PagedResult<StockReceiptResponse>> GetReceiptsAsync(
        StockReceiptQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var receipts = _uow.Repository<StockReceipt>().QueryNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            receipts = receipts.Where(r => r.ReceiptCode.ToLower().Contains(keyword)
                                        || r.SupplierName.ToLower().Contains(keyword)
                                        || (r.InvoiceNumber != null && r.InvoiceNumber.ToLower().Contains(keyword)));
        }

        var status = StockReceiptStatuses.Normalize(query.Status);
        if (status != null)
            receipts = receipts.Where(r => r.Status == status);

        if (query.FromDate.HasValue)
        {
            var from = VietnamDays.StartUtc(query.FromDate.Value);
            receipts = receipts.Where(r => r.ReceivedAt >= from);
        }

        if (query.ToDate.HasValue)
        {
            var toExclusive = VietnamDays.EndExclusiveUtc(query.ToDate.Value);
            receipts = receipts.Where(r => r.ReceivedAt < toExclusive);
        }

        var result = receipts
            .OrderByDescending(r => r.ReceivedAt).ThenBy(r => r.ReceiptId)
            .Select(r => new StockReceiptResponse
            {
                ReceiptId = r.ReceiptId,
                ReceiptCode = r.ReceiptCode,
                SupplierName = r.SupplierName,
                InvoiceNumber = r.InvoiceNumber,
                InvoiceDate = r.InvoiceDate,
                Status = r.Status,
                ReceivedAt = r.ReceivedAt,
                CreatedAt = r.CreatedAt,
                TotalAmount = r.TotalAmount,
                CreatedBy = r.CreatedBy,
                CreatedByName = r.CreatedByNavigation.FullName,
                LineCount = r.StockReceiptItems.Count,
                TotalQuantity = r.StockReceiptItems.Sum(i => i.Quantity),
            });

        return PagedResult<StockReceiptResponse>.CreateAsync(result, paging, ct);
    }

    public async Task<StockReceiptDetailResponse> GetReceiptByIdAsync(Guid receiptId, CancellationToken ct = default)
    {
        var receipt = await _uow.Repository<StockReceipt>().QueryNoTracking()
                   .Where(r => r.ReceiptId == receiptId)
                   .Select(r => new StockReceiptDetailResponse
                   {
                       ReceiptId = r.ReceiptId,
                       ReceiptCode = r.ReceiptCode,
                       SupplierName = r.SupplierName,
                       InvoiceNumber = r.InvoiceNumber,
                       InvoiceDate = r.InvoiceDate,
                       Status = r.Status,
                       ReceivedAt = r.ReceivedAt,
                       CreatedAt = r.CreatedAt,
                       TotalAmount = r.TotalAmount,
                       CreatedBy = r.CreatedBy,
                       CreatedByName = r.CreatedByNavigation.FullName,
                       LineCount = r.StockReceiptItems.Count,
                       TotalQuantity = r.StockReceiptItems.Sum(i => i.Quantity),
                       Note = r.Note,
                       CancelledAt = r.CancelledAt,
                       CancelledBy = r.CancelledBy,
                       CancelledByName = r.CancelledByNavigation != null ? r.CancelledByNavigation.FullName : null,
                       CancelReason = r.CancelReason,
                       InvoiceUrl = r.InvoiceUrl,
                       UpdatedAt = r.UpdatedAt,
                       UpdatedBy = r.UpdatedBy,
                       UpdatedByName = r.UpdatedByNavigation != null ? r.UpdatedByNavigation.FullName : null,
                       Items = r.StockReceiptItems
                           .OrderBy(i => i.Component.ComponentCode).ThenBy(i => i.Cabinet.CabinetCode)
                           .Select(i => new StockReceiptLineResponse
                           {
                               ReceiptItemId = i.ReceiptItemId,
                               ComponentId = i.ComponentId,
                               ComponentCode = i.Component.ShortCode ?? i.Component.ComponentCode,
                               ComponentName = i.Component.ComponentName,
                               Manufacturer = i.Component.Manufacturer,
                               TrackingType = i.Component.TrackingType,
                               Unit = i.Component.Unit,
                               CabinetId = i.CabinetId,
                               CabinetCode = i.Cabinet.CabinetCode,
                               DocumentQuantity = i.DocumentQuantity,
                               Quantity = i.Quantity,
                               UnitPrice = i.UnitPrice,
                               SubTotal = i.SubTotal,
                               Units = i.ComponentItems
                                   .OrderBy(u => u.ItemCode)
                                   .Select(u => new StockReceiptUnitResponse
                                   {
                                       ItemId = u.ItemId,
                                       ItemCode = u.ItemCode,
                                       SerialNumber = u.SerialNumber,
                                       HardwareVersion = u.HardwareVersion,
                                       WarrantyExpiresAt = u.WarrantyExpiresAt,
                                   })
                                   .ToList(),
                           })
                           .ToList(),
                   })
                   .FirstOrDefaultAsync(ct)
               ?? throw new NotFoundException("Không tìm thấy phiếu nhập kho");

        var lineNo = 1;
        foreach (var line in receipt.Items)
        {
            line.LineNo = lineNo;
            lineNo++;
        }
        receipt.TotalAmountInWords = MoneyInWords.ToVietnameseDong(receipt.TotalAmount);

        return receipt;
    }

    public async Task<StockReceiptDetailResponse> CreateReceiptAsync(
        CreateStockReceiptRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        InventoryAuditExtra? auditExtra = null;
        if (request.AuditExtraId.HasValue)
        {
            auditExtra = await _uow.Repository<InventoryAuditExtra>().Query()
                .Include(e => e.Audit)
                .FirstOrDefaultAsync(e => e.ExtraId == request.AuditExtraId.Value, ct)
                ?? throw new NotFoundException("Không tìm thấy linh kiện thừa trong phiên kiểm kê");

            if (auditExtra.Audit.Status != InventoryAuditStatuses.Completed)
                throw new BadRequestException("Chỉ được lập phiếu nhập kho sau khi đã duyệt kết quả kiểm kê");

            if (auditExtra.ReceiptId.HasValue)
                throw new ConflictException("Linh kiện thừa này đã được lập phiếu nhập kho trước đó");

            if (request.Items.Count != 1 || request.Items[0].Quantity != 1)
                throw new BadRequestException("Phiếu nhập cho linh kiện thừa chỉ nhập đúng 1 dòng với số lượng 1");

            if (auditExtra.ComponentId.HasValue && request.Items[0].ComponentId != auditExtra.ComponentId.Value)
                throw new BadRequestException("Linh kiện trên phiếu nhập không khớp với linh kiện thừa của phiên kiểm kê");
        }

        var components = await LoadComponentsAsync(request, ct);
        await EnsureCabinetsUsableAsync(request, components, ct);
        await ValidateUnitsAsync(request, components, ct);

        var supplierName = request.SupplierName.Trim();
        var invoiceNumber = CleanInvoiceNumber(request.InvoiceNumber);
        await EnsureInvoiceNotEnteredAsync(supplierName, invoiceNumber, null, ct);

        var now = DateTime.UtcNow;
        var receivedAt = now;
        if (request.ReceivedAt.HasValue)
            receivedAt = ToReceivedAt(request.ReceivedAt.Value, now);

        var invoiceDate = ToInvoiceDate(request.InvoiceDate, now);
        EnsureInvoiceBeforeReceipt(invoiceDate, receivedAt);

        var receipt = new StockReceipt
        {
            ReceiptCode = await GenerateReceiptCodeAsync(now, ct),
            SupplierName = supplierName,
            InvoiceNumber = invoiceNumber,
            InvoiceDate = invoiceDate,
            Status = StockReceiptStatuses.Completed,
            ReceivedAt = receivedAt,
            CreatedAt = now,
            CreatedBy = userId,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
        };
        var nextUnitNumbers = await NextUnitNumbersAsync(components, ct);
        AddLines(receipt, request, components, nextUnitNumbers, now);
        foreach (var line in request.Items)
            receipt.InventoryTransactions.Add(ReceiptTransaction(line.ComponentId, line.CabinetId, line.Quantity, null, userId, now));

        await _uow.Repository<StockReceipt>().AddAsync(receipt, ct);
        if (auditExtra != null)
            auditExtra.Receipt = receipt;
        await _auditLogger.AddAsync(AuditActions.CreateStockReceipt, nameof(StockReceipt), receipt.ReceiptId.ToString(),
            newValue: new { receipt.ReceiptCode, receipt.SupplierName, receipt.TotalAmount, LineCount = request.Items.Count }, ct: ct);
        var consumableLines = ConsumableRequestLines(request, components);

        var attempt = 1;
        while (true)
        {
            await using var tx = await _uow.BeginTransactionAsync(ct);
            var addedStocks = await AddConsumableStockAsync(consumableLines, now, ct);
            try
            {
                await _uow.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);
                break;
            }
            catch (DbUpdateException ex) when (IsRetryableConflict(ex) && attempt < MaxCodeAttempts)
            {
                await tx.RollbackAsync(ct);
                foreach (var stock in addedStocks)
                    _uow.Repository<ConsumableStock>().Remove(stock);

                attempt++;
                receipt.ReceiptCode = await GenerateReceiptCodeAsync(now, ct);
                await RenumberUnitsAsync(receipt, components, ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
            {
                throw ConflictFor(pg, supplierName, invoiceNumber);
            }
        }

        return await GetReceiptByIdAsync(receipt.ReceiptId, ct);
    }

    /// <summary>
    /// Conflicts that a fresh attempt fixes: receipt codes and unit codes are "highest + 1", so two receipts saved at the
    /// same time can pick the same one; and two receipts can both insert the first stock row of a component in a cabinet.
    /// The loser rolls back, takes new codes and saves again (the stock row then exists and is incremented).
    /// </summary>
    private static bool IsRetryableConflict(DbUpdateException ex)
        => ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: ReceiptCodeUniqueConstraint or ItemCodeUniqueConstraint or ConsumableStockKey,
        };

    /// <summary>Gives the unit lines of the receipt fresh item codes after a code conflict.</summary>
    private async Task RenumberUnitsAsync(StockReceipt receipt, Dictionary<Guid, Component> components, CancellationToken ct)
    {
        var nextUnitNumbers = await NextUnitNumbersAsync(components, ct);
        foreach (var line in receipt.StockReceiptItems)
        {
            foreach (var unit in line.ComponentItems)
                unit.ItemCode = NextItemCode(components[line.ComponentId], nextUnitNumbers);
        }
    }

    /// <summary>The 409 for a unique index that is not a generated code: same invoice entered twice, or a serial already in stock.</summary>
    private static ConflictException ConflictFor(PostgresException ex, string supplierName, string? invoiceNumber)
    {
        if (ex.ConstraintName == SupplierInvoiceUniqueConstraint)
            return new ConflictException($"Hóa đơn số {invoiceNumber} của {supplierName} đã được nhập ở phiếu khác");
        if (ex.ConstraintName == SerialUniqueConstraint)
            return new ConflictException("Có serial vừa được nhập ở phiếu khác, vui lòng kiểm tra lại");
        return new ConflictException("Có thao tác nhập kho khác đang chạy cùng lúc, vui lòng thử lại");
    }

    public async Task<StockReceiptDetailResponse> UpdateReceiptAsync(
        Guid receiptId, UpdateStockReceiptRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var receipt = await _uow.Repository<StockReceipt>().Query()
                          .FirstOrDefaultAsync(r => r.ReceiptId == receiptId, ct)
                      ?? throw new NotFoundException("Không tìm thấy phiếu nhập kho");
        if (receipt.Status == StockReceiptStatuses.Cancelled)
            throw new ConflictException(CancelledReceiptMessage);

        var supplierName = request.SupplierName.Trim();
        var invoiceNumber = CleanInvoiceNumber(request.InvoiceNumber);
        await EnsureInvoiceNotEnteredAsync(supplierName, invoiceNumber, receiptId, ct);

        var now = DateTime.UtcNow;
        receipt.SupplierName = supplierName;
        receipt.InvoiceNumber = invoiceNumber;
        receipt.InvoiceDate = ToInvoiceDate(request.InvoiceDate, now);
        receipt.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        receipt.UpdatedAt = now;
        receipt.UpdatedBy = userId;

        var receivedAt = ToReceivedAt(request.ReceivedAt!.Value, now);
        EnsureInvoiceBeforeReceipt(receipt.InvoiceDate, receivedAt);

        await using var tx = await _uow.BeginTransactionAsync(ct);

        if (receivedAt != receipt.ReceivedAt)
        {
            receipt.ReceivedAt = receivedAt;
            await _uow.Repository<ComponentItem>().Query()
                .Where(i => i.ReceiptItem != null && i.ReceiptItem.ReceiptId == receiptId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.ImportedAt, receivedAt)
                    .SetProperty(i => i.UpdatedAt, now), ct);
        }

        await SaveReceiptChangesAsync(supplierName, invoiceNumber, ct);
        await tx.CommitAsync(ct);

        return await GetReceiptByIdAsync(receiptId, ct);
    }

    /// <summary>The invoice date is kept as a date only (midnight UTC) and cannot be after today in Vietnam.</summary>
    private static DateTime? ToInvoiceDate(DateTime? value, DateTime now)
    {
        if (!value.HasValue)
            return null;

        var invoiceDate = value.Value.Date;
        if (invoiceDate > now.Add(VietnamUtcOffset).Date)
            throw new BadRequestException("Ngày hóa đơn không được ở tương lai");
        return DateTime.SpecifyKind(invoiceDate, DateTimeKind.Utc);
    }

    /// <summary>
    /// The supplier invoices before (or the day) the goods arrive: an invoice date after the receiving day (both as
    /// Vietnam calendar days) means one of the two dates was typed wrong.
    /// </summary>
    private static void EnsureInvoiceBeforeReceipt(DateTime? invoiceDate, DateTime receivedAt)
    {
        if (!invoiceDate.HasValue)
            return;

        var receivedDay = receivedAt.Add(VietnamUtcOffset).Date;
        if (invoiceDate.Value.Date > receivedDay)
            throw new BadRequestException(
                $"Ngày hóa đơn ({invoiceDate.Value:dd/MM/yyyy}) không được sau ngày nhập kho ({receivedDay:dd/MM/yyyy})");
    }

    private static string? CleanInvoiceNumber(string? invoiceNumber)
    {
        if (string.IsNullOrWhiteSpace(invoiceNumber))
            return null;
        return invoiceNumber.Trim();
    }

    /// <summary>
    /// The same supplier invoice must not be entered twice: another non-cancelled receipt with the same supplier
    /// and invoice number (case-insensitive) gives 409. <paramref name="exceptReceiptId"/> is the receipt being edited.
    /// </summary>
    private async Task EnsureInvoiceNotEnteredAsync(
        string supplierName, string? invoiceNumber, Guid? exceptReceiptId, CancellationToken ct)
    {
        if (invoiceNumber == null)
            return;

        var supplier = supplierName.ToLower();
        var number = invoiceNumber.ToLower();
        var existingCode = await _uow.Repository<StockReceipt>().QueryNoTracking()
            .Where(r => r.Status == StockReceiptStatuses.Completed
                        && r.InvoiceNumber != null
                        && r.SupplierName.ToLower() == supplier
                        && r.InvoiceNumber.ToLower() == number
                        && r.ReceiptId != exceptReceiptId)
            .Select(r => r.ReceiptCode)
            .FirstOrDefaultAsync(ct);
        if (existingCode != null)
            throw new ConflictException($"Hóa đơn số {invoiceNumber} của {supplierName} đã được nhập ở phiếu {existingCode}");
    }

    private static List<StockReceiptItem> ConsumableLines(StockReceipt receipt)
    {
        return receipt.StockReceiptItems
            .Where(i => i.Component.TrackingType == ComponentTrackingTypes.Consumable)
            .ToList();
    }

    private static List<StockReceiptLineRequest> ConsumableRequestLines(
        CreateStockReceiptRequest request, Dictionary<Guid, Component> components)
    {
        return request.Items
            .Where(i => components[i.ComponentId].TrackingType == ComponentTrackingTypes.Consumable)
            .ToList();
    }

    /// <summary>One inventory_transactions row for a receipt line: Receipt when stock goes up, ReceiptCancel when it goes down.</summary>
    private static InventoryTransaction ReceiptTransaction(
        Guid componentId, Guid cabinetId, int quantityChange, string? reason, Guid userId, DateTime now)
    {
        var type = InventoryTransactionTypes.Receipt;
        if (quantityChange < 0)
            type = InventoryTransactionTypes.ReceiptCancel;

        return new InventoryTransaction
        {
            Type = type,
            ComponentId = componentId,
            CabinetId = cabinetId,
            QuantityChange = quantityChange,
            Reason = reason,
            CreatedBy = userId,
            CreatedAt = now,
        };
    }

    public async Task<StockReceiptDetailResponse> UploadInvoiceAsync(
        Guid receiptId, UploadInvoiceRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var receipt = await _uow.Repository<StockReceipt>().Query()
                          .FirstOrDefaultAsync(r => r.ReceiptId == receiptId, ct)
                      ?? throw new NotFoundException("Không tìm thấy phiếu nhập kho");
        if (receipt.Status == StockReceiptStatuses.Cancelled)
            throw new ConflictException(CancelledReceiptMessage);

        StoredFile stored;
        await using (var content = request.File.OpenReadStream())
        {
            if (Path.GetExtension(request.File.FileName).ToLowerInvariant() == ".pdf")
                stored = await _fileStorage.UploadPdfAsync(content, request.File.FileName, InvoiceStorageFolder, ct);
            else
                stored = await _fileStorage.UploadImageAsync(content, request.File.FileName, InvoiceStorageFolder, ct);
        }

        var oldKey = receipt.InvoiceStorageKey;
        receipt.InvoiceUrl = stored.Url;
        receipt.InvoiceStorageKey = stored.Key;
        receipt.UpdatedAt = DateTime.UtcNow;
        receipt.UpdatedBy = userId;

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch
        {
            await TryDeleteStoredFileAsync(stored.Key);
            throw;
        }

        if (oldKey != null)
            await TryDeleteStoredFileAsync(oldKey);

        return await GetReceiptByIdAsync(receiptId, ct);
    }

    public async Task DeleteInvoiceAsync(Guid receiptId, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var receipt = await _uow.Repository<StockReceipt>().Query()
                          .FirstOrDefaultAsync(r => r.ReceiptId == receiptId, ct)
                      ?? throw new NotFoundException("Không tìm thấy phiếu nhập kho");
        if (receipt.Status == StockReceiptStatuses.Cancelled)
            throw new ConflictException(CancelledReceiptMessage);
        if (receipt.InvoiceStorageKey == null)
            throw new NotFoundException("Phiếu chưa có hóa đơn");

        var oldKey = receipt.InvoiceStorageKey;
        receipt.InvoiceUrl = null;
        receipt.InvoiceStorageKey = null;
        receipt.UpdatedAt = DateTime.UtcNow;
        receipt.UpdatedBy = userId;
        await _uow.SaveChangesAsync(ct);

        await TryDeleteStoredFileAsync(oldKey);
    }

    /// <summary>Best-effort delete of a stored file; a failure is only logged so the request still succeeds.</summary>
    private async Task TryDeleteStoredFileAsync(string key)
    {
        try
        {
            await _fileStorage.DeleteAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not delete stored file {StorageKey}", key);
        }
    }

    public async Task<StockReceiptDetailResponse> CancelReceiptAsync(
        Guid receiptId, CancelStockReceiptRequest request, CancellationToken ct = default)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedException();

        var now = DateTime.UtcNow;
        var reason = request.Reason.Trim();
        await using var tx = await _uow.BeginTransactionAsync(ct);

        var claimed = await _uow.Repository<StockReceipt>().Query()
            .Where(r => r.ReceiptId == receiptId && r.Status == StockReceiptStatuses.Completed)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, StockReceiptStatuses.Cancelled)
                .SetProperty(r => r.CancelledAt, now)
                .SetProperty(r => r.CancelledBy, userId)
                .SetProperty(r => r.CancelReason, reason), ct);
        if (claimed == 0)
            await ThrowReceiptNotEditableAsync(receiptId, "Phiếu nhập kho đã bị hủy trước đó", ct);

        var receipt = await LoadReceiptWithLinesAsync(receiptId, ct);

        var correctedComponentIds = await CorrectedComponentIdsAsync(receiptId, ct);
        if (correctedComponentIds.Count > 0)
        {
            var corrected = receipt.StockReceiptItems
                .Where(i => correctedComponentIds.Contains(i.ComponentId))
                .Select(i => $"{DisplayCode(i.Component)}: đã được sửa ở kho (điều chỉnh/chuyển tủ/thanh lý) theo phiếu này")
                .Distinct()
                .ToArray();
            throw new BadRequestException(
                "Không hủy được phiếu vì đã có linh kiện được sửa ở kho theo phiếu này, hãy điều chỉnh kho phần còn lại",
                new Dictionary<string, string[]> { ["items"] = corrected });
        }

        var consumableLines = ConsumableLines(receipt);
        await EnsureCanTakeOutAsync(receipt, consumableLines,
            "Không hủy được phiếu vì hàng của phiếu không còn nguyên trong kho", ct);

        var units = await _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => i.ReceiptItem != null && i.ReceiptItem.ReceiptId == receiptId)
            .Select(i => new { i.ItemId, i.ComponentId, i.CabinetId })
            .ToListAsync(ct);

        var removals = new List<StockRemoval>();
        foreach (var line in consumableLines)
            removals.Add(new StockRemoval(line.ComponentId, line.CabinetId, line.Quantity));
        foreach (var group in units.GroupBy(u => new { u.ComponentId, u.CabinetId }))
            removals.Add(new StockRemoval(group.Key.ComponentId, group.Key.CabinetId, group.Count()));
        await RoomStock.EnsureNotReservedAsync(_uow, removals, ct);

        await TakeConsumablesOutAsync(consumableLines, now, ct);
        await DeleteUnitsAsync(units.Select(u => u.ItemId).ToList(), ct);

        var transactions = new List<InventoryTransaction>();
        foreach (var line in consumableLines)
            transactions.Add(ReceiptTransaction(line.ComponentId, line.CabinetId, -line.Quantity, reason, userId, now));
        foreach (var group in units.GroupBy(u => new { u.ComponentId, u.CabinetId }))
            transactions.Add(ReceiptTransaction(group.Key.ComponentId, group.Key.CabinetId, -group.Count(), reason, userId, now));
        foreach (var transaction in transactions)
        {
            transaction.ReceiptId = receiptId;
            await _uow.Repository<InventoryTransaction>().AddAsync(transaction, ct);
        }
        await _auditLogger.AddAsync(AuditActions.CancelStockReceipt, nameof(StockReceipt), receiptId.ToString(),
            newValue: new { Reason = reason }, ct: ct);
        await _uow.SaveChangesAsync(ct);

        await tx.CommitAsync(ct);

        return await GetReceiptByIdAsync(receiptId, ct);
    }

    /// <summary>
    /// Components of the stock corrections made from the stock side for this receipt
    /// (adjust, move or retire with receipt_id). The receipt's own Receipt/ReceiptCancel rows do not count.
    /// </summary>
    private async Task<List<Guid>> CorrectedComponentIdsAsync(Guid receiptId, CancellationToken ct)
    {
        return await _uow.Repository<InventoryTransaction>().QueryNoTracking()
            .Where(t => t.ReceiptId == receiptId
                        && (t.Type == InventoryTransactionTypes.Adjust
                            || t.Type == InventoryTransactionTypes.Move
                            || t.Type == InventoryTransactionTypes.Retire))
            .Select(t => t.ComponentId)
            .Distinct()
            .ToListAsync(ct);
    }

    /// <summary>Loads the components of the request; each one must exist and be active.</summary>
    private async Task<Dictionary<Guid, Component>> LoadComponentsAsync(CreateStockReceiptRequest request, CancellationToken ct)
    {
        var componentIds = request.Items.Select(i => i.ComponentId).Distinct().ToList();
        var components = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => componentIds.Contains(c.ComponentId) && c.IsActive)
            .ToDictionaryAsync(c => c.ComponentId, ct);
        if (components.Count != componentIds.Count)
            throw new BadRequestException("Có linh kiện không tồn tại hoặc đã ngừng sử dụng");
        return components;
    }

    /// <summary>
    /// Every cabinet must be active, all of them in one lab (a receipt is the goods one lab received), and a cabinet kept
    /// for one kind of component (TrackingType) only takes that kind.
    /// </summary>
    private async Task EnsureCabinetsUsableAsync(
        CreateStockReceiptRequest request, Dictionary<Guid, Component> components, CancellationToken ct)
    {
        var cabinetIds = request.Items.Select(i => i.CabinetId).Distinct().ToList();
        var cabinets = await _uow.Repository<StorageCabinet>().QueryNoTracking()
            .Where(c => cabinetIds.Contains(c.CabinetId) && c.Status == CabinetStatuses.Active)
            .Select(c => new { c.CabinetId, c.CabinetCode, c.RoomId, c.TrackingType })
            .ToDictionaryAsync(c => c.CabinetId, ct);
        if (cabinets.Count != cabinetIds.Count)
            throw new BadRequestException("Có tủ không tồn tại hoặc đã ngừng hoạt động");

        if (cabinets.Values.Select(c => c.RoomId).Distinct().Count() > 1)
            throw new BadRequestException("Mỗi phiếu nhập chỉ nhập cho một lab, hàng của lab khác hãy lập phiếu khác");

        await LabComponents.EnsureReceivableAsync(_uow, cabinets.Values.First().RoomId, components.Keys.ToList(), ct);

        foreach (var line in request.Items)
        {
            var cabinet = cabinets[line.CabinetId];
            var component = components[line.ComponentId];
            if (cabinet.TrackingType != null && cabinet.TrackingType != component.TrackingType)
                throw new BadRequestException(CabinetRules.MisfitMessage(
                    DisplayCode(component), component.TrackingType, cabinet.CabinetCode, cabinet.TrackingType));
        }
    }

    /// <summary>Adds the request lines (and their units) to the receipt. The caller writes the inventory_transactions rows.</summary>
    private static void AddLines(
        StockReceipt receipt, CreateStockReceiptRequest request, Dictionary<Guid, Component> components,
        Dictionary<Guid, int> nextUnitNumbers, DateTime now)
    {
        foreach (var lineRequest in request.Items)
            AddLine(receipt, lineRequest, components[lineRequest.ComponentId], nextUnitNumbers, now);
        receipt.TotalAmount = receipt.StockReceiptItems.Sum(i => i.SubTotal);
    }

    private static void AddLine(
        StockReceipt receipt, StockReceiptLineRequest lineRequest, Component component,
        Dictionary<Guid, int> nextUnitNumbers, DateTime now)
    {
        var line = new StockReceiptItem
        {
            ComponentId = lineRequest.ComponentId,
            CabinetId = lineRequest.CabinetId,
            Quantity = lineRequest.Quantity,
            DocumentQuantity = lineRequest.DocumentQuantity ?? lineRequest.Quantity,
            UnitPrice = lineRequest.UnitPrice,
            SubTotal = lineRequest.Quantity * lineRequest.UnitPrice,
        };

        if (component.TrackingType == ComponentTrackingTypes.HighValue)
        {
            foreach (var unit in lineRequest.Units)
            {
                var itemCode = NextItemCode(component, nextUnitNumbers);
                line.ComponentItems.Add(CreateItem(lineRequest, unit, itemCode, receipt.ReceivedAt, now));
            }
        }
        else if (component.TrackingType == ComponentTrackingTypes.Reusable)
        {
            for (var n = 0; n < lineRequest.Quantity; n++)
            {
                var itemCode = NextItemCode(component, nextUnitNumbers);
                line.ComponentItems.Add(CreateItem(lineRequest, null, itemCode, receipt.ReceivedAt, now));
            }
        }

        receipt.StockReceiptItems.Add(line);
    }

    /// <summary>
    /// For each REUSABLE/HIGH_VALUE component of the request, the next unit number: highest number in its item codes + 1.
    /// Two receipts saved at the same time can pick the same code; CreateReceiptAsync then renumbers and saves again.
    /// </summary>
    private async Task<Dictionary<Guid, int>> NextUnitNumbersAsync(Dictionary<Guid, Component> components, CancellationToken ct)
    {
        var nextNumbers = new Dictionary<Guid, int>();
        foreach (var component in components.Values)
        {
            if (component.TrackingType == ComponentTrackingTypes.Consumable)
                continue;

            var prefix = $"{component.ComponentCode}-";
            var codes = await _uow.Repository<ComponentItem>().QueryNoTracking()
                .Where(i => i.ComponentId == component.ComponentId)
                .Select(i => i.ItemCode)
                .ToListAsync(ct);

            var maxNumber = 0;
            foreach (var code in codes)
            {
                if (code.StartsWith(prefix) && int.TryParse(code.Substring(prefix.Length), out var number) && number > maxNumber)
                    maxNumber = number;
            }
            nextNumbers[component.ComponentId] = maxNumber + 1;
        }
        return nextNumbers;
    }

    /// <summary>Code shown to users.</summary>
    private static string DisplayCode(Component component) => component.ShortCode ?? component.ComponentCode;

    /// <summary>Internal item code: &lt;component code&gt;-&lt;nnnn&gt;, e.g. LK-0002-0011.</summary>
    private static string NextItemCode(Component component, Dictionary<Guid, int> nextUnitNumbers)
    {
        var number = nextUnitNumbers[component.ComponentId];
        nextUnitNumbers[component.ComponentId] = number + 1;
        return $"{component.ComponentCode}-{number:D4}";
    }

    private async Task SaveReceiptChangesAsync(string supplierName, string? invoiceNumber, CancellationToken ct)
    {
        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            throw ConflictFor(pg, supplierName, invoiceNumber);
        }
    }

    /// <summary>Called when the receipt could not be claimed: it does not exist, or it is no longer Completed.</summary>
    private async Task ThrowReceiptNotEditableAsync(Guid receiptId, string message, CancellationToken ct)
    {
        if (!await _uow.Repository<StockReceipt>().QueryNoTracking().AnyAsync(r => r.ReceiptId == receiptId, ct))
            throw new NotFoundException("Không tìm thấy phiếu nhập kho");
        throw new ConflictException(message);
    }

    private async Task<StockReceipt> LoadReceiptWithLinesAsync(Guid receiptId, CancellationToken ct)
    {
        return await _uow.Repository<StockReceipt>().QueryNoTracking()
            .Include(r => r.StockReceiptItems).ThenInclude(i => i.Component)
            .Include(r => r.StockReceiptItems).ThenInclude(i => i.Cabinet)
            .FirstAsync(r => r.ReceiptId == receiptId, ct);
    }

    /// <summary>
    /// A whole receipt can only be taken back out while its goods are still there: each cabinet in <paramref name="consumablesToTakeOut"/>
    /// still holds the quantity to take out, and every unit of the receipt is still Available and never borrowed or reported.
    /// </summary>
    private async Task EnsureCanTakeOutAsync(
        StockReceipt receipt, List<StockReceiptItem> consumablesToTakeOut, string message, CancellationToken ct)
    {
        var problems = await ConsumableShortagesAsync(consumablesToTakeOut, ct);

        var unitLineIds = UnitLineIds(receipt);
        var units = await _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => i.ReceiptItemId != null && unitLineIds.Contains(i.ReceiptItemId.Value))
            .Select(i => new
            {
                Code = i.Component.ShortCode ?? i.Component.ComponentCode,
                i.SerialNumber,
                i.Status,
                WasUsed = i.BorrowItems.Any() || i.IssueReports.Any(),
            })
            .ToListAsync(ct);
        var unitProblems = new List<string>();
        foreach (var unit in units)
        {
            var problem = UnitProblem(unit.Code, unit.SerialNumber, unit.Status, unit.WasUsed);
            if (problem != null)
                unitProblems.Add(problem);
        }
        foreach (var group in unitProblems.GroupBy(p => p))
        {
            if (group.Count() == 1)
                problems.Add(group.Key);
            else
                problems.Add($"{group.Key} ({group.Count()} thiết bị)");
        }

        if (problems.Count > 0)
            throw new BadRequestException(message, new Dictionary<string, string[]> { ["items"] = problems.ToArray() });
    }

    /// <summary>One message for each CONSUMABLE line whose cabinet holds less than the quantity to take out.</summary>
    private async Task<List<string>> ConsumableShortagesAsync(List<StockReceiptItem> consumablesToTakeOut, CancellationToken ct)
    {
        var problems = new List<string>();
        foreach (var line in consumablesToTakeOut)
        {
            var inStock = await _uow.Repository<ConsumableStock>().QueryNoTracking()
                .Where(st => st.ComponentId == line.ComponentId && st.CabinetId == line.CabinetId)
                .Select(st => st.Quantity)
                .FirstOrDefaultAsync(ct);
            if (inStock < line.Quantity)
                problems.Add($"{DisplayCode(line.Component)}: cần trừ {line.Quantity} nhưng tủ {line.Cabinet.CabinetCode} chỉ còn {inStock}, hàng đã bị xuất hoặc chuyển bớt");
        }
        return problems;
    }

    /// <summary>Why a unit cannot be removed from stock, or null when it is Available and was never borrowed or reported.</summary>
    private static string? UnitProblem(string componentCode, string? serialNumber, string status, bool wasUsed)
    {
        var label = componentCode;
        if (serialNumber != null)
            label = $"{componentCode} số sê-ri {serialNumber}";

        if (status != ComponentItemStatuses.Available)
            return $"{label}: đang ở trạng thái {UnitStatusLabel(status)}";
        if (wasUsed)
            return $"{label}: đã từng được mượn hoặc báo lỗi";
        return null;
    }

    private static string UnitStatusLabel(string status) => status switch
    {
        "Available" => "đang trong kho",
        "Borrowed" => "đang được mượn",
        "Damaged" or "Broken" => "đang hư hỏng",
        "Lost" => "đã báo mất",
        "Retired" => "đã thanh lý",
        "Maintenance" => "đang bảo trì",
        _ => status,
    };

    /// <summary>
    /// Subtracts the CONSUMABLE quantities. The SQL re-checks the stock, so a change made after <see cref="EnsureCanTakeOutAsync"/> gives 409.
    /// </summary>
    private async Task TakeConsumablesOutAsync(List<StockReceiptItem> lines, DateTime now, CancellationToken ct)
    {
        foreach (var line in lines)
        {
            var quantity = line.Quantity;
            var taken = await _uow.Repository<ConsumableStock>().Query()
                .Where(st => st.ComponentId == line.ComponentId
                             && st.CabinetId == line.CabinetId
                             && st.Quantity >= quantity)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(st => st.Quantity, st => st.Quantity - quantity)
                    .SetProperty(st => st.UpdatedAt, now), ct);
            if (taken == 0)
                throw new ConflictException("Tồn kho vừa thay đổi bởi thao tác khác, vui lòng thử lại");
        }
    }

    /// <summary>
    /// Deletes the given units. The SQL re-checks that each one is still Available and was never borrowed or reported,
    /// so a unit changed after the check gives 409.
    /// </summary>
    private async Task DeleteUnitsAsync(List<Guid> itemIds, CancellationToken ct)
    {
        if (itemIds.Count == 0)
            return;

        var deleted = await _uow.Repository<ComponentItem>().Query()
            .Where(i => itemIds.Contains(i.ItemId)
                        && i.Status == ComponentItemStatuses.Available
                        && !i.BorrowItems.Any() && !i.IssueReports.Any())
            .ExecuteDeleteAsync(ct);
        if (deleted != itemIds.Count)
            throw new ConflictException("Linh kiện của phiếu vừa thay đổi bởi thao tác khác, vui lòng thử lại");
    }

    private static List<Guid> UnitLineIds(StockReceipt receipt)
    {
        return receipt.StockReceiptItems
            .Where(i => i.Component.TrackingType != ComponentTrackingTypes.Consumable)
            .Select(i => i.ReceiptItemId)
            .ToList();
    }

    /// <summary>
    /// Only HIGH_VALUE lines may carry units. They need one unit per quantity, and every serial must be new:
    /// not repeated in the receipt and not already in stock for the same component.
    /// </summary>
    private async Task ValidateUnitsAsync(
        CreateStockReceiptRequest request, Dictionary<Guid, Component> components, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();
        var serialsInRequest = new HashSet<(Guid ComponentId, string Serial)>();
        var linesToCheck = new List<(int Index, Guid ComponentId, List<string> Serials)>();

        for (var i = 0; i < request.Items.Count; i++)
        {
            var line = request.Items[i];
            var component = components[line.ComponentId];
            if (component.TrackingType != ComponentTrackingTypes.HighValue)
            {
                if (line.Units.Count > 0)
                    errors[$"items[{i}].units"] = new[] { $"{DisplayCode(component)} không phải thiết bị đắt tiền, không nhập serial" };
                continue;
            }

            if (line.Units.Count != line.Quantity)
            {
                errors[$"items[{i}].units"] = new[] { $"{DisplayCode(component)} là thiết bị đắt tiền, phải nhập thông tin cho đủ {line.Quantity} máy" };
                continue;
            }

            var serials = line.Units.Select(u => NormalizeSerial(u.SerialNumber)).ToList();
            var hasDuplicate = false;
            foreach (var serial in serials)
            {
                if (!serialsInRequest.Add((line.ComponentId, serial)))
                    hasDuplicate = true;
            }
            if (hasDuplicate)
            {
                errors[$"items[{i}].units"] = new[] { "Serial bị trùng trong phiếu" };
                continue;
            }

            linesToCheck.Add((i, line.ComponentId, serials));
        }

        if (linesToCheck.Count > 0)
        {
            var checkComponentIds = linesToCheck.Select(l => l.ComponentId).Distinct().ToList();
            var checkSerials = linesToCheck.SelectMany(l => l.Serials).Distinct().ToList();
            var existing = await _uow.Repository<ComponentItem>().QueryNoTracking()
                .Where(x => checkComponentIds.Contains(x.ComponentId)
                            && x.SerialNumber != null
                            && checkSerials.Contains(x.SerialNumber)
                            && x.Status != ComponentItemStatuses.Retired
                            && x.Status != ComponentItemStatuses.Lost)
                .Select(x => new { x.ComponentId, x.SerialNumber })
                .ToListAsync(ct);

            foreach (var line in linesToCheck)
            {
                var taken = existing
                    .Where(x => x.ComponentId == line.ComponentId && line.Serials.Contains(x.SerialNumber!))
                    .Select(x => x.SerialNumber!)
                    .ToList();
                if (taken.Count > 0)
                    errors[$"items[{line.Index}].units"] = new[] { $"Serial đã có trong kho: {string.Join(", ", taken)}" };
            }
        }

        if (errors.Count > 0)
            throw new BadRequestException("Thông tin phiếu nhập không hợp lệ", errors);
    }

    /// <summary>A new unit of the line; <paramref name="unit"/> carries the HIGH_VALUE details and is null for REUSABLE.</summary>
    private static ComponentItem CreateItem(
        StockReceiptLineRequest line, HighValueUnitRequest? unit, string itemCode, DateTime receivedAt, DateTime now)
    {
        var item = new ComponentItem
        {
            ItemCode = itemCode,
            ComponentId = line.ComponentId,
            CabinetId = line.CabinetId,
            Status = ComponentItemStatuses.Available,
            PurchasePrice = line.UnitPrice,
            ImportedAt = receivedAt,
            UpdatedAt = now,
        };

        if (unit != null)
        {
            item.SerialNumber = NormalizeSerial(unit.SerialNumber);
            item.HardwareVersion = string.IsNullOrWhiteSpace(unit.HardwareVersion) ? null : unit.HardwareVersion.Trim();
            if (unit.WarrantyExpiresAt.HasValue)
                item.WarrantyExpiresAt = DateTime.SpecifyKind(unit.WarrantyExpiresAt.Value.Date, DateTimeKind.Utc);
            item.Note = string.IsNullOrWhiteSpace(unit.Note) ? null : unit.Note.Trim();
        }

        return item;
    }

    /// <summary>
    /// Adds CONSUMABLE quantities to consumable_stocks, one row per component and cabinet.
    /// The increment runs as SQL (quantity = quantity + n) so two receipts saved at the same time cannot overwrite each other.
    /// Returns the new rows added to the change tracker, so a retry can drop them first.
    /// </summary>
    private async Task<List<ConsumableStock>> AddConsumableStockAsync(List<StockReceiptLineRequest> lines, DateTime now, CancellationToken ct)
    {
        var stocks = _uow.Repository<ConsumableStock>();
        var added = new List<ConsumableStock>();

        foreach (var line in lines)
        {
            var updated = await stocks.Query()
                .Where(st => st.ComponentId == line.ComponentId && st.CabinetId == line.CabinetId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(st => st.Quantity, st => st.Quantity + line.Quantity)
                    .SetProperty(st => st.UpdatedAt, now), ct);

            if (updated == 0)
            {
                var stock = new ConsumableStock
                {
                    ComponentId = line.ComponentId,
                    CabinetId = line.CabinetId,
                    Quantity = line.Quantity,
                    UpdatedAt = now,
                };
                await stocks.AddAsync(stock, ct);
                added.Add(stock);
            }
        }

        return added;
    }

    private static DateTime ToReceivedAt(DateTime value, DateTime now)
    {
        var receivedAt = ToUtc(value);
        if (receivedAt > now)
            throw new BadRequestException("Ngày nhận hàng không được ở tương lai");
        return receivedAt;
    }

    /// <summary>
    /// A value with offset or Z is converted to UTC; a value without offset is read as Vietnam time.
    /// </summary>
    private static DateTime ToUtc(DateTime value)
    {
        if (value.Kind == DateTimeKind.Utc)
            return value;
        if (value.Kind == DateTimeKind.Local)
            return value.ToUniversalTime();
        return DateTime.SpecifyKind(value - VietnamUtcOffset, DateTimeKind.Utc);
    }

    /// <summary>Used when a stock correction points at the receipt that caused it: the receipt must exist and contain the component.</summary>
    internal static async Task EnsureReceiptHasComponentAsync(
        IUnitOfWork uow, Guid receiptId, Guid componentId, CancellationToken ct)
    {
        var receipt = await uow.Repository<StockReceipt>().QueryNoTracking()
                          .Where(r => r.ReceiptId == receiptId)
                          .Select(r => new
                          {
                              r.ReceiptCode,
                              HasComponent = r.StockReceiptItems.Any(i => i.ComponentId == componentId),
                          })
                          .FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Không tìm thấy phiếu nhập kho");

        if (!receipt.HasComponent)
            throw new BadRequestException($"Phiếu {receipt.ReceiptCode} không có linh kiện này");
    }

    /// <summary>Serials are stored upper-case so "abc123" and "ABC123" count as the same unit.</summary>
    internal static string NormalizeSerial(string serial)
    {
        return serial.Trim().ToUpperInvariant();
    }

    /// <summary>PN-yyyyMMdd-nnn (Vietnam date): highest number of the day + 1, so a gap left by a deleted receipt is never reused.</summary>
    private async Task<string> GenerateReceiptCodeAsync(DateTime now, CancellationToken ct)
    {
        var prefix = $"PN-{now.Add(VietnamUtcOffset):yyyyMMdd}-";
        var todayCodes = await _uow.Repository<StockReceipt>().QueryNoTracking()
            .Where(r => r.ReceiptCode.StartsWith(prefix))
            .Select(r => r.ReceiptCode)
            .ToListAsync(ct);

        var maxNumber = 0;
        foreach (var code in todayCodes)
        {
            if (int.TryParse(code.Substring(prefix.Length), out var number) && number > maxNumber)
                maxNumber = number;
        }

        return $"{prefix}{maxNumber + 1:D3}";
    }

    public async Task<ExportFileResponse> ExportReceiptAsync(Guid receiptId, CancellationToken ct = default)
    {
        var receipt = await GetReceiptByIdAsync(receiptId, ct);
        return ExcelExport.BuildStockReceipt(receipt);
    }
}
