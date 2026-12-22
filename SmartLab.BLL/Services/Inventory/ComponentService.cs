using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.External.Storage;
using SmartLab.BLL.Interfaces.Inventory;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Inventory;

public class ComponentService : IComponentService
{
    private const string DatasheetStorageFolder = "datasheets";
    private const string ComponentCodePrefix = "LK-";
    private const string DefaultUnit = "cái";
    private const string ComponentCodeUniqueConstraint = "components_component_code_key";
    private const string ComponentNameUniqueConstraint = "components_name_key";
    private const string DuplicateNameMessage = "Tên linh kiện đã tồn tại";

    /// <summary>
    /// Concurrent creates can compute the same next code; the losers regenerate it and save again.
    /// Each round at least one request wins, so this covers up to this many simultaneous creates.
    /// </summary>
    private const int MaxCodeAttempts = 10;

    private readonly IUnitOfWork _uow;
    private readonly IFileStorage _fileStorage;
    private readonly ICurrentUserService _currentUser;
    private readonly ILogger<ComponentService> _logger;

    public ComponentService(
        IUnitOfWork uow, IFileStorage fileStorage, ICurrentUserService currentUser, ILogger<ComponentService> logger)
    {
        _uow = uow;
        _fileStorage = fileStorage;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<PagedResult<ComponentResponse>> GetComponentsAsync(
        ComponentQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var components = _uow.Repository<Component>().QueryNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            components = components.Where(c => c.ComponentCode.ToLower().Contains(keyword)
                                            || c.ComponentName.ToLower().Contains(keyword)
                                            || (c.ShortCode != null && c.ShortCode.ToLower().Contains(keyword))
                                            || (c.Manufacturer != null && c.Manufacturer.ToLower().Contains(keyword)));
        }

        if (query.CategoryId.HasValue)
            components = components.Where(c => c.CategoryId == query.CategoryId.Value);

        if (query.IsActive.HasValue)
            components = components.Where(c => c.IsActive == query.IsActive.Value);

        if (!string.IsNullOrWhiteSpace(query.TrackingType))
        {
            var trackingType = query.TrackingType.Trim().ToUpper();
            components = components.Where(c => c.TrackingType == trackingType);
        }

        if (query.RoomId.HasValue)
            components = components.Where(c => c.LabRoomComponents.Any(l => l.RoomId == query.RoomId.Value));

        if (query.KeptByLab == true)
            components = components.Where(c => c.LabRoomComponents.Any());

        if (query.ClassId.HasValue)
        {
            var classId = query.ClassId.Value;
            components = components.Where(c => c.LabRoomComponents.Any(l => l.Room.Courses.Any(co => co.Classes.Any(cl => cl.ClassId == classId))));
        }

        if (query.LowStock == true)
        {
            components = components.Where(c => c.MinStock != null
                                            && (c.TrackingType == ComponentTrackingTypes.Consumable
                                                ? c.ConsumableStocks.Sum(st => st.Quantity)
                                                : c.ComponentItems.Count(i => i.Status != ComponentItemStatuses.Retired))
                                            < c.MinStock);
        }

        var filterRoomId = query.RoomId;
        if (!filterRoomId.HasValue && query.ClassId.HasValue)
        {
            var classId = query.ClassId.Value;
            filterRoomId = await _uow.Repository<Class>().QueryNoTracking()
                .Where(cl => cl.ClassId == classId)
                .Select(cl => cl.Course.RoomId)
                .FirstOrDefaultAsync(ct);
        }

        var result = components
            .OrderBy(c => EF.Functions.Collate(c.ComponentName, DbCollations.Vietnamese)).ThenBy(c => c.ComponentId)
            .Select(c => new ComponentResponse
            {
                ComponentId = c.ComponentId,
                ComponentCode = c.ComponentCode,
                ShortCode = c.ShortCode,
                ComponentName = c.ComponentName,
                CategoryId = c.CategoryId,
                CategoryName = c.Category.CategoryName,
                Manufacturer = c.Manufacturer,
                PrimaryImageUrl = c.ComponentImages.Where(i => i.IsPrimary).Select(i => i.ImageUrl).FirstOrDefault(),
                IsActive = c.IsActive,
                TrackingType = c.TrackingType,
                Unit = c.Unit,
                TotalQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                    ? c.ConsumableStocks.Where(st => !filterRoomId.HasValue || st.Cabinet.RoomId == filterRoomId.Value).Sum(st => st.Quantity)
                    : c.ComponentItems.Count(i => (!filterRoomId.HasValue || i.Cabinet.RoomId == filterRoomId.Value) && i.Status != ComponentItemStatuses.Retired),
                AvailableQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                    ? c.ConsumableStocks.Where(st => !filterRoomId.HasValue || st.Cabinet.RoomId == filterRoomId.Value).Sum(st => st.Quantity)
                    : c.ComponentItems.Count(i => (!filterRoomId.HasValue || i.Cabinet.RoomId == filterRoomId.Value) && i.Status == ComponentItemStatuses.Available),
                BorrowedQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                    ? 0
                    : c.ComponentItems.Count(i => (!filterRoomId.HasValue || i.Cabinet.RoomId == filterRoomId.Value) && i.Status == ComponentItemStatuses.Borrowed),
                DamagedQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                    ? 0
                    : c.ComponentItems.Count(i => (!filterRoomId.HasValue || i.Cabinet.RoomId == filterRoomId.Value) && i.Status == ComponentItemStatuses.Damaged),
                LostQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                    ? 0
                    : c.ComponentItems.Count(i => (!filterRoomId.HasValue || i.Cabinet.RoomId == filterRoomId.Value) && i.Status == ComponentItemStatuses.Lost),
                MinStock = c.MinStock,
                LatestUnitPrice = c.StockReceiptItems
                    .Where(i => i.Receipt.Status == StockReceiptStatuses.Completed && i.UnitPrice > 0)
                    .OrderByDescending(i => i.Receipt.ReceivedAt)
                    .Select(i => (decimal?)i.UnitPrice)
                    .FirstOrDefault(),
                CreatedAt = c.CreatedAt,
                RoomCodes = c.LabRoomComponents.OrderBy(l => l.Room.RoomCode).Select(l => l.Room.RoomCode).ToList(),
            });

        var page = await PagedResult<ComponentResponse>.CreateAsync(result, paging, ct);
        var componentIds = page.Items.Select(c => c.ComponentId).ToList();

        var borrowable = filterRoomId.HasValue
            ? await RoomStock.GetAvailableAsync(_uow, filterRoomId.Value, componentIds, ct)
            : await RoomStock.GetTotalAvailableAsync(_uow, componentIds, ct);
        foreach (var component in page.Items)
            component.BorrowableQuantity = borrowable.GetValueOrDefault(component.ComponentId);

        if (_currentUser.HasPermission(PermissionCodes.StockReceiptManage))
        {
            var latestReceipts = await GetLatestReceiptsAsync(componentIds, ct);
            foreach (var component in page.Items)
                component.LatestReceipt = latestReceipts.GetValueOrDefault(component.ComponentId);
        }

        return page;
    }

    public async Task<ComponentDetailResponse> GetComponentByIdAsync(Guid componentId, CancellationToken ct = default)
    {
        var component = await _uow.Repository<Component>().QueryNoTracking()
                            .Where(c => c.ComponentId == componentId)
                            .Select(c => new ComponentDetailResponse
                            {
                                ComponentId = c.ComponentId,
                                ComponentCode = c.ComponentCode,
                                ShortCode = c.ShortCode,
                                ComponentName = c.ComponentName,
                                CategoryId = c.CategoryId,
                                CategoryName = c.Category.CategoryName,
                                Manufacturer = c.Manufacturer,
                                PrimaryImageUrl = c.ComponentImages.Where(i => i.IsPrimary).Select(i => i.ImageUrl).FirstOrDefault(),
                                IsActive = c.IsActive,
                                TrackingType = c.TrackingType,
                                Unit = c.Unit,
                                TotalQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                                    ? c.ConsumableStocks.Sum(st => st.Quantity)
                                    : c.ComponentItems.Count(i => i.Status != ComponentItemStatuses.Retired),
                                AvailableQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                                    ? c.ConsumableStocks.Sum(st => st.Quantity)
                                    : c.ComponentItems.Count(i => i.Status == ComponentItemStatuses.Available),
                                BorrowedQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                                    ? 0
                                    : c.ComponentItems.Count(i => i.Status == ComponentItemStatuses.Borrowed),
                                DamagedQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                                    ? 0
                                    : c.ComponentItems.Count(i => i.Status == ComponentItemStatuses.Damaged),
                                LostQuantity = c.TrackingType == ComponentTrackingTypes.Consumable
                                    ? 0
                                    : c.ComponentItems.Count(i => i.Status == ComponentItemStatuses.Lost),
                                MinStock = c.MinStock,
                                LatestUnitPrice = c.StockReceiptItems
                                    .Where(i => i.Receipt.Status == StockReceiptStatuses.Completed && i.UnitPrice > 0)
                                    .OrderByDescending(i => i.Receipt.ReceivedAt)
                                    .Select(i => (decimal?)i.UnitPrice)
                                    .FirstOrDefault(),
                                RoomCodes = c.LabRoomComponents.OrderBy(l => l.Room.RoomCode).Select(l => l.Room.RoomCode).ToList(),
                                Description = c.Description,
                                DatasheetUrl = c.DatasheetUrl,
                                CreatedAt = c.CreatedAt,
                                UpdatedAt = c.UpdatedAt,
                                Specs = c.ComponentSpecs
                                    .OrderBy(s => s.SpecKey)
                                    .Select(s => new ComponentSpecResponse
                                    {
                                        SpecId = s.SpecId,
                                        SpecKey = s.SpecKey,
                                        SpecValue = s.SpecValue,
                                        Unit = s.Unit,
                                    })
                                    .ToList(),
                                Images = c.ComponentImages
                                    .OrderByDescending(i => i.IsPrimary).ThenBy(i => i.CreatedAt).ThenBy(i => i.ImageId)
                                    .Select(i => new ComponentImageResponse
                                    {
                                        ImageId = i.ImageId,
                                        ImageUrl = i.ImageUrl,
                                        ImageType = i.ImageType,
                                        IsPrimary = i.IsPrimary,
                                        CreatedAt = i.CreatedAt,
                                    })
                                    .ToList(),
                            })
                            .FirstOrDefaultAsync(ct)
                        ?? throw new NotFoundException("Không tìm thấy linh kiện");

        var borrowable = await RoomStock.GetTotalAvailableAsync(_uow, new[] { componentId }, ct);
        component.BorrowableQuantity = borrowable.GetValueOrDefault(componentId);

        if (component.TrackingType == ComponentTrackingTypes.Consumable)
        {
            component.Stocks = await _uow.Repository<ConsumableStock>().QueryNoTracking()
                .Where(st => st.ComponentId == componentId && st.Quantity > 0)
                .Select(st => new CabinetStockResponse
                {
                    CabinetId = st.CabinetId,
                    CabinetCode = st.Cabinet.CabinetCode,
                    CabinetName = st.Cabinet.CabinetName,
                    RoomId = st.Cabinet.RoomId,
                    RoomCode = st.Cabinet.Room.RoomCode,
                    RoomName = st.Cabinet.Room.RoomName,
                    TotalQuantity = st.Quantity,
                    AvailableQuantity = st.Quantity,
                })
                .OrderBy(st => st.CabinetCode)
                .ToListAsync(ct);
        }
        else
        {
            component.Stocks = await _uow.Repository<ComponentItem>().QueryNoTracking()
                .Where(i => i.ComponentId == componentId
                            && i.Status != ComponentItemStatuses.Retired)
                .GroupBy(i => new { i.CabinetId, i.Cabinet.CabinetCode, i.Cabinet.CabinetName, i.Cabinet.RoomId, i.Cabinet.Room.RoomCode, i.Cabinet.Room.RoomName })
                .Select(g => new CabinetStockResponse
                {
                    CabinetId = g.Key.CabinetId,
                    CabinetCode = g.Key.CabinetCode,
                    CabinetName = g.Key.CabinetName,
                    RoomId = g.Key.RoomId,
                    RoomCode = g.Key.RoomCode,
                    RoomName = g.Key.RoomName,
                    TotalQuantity = g.Count(),
                    AvailableQuantity = g.Count(i => i.Status == ComponentItemStatuses.Available),
                })
                .OrderBy(s => s.CabinetCode)
                .ToListAsync(ct);
        }

        var datasheetKey = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => c.ComponentId == componentId)
            .Select(c => c.DatasheetStorageKey)
            .FirstOrDefaultAsync(ct);
        if (datasheetKey != null)
            component.DatasheetPreviewUrl = _fileStorage.GetPdfPreviewUrl(datasheetKey);

        return component;
    }

    /// <summary>
    /// The short code the user typed (upper-cased), or one made from the name (see ComponentShortCode). People only see this
    /// code, so it is never the same as another component's: a number is added when it is taken.
    /// </summary>
    private async Task<string?> ShortCodeForAsync(
        string? requested, string name, Guid categoryId, Guid? componentId, CancellationToken ct)
    {
        var code = requested?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(code))
            code = await GenerateShortCodeAsync(name, categoryId, ct);
        if (string.IsNullOrEmpty(code))
            return null;

        var candidate = code;
        for (var number = 2; await IsShortCodeTakenAsync(candidate, componentId, ct); number++)
        {
            var suffix = $"-{number}";
            var room = ComponentShortCode.MaxLength - suffix.Length;
            candidate = (code.Length > room ? code[..room] : code) + suffix;
        }

        return candidate;
    }

    private Task<bool> IsShortCodeTakenAsync(string code, Guid? componentId, CancellationToken ct)
        => _uow.Repository<Component>().QueryNoTracking()
            .AnyAsync(c => c.ComponentId != componentId
                           && ((c.ShortCode != null && c.ShortCode.ToUpper() == code) || c.ComponentCode.ToUpper() == code), ct);

    private async Task<string?> GenerateShortCodeAsync(string name, Guid categoryId, CancellationToken ct)
    {
        var categoryName = await _uow.Repository<ComponentCategory>().QueryNoTracking()
            .Where(c => c.CategoryId == categoryId)
            .Select(c => c.CategoryName)
            .FirstOrDefaultAsync(ct);
        return ComponentShortCode.Generate(name, categoryName);
    }

    public async Task<ComponentDetailResponse> CreateComponentAsync(CreateComponentRequest request, CancellationToken ct = default)
    {
        var components = _uow.Repository<Component>();

        await EnsureCategoryExistsAsync(request.CategoryId, ct);

        var name = request.ComponentName.Trim();
        await EnsureNameNotTakenAsync(name, null, ct);

        var now = DateTime.UtcNow;
        var component = new Component
        {
            CategoryId = request.CategoryId,
            ComponentCode = await GenerateComponentCodeAsync(ct),
            ComponentName = name,
            ShortCode = await ShortCodeForAsync(request.ShortCode, name, request.CategoryId, null, ct),
            Manufacturer = string.IsNullOrWhiteSpace(request.Manufacturer) ? null : request.Manufacturer.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            DatasheetUrl = string.IsNullOrWhiteSpace(request.DatasheetUrl) ? null : request.DatasheetUrl.Trim(),
            TrackingType = request.TrackingType.Trim().ToUpper(),
            Unit = CleanUnit(request.Unit),
            MinStock = request.MinStock,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now,
        };
        foreach (var spec in request.Specs)
            component.ComponentSpecs.Add(NewSpec(spec));

        var roomIds = request.RoomIds.Distinct().ToList();
        if (roomIds.Count > 0)
        {
            var activeRooms = await _uow.Repository<LabRoom>().QueryNoTracking()
                .CountAsync(r => roomIds.Contains(r.RoomId) && r.Status == LabRoomStatuses.Active, ct);
            if (activeRooms != roomIds.Count)
                throw new BadRequestException("Có lab không tồn tại hoặc đã ngừng sử dụng");
        }
        foreach (var roomId in roomIds)
            component.LabRoomComponents.Add(new LabRoomComponent { RoomId = roomId, CreatedAt = now });

        await components.AddAsync(component, ct);

        var attempt = 1;
        while (true)
        {
            try
            {
                await _uow.SaveChangesAsync(ct);
                break;
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                               {
                                                   SqlState: PostgresErrorCodes.UniqueViolation,
                                                   ConstraintName: ComponentCodeUniqueConstraint,
                                               })
            {
                if (attempt == MaxCodeAttempts)
                    throw new ConflictException("Có nhiều linh kiện đang được tạo cùng lúc, vui lòng thử lại");

                attempt++;
                component.ComponentCode = await GenerateComponentCodeAsync(ct);
            }
            catch (DbUpdateException ex) when (IsNameConflict(ex))
            {
                throw new ConflictException(DuplicateNameMessage);
            }
        }

        return await GetComponentByIdAsync(component.ComponentId, ct);
    }

    public async Task<ComponentDetailResponse> UpdateComponentAsync(
        Guid componentId, UpdateComponentRequest request, CancellationToken ct = default)
    {
        var component = await _uow.Repository<Component>().Query()
                            .Include(c => c.ComponentSpecs)
                            .FirstOrDefaultAsync(c => c.ComponentId == componentId, ct)
                        ?? throw new NotFoundException("Không tìm thấy linh kiện");

        if (component.CategoryId != request.CategoryId)
            await EnsureCategoryExistsAsync(request.CategoryId, ct);

        var name = request.ComponentName.Trim();
        await EnsureNameNotTakenAsync(name, componentId, ct);

        var typedCode = request.ShortCode?.Trim().ToUpperInvariant();
        if (!string.IsNullOrEmpty(typedCode) && typedCode != component.ShortCode?.ToUpperInvariant())
        {
            if (await IsShortCodeTakenAsync(typedCode, componentId, ct))
                throw new ConflictException($"Mã viết tắt {typedCode} đã dùng cho linh kiện khác");
            component.ShortCode = typedCode;
        }
        else if (string.IsNullOrEmpty(typedCode) && (component.ComponentName != name || component.ShortCode == null))
        {
            component.ShortCode = await ShortCodeForAsync(null, name, request.CategoryId, componentId, ct);
        }
        component.CategoryId = request.CategoryId;
        component.ComponentName = name;
        component.Manufacturer = string.IsNullOrWhiteSpace(request.Manufacturer) ? null : request.Manufacturer.Trim();
        component.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        var datasheetUrl = string.IsNullOrWhiteSpace(request.DatasheetUrl) ? null : request.DatasheetUrl.Trim();
        string? replacedDatasheetKey = null;
        if (component.DatasheetStorageKey != null && datasheetUrl != component.DatasheetUrl)
        {
            replacedDatasheetKey = component.DatasheetStorageKey;
            component.DatasheetStorageKey = null;
        }
        component.DatasheetUrl = datasheetUrl;
        component.Unit = CleanUnit(request.Unit);
        component.MinStock = request.MinStock;
        component.IsActive = request.IsActive!.Value;
        component.UpdatedAt = DateTime.UtcNow;

        var specs = _uow.Repository<ComponentSpec>();
        foreach (var old in component.ComponentSpecs.ToList())
            specs.Remove(old);
        foreach (var spec in request.Specs!)
            component.ComponentSpecs.Add(NewSpec(spec));

        try
        {
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (IsNameConflict(ex))
        {
            throw new ConflictException(DuplicateNameMessage);
        }

        if (replacedDatasheetKey != null)
            await TryDeleteStoredFileAsync(replacedDatasheetKey);

        return await GetComponentByIdAsync(component.ComponentId, ct);
    }

    public async Task<ComponentDetailResponse> UploadDatasheetAsync(
        Guid componentId, UploadDatasheetRequest request, CancellationToken ct = default)
    {
        var component = await _uow.Repository<Component>().Query()
                            .FirstOrDefaultAsync(c => c.ComponentId == componentId, ct)
                        ?? throw new NotFoundException("Không tìm thấy linh kiện");

        StoredFile stored;
        await using (var content = request.File.OpenReadStream())
        {
            stored = await _fileStorage.UploadPdfAsync(content, request.File.FileName, DatasheetStorageFolder, ct);
        }

        var oldKey = component.DatasheetStorageKey;
        component.DatasheetUrl = stored.Url;
        component.DatasheetStorageKey = stored.Key;
        component.UpdatedAt = DateTime.UtcNow;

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

        return await GetComponentByIdAsync(componentId, ct);
    }

    public async Task DeleteDatasheetAsync(Guid componentId, CancellationToken ct = default)
    {
        var component = await _uow.Repository<Component>().Query()
                            .FirstOrDefaultAsync(c => c.ComponentId == componentId, ct)
                        ?? throw new NotFoundException("Không tìm thấy linh kiện");
        if (component.DatasheetUrl == null)
            throw new NotFoundException("Linh kiện chưa có datasheet");

        var oldKey = component.DatasheetStorageKey;
        component.DatasheetUrl = null;
        component.DatasheetStorageKey = null;
        component.UpdatedAt = DateTime.UtcNow;
        await _uow.SaveChangesAsync(ct);

        if (oldKey != null)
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

    private static string CleanUnit(string? unit)
    {
        if (string.IsNullOrWhiteSpace(unit))
            return DefaultUnit;
        return unit.Trim();
    }

    /// <summary>Next code: LK-0001, LK-0002, ... (highest existing number + 1).</summary>
    private async Task<string> GenerateComponentCodeAsync(CancellationToken ct)
    {
        var existingCodes = await _uow.Repository<Component>().QueryNoTracking()
            .Where(c => c.ComponentCode.StartsWith(ComponentCodePrefix))
            .Select(c => c.ComponentCode)
            .ToListAsync(ct);

        var maxNumber = 0;
        foreach (var code in existingCodes)
        {
            if (int.TryParse(code.Substring(ComponentCodePrefix.Length), out var number) && number > maxNumber)
                maxNumber = number;
        }

        return $"{ComponentCodePrefix}{maxNumber + 1:D4}";
    }

    /// <summary>Component names are unique, case-insensitive; excludeId skips the component being updated.</summary>
    private async Task EnsureNameNotTakenAsync(string name, Guid? excludeId, CancellationToken ct)
    {
        var lowerName = name.ToLower();
        var taken = await _uow.Repository<Component>().QueryNoTracking()
            .AnyAsync(c => c.ComponentId != excludeId && c.ComponentName.ToLower() == lowerName, ct);
        if (taken)
            throw new ConflictException(DuplicateNameMessage);
    }

    /// <summary>Unique index components_name_key on lower(component_name) catches two requests racing past the check above.</summary>
    private static bool IsNameConflict(DbUpdateException ex)
        => ex.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: ComponentNameUniqueConstraint,
        };

    private async Task EnsureCategoryExistsAsync(Guid categoryId, CancellationToken ct)
    {
        if (!await _uow.Repository<ComponentCategory>().QueryNoTracking().AnyAsync(c => c.CategoryId == categoryId, ct))
            throw new NotFoundException("Không tìm thấy danh mục");
    }

    private static ComponentSpec NewSpec(ComponentSpecRequest spec) => new()
    {
        SpecKey = spec.SpecKey.Trim(),
        SpecValue = spec.SpecValue.Trim(),
        Unit = string.IsNullOrWhiteSpace(spec.Unit) ? null : spec.Unit.Trim(),
    };

    /// <summary>The completed receipt entered last for each component; components never received are left out.</summary>
    private async Task<Dictionary<Guid, ComponentLatestReceiptResponse>> GetLatestReceiptsAsync(
        List<Guid> componentIds, CancellationToken ct)
    {
        var lines = await _uow.Repository<StockReceiptItem>().QueryNoTracking()
            .Where(i => componentIds.Contains(i.ComponentId)
                     && i.ReceiptId == i.Component.StockReceiptItems
                            .Where(x => x.Receipt.Status == StockReceiptStatuses.Completed)
                            .OrderByDescending(x => x.Receipt.CreatedAt).ThenByDescending(x => x.ReceiptId)
                            .Select(x => x.ReceiptId)
                            .FirstOrDefault())
            .OrderBy(i => i.Cabinet.CabinetCode).ThenBy(i => i.ReceiptItemId)
            .Select(i => new
            {
                i.ComponentId,
                i.ReceiptId,
                i.Receipt.ReceiptCode,
                i.Receipt.CreatedAt,
                i.Quantity,
                i.UnitPrice,
                i.Cabinet.CabinetCode,
            })
            .ToListAsync(ct);

        return lines
            .GroupBy(l => l.ComponentId)
            .ToDictionary(g => g.Key, g => new ComponentLatestReceiptResponse
            {
                ReceiptId = g.First().ReceiptId,
                ReceiptCode = g.First().ReceiptCode,
                CreatedAt = g.First().CreatedAt,
                Lines = g.Select(l => new ComponentReceiptLineResponse
                {
                    Quantity = l.Quantity,
                    UnitPrice = l.UnitPrice,
                    CabinetCode = l.CabinetCode,
                }).ToList(),
            });
    }
}
