using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartLab.BLL.Common;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.External.CurrentUser;
using SmartLab.BLL.Interfaces.Inventory;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Inventory;

public class CabinetService : ICabinetService
{
    private readonly IUnitOfWork _uow;
    private readonly ICurrentUserService _currentUser;

    public CabinetService(IUnitOfWork uow, ICurrentUserService currentUser)
    {
        _uow = uow;
        _currentUser = currentUser;
    }

    private bool IsScopedToOwnLabs =>
        _currentUser.IsInRole(RoleNames.LabStaff)
        && !_currentUser.IsInRole(RoleNames.Admin)
        && !_currentUser.IsInRole(RoleNames.InventoryManager);

    public Task<PagedResult<CabinetResponse>> GetCabinetsAsync(
        CabinetQueryParams query, PageParams paging, CancellationToken ct = default)
    {
        var cabinets = _uow.Repository<StorageCabinet>().QueryNoTracking();

        if (IsScopedToOwnLabs)
        {
            var userId = _currentUser.UserId ?? throw new UnauthorizedException();
            cabinets = cabinets.Where(c => c.Room.LabRoomStaffs.Any(s => s.UserId == userId));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var keyword = query.Search.Trim().ToLower();
            cabinets = cabinets.Where(c => c.CabinetCode.ToLower().Contains(keyword)
                                        || c.CabinetName.ToLower().Contains(keyword));
        }

        if (query.RoomId.HasValue)
            cabinets = cabinets.Where(c => c.RoomId == query.RoomId.Value);

        var status = CabinetStatuses.Normalize(query.Status);
        if (status != null)
            cabinets = cabinets.Where(c => c.Status == status);

        var result = ToResponses(cabinets
            .OrderBy(c => EF.Functions.Collate(c.Room.RoomCode, DbCollations.Vietnamese))
            .ThenBy(c => EF.Functions.Collate(c.CabinetCode, DbCollations.Vietnamese))
            .ThenBy(c => c.CabinetId));

        return PagedResult<CabinetResponse>.CreateAsync(result, paging, ct);
    }

    public async Task<CabinetDetailResponse> GetCabinetByIdAsync(Guid cabinetId, CancellationToken ct = default)
    {
        var cabinet = await _uow.Repository<StorageCabinet>().QueryNoTracking()
                          .Where(c => c.CabinetId == cabinetId)
                          .Select(c => new CabinetDetailResponse
                          {
                              CabinetId = c.CabinetId,
                              CabinetCode = c.CabinetCode,
                              CabinetName = c.CabinetName,
                              RoomId = c.RoomId,
                              RoomCode = c.Room.RoomCode,
                              RoomName = c.Room.RoomName,
                              Location = c.Location,
                              Status = c.Status,
                              TrackingType = c.TrackingType,
                              UnitCount = c.ComponentItems.Count(i => i.Status != ComponentItemStatuses.Lost
                                                                      && i.Status != ComponentItemStatuses.Retired),
                              ConsumableQuantity = c.ConsumableStocks.Sum(st => st.Quantity),
                          })
                          .FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Không tìm thấy tủ");

        if (IsScopedToOwnLabs)
        {
            var userId = _currentUser.UserId ?? throw new UnauthorizedException();
            var assigned = await _uow.Repository<LabRoomStaff>().QueryNoTracking()
                .AnyAsync(s => s.RoomId == cabinet.RoomId && s.UserId == userId, ct);
            if (!assigned)
                throw new ForbiddenException("Bạn không có quyền xem tủ của phòng lab khác");
        }

        var itemContents = await _uow.Repository<ComponentItem>().QueryNoTracking()
            .Where(i => i.CabinetId == cabinetId
                        && i.Status != ComponentItemStatuses.Lost
                        && i.Status != ComponentItemStatuses.Retired)
            .GroupBy(i => new
            {
                i.ComponentId,
                Code = i.Component.ShortCode ?? i.Component.ComponentCode,
                i.Component.ComponentName,
                i.Component.TrackingType,
            })
            .Select(g => new CabinetContentResponse
            {
                ComponentId = g.Key.ComponentId,
                ComponentCode = g.Key.Code,
                ComponentName = g.Key.ComponentName,
                TrackingType = g.Key.TrackingType,
                TotalQuantity = g.Count(),
                AvailableQuantity = g.Count(i => i.Status == ComponentItemStatuses.Available),
            })
            .ToListAsync(ct);

        var consumableContents = await _uow.Repository<ConsumableStock>().QueryNoTracking()
            .Where(st => st.CabinetId == cabinetId && st.Quantity > 0)
            .Select(st => new CabinetContentResponse
            {
                ComponentId = st.ComponentId,
                ComponentCode = st.Component.ShortCode ?? st.Component.ComponentCode,
                ComponentName = st.Component.ComponentName,
                TrackingType = st.Component.TrackingType,
                TotalQuantity = st.Quantity,
                AvailableQuantity = st.Quantity,
            })
            .ToListAsync(ct);

        cabinet.Contents = itemContents.Concat(consumableContents)
            .OrderBy(x => x.ComponentCode)
            .ToList();

        return cabinet;
    }

    public async Task<CabinetResponse> CreateCabinetAsync(CreateCabinetRequest request, CancellationToken ct = default)
    {
        var roomCode = await _uow.Repository<LabRoom>().QueryNoTracking()
                           .Where(r => r.RoomId == request.RoomId && r.Status == LabRoomStatuses.Active)
                           .Select(r => r.RoomCode)
                           .FirstOrDefaultAsync(ct)
                       ?? throw new BadRequestException("Phòng lab không tồn tại hoặc đã ngừng sử dụng");

        var cabinets = _uow.Repository<StorageCabinet>();
        var cabinet = new StorageCabinet
        {
            CabinetCode = await GenerateCabinetCodeAsync(roomCode, ct),
            CabinetName = request.CabinetName.Trim(),
            RoomId = request.RoomId,
            Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim(),
            TrackingType = request.TrackingType,
            Status = CabinetStatuses.Active,
        };

        try
        {
            await cabinets.AddAsync(cabinet, ct);
            await _uow.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Có tủ khác vừa được tạo trong phòng này, vui lòng thử lại");
        }

        return await ToResponses(cabinets.QueryNoTracking().Where(c => c.CabinetId == cabinet.CabinetId)).FirstAsync(ct);
    }

    public async Task<CabinetResponse> UpdateCabinetAsync(Guid cabinetId, UpdateCabinetRequest request, CancellationToken ct = default)
    {
        var cabinets = _uow.Repository<StorageCabinet>();
        var cabinet = await cabinets.Query().FirstOrDefaultAsync(c => c.CabinetId == cabinetId, ct)
                      ?? throw new NotFoundException("Không tìm thấy tủ");

        if (request.RoomId != cabinet.RoomId || (request.Status == CabinetStatuses.Active && cabinet.Status != CabinetStatuses.Active))
            await EnsureActiveRoomAsync(request.RoomId, ct);

        if (request.Status == CabinetStatuses.Inactive && cabinet.Status != CabinetStatuses.Inactive
            && await _uow.Repository<ComponentItem>().QueryNoTracking().AnyAsync(i => i.CabinetId == cabinetId
                   && i.Status != ComponentItemStatuses.Lost && i.Status != ComponentItemStatuses.Retired, ct))
            throw new ConflictException("Tủ còn linh kiện, hãy chuyển linh kiện sang tủ khác trước khi ngừng sử dụng");

        if (request.Status == CabinetStatuses.Inactive && cabinet.Status != CabinetStatuses.Inactive
            && await _uow.Repository<ConsumableStock>().QueryNoTracking().AnyAsync(st => st.CabinetId == cabinetId && st.Quantity > 0, ct))
            throw new ConflictException("Tủ còn linh kiện tiêu hao, hãy chuyển sang tủ khác trước khi ngừng sử dụng");

        if (request.TrackingType != null && request.TrackingType != cabinet.TrackingType)
            await CabinetRules.EnsureHoldsOnlyAsync(_uow, cabinetId, request.TrackingType, ct);

        if (request.RoomId != cabinet.RoomId && await HoldsGoodsAsync(cabinetId, ct))
            throw new ConflictException("Tủ còn linh kiện (kể cả đang mượn hoặc báo mất) nên không chuyển sang lab khác được");

        cabinet.CabinetName = request.CabinetName.Trim();
        cabinet.RoomId = request.RoomId;
        cabinet.Location = string.IsNullOrWhiteSpace(request.Location) ? null : request.Location.Trim();
        cabinet.Status = request.Status;
        if (request.TrackingType != null)
            cabinet.TrackingType = request.TrackingType;

        await _uow.SaveChangesAsync(ct);

        return await ToResponses(cabinets.QueryNoTracking().Where(c => c.CabinetId == cabinetId)).FirstAsync(ct);
    }

    /// <summary>
    /// Goods that belong to the cabinet: units that are in it or will come back to it (borrowed, or lost and found again),
    /// and CONSUMABLE stock. Moving such a cabinet to another lab would move the goods between labs.
    /// </summary>
    private async Task<bool> HoldsGoodsAsync(Guid cabinetId, CancellationToken ct)
    {
        if (await _uow.Repository<ComponentItem>().QueryNoTracking()
                .AnyAsync(i => i.CabinetId == cabinetId && i.Status != ComponentItemStatuses.Retired, ct))
            return true;

        return await _uow.Repository<ConsumableStock>().QueryNoTracking()
            .AnyAsync(st => st.CabinetId == cabinetId && st.Quantity > 0, ct);
    }

    /// <summary>
    /// Next code for the room: &lt;room code&gt;-T01, -T02, ... (highest existing number + 1).
    /// Matches by code prefix, not by RoomId, so a cabinet later moved to another room still keeps its number taken.
    /// </summary>
    private async Task<string> GenerateCabinetCodeAsync(string roomCode, CancellationToken ct)
    {
        var prefix = $"{roomCode}-T";
        var existingCodes = await _uow.Repository<StorageCabinet>().QueryNoTracking()
            .Where(c => c.CabinetCode.StartsWith(prefix))
            .Select(c => c.CabinetCode)
            .ToListAsync(ct);

        var maxNumber = 0;
        foreach (var code in existingCodes)
        {
            if (int.TryParse(code.Substring(prefix.Length), out var number) && number > maxNumber)
                maxNumber = number;
        }

        return $"{prefix}{maxNumber + 1:D2}";
    }

    private async Task EnsureActiveRoomAsync(Guid roomId, CancellationToken ct)
    {
        if (!await _uow.Repository<LabRoom>().QueryNoTracking()
                .AnyAsync(r => r.RoomId == roomId && r.Status == LabRoomStatuses.Active, ct))
            throw new BadRequestException("Phòng lab không tồn tại hoặc đã ngừng sử dụng");
    }

    private static IQueryable<CabinetResponse> ToResponses(IQueryable<StorageCabinet> cabinets) =>
        cabinets.Select(c => new CabinetResponse
        {
            CabinetId = c.CabinetId,
            CabinetCode = c.CabinetCode,
            CabinetName = c.CabinetName,
            RoomId = c.RoomId,
            RoomCode = c.Room.RoomCode,
            RoomName = c.Room.RoomName,
            Location = c.Location,
            Status = c.Status,
            TrackingType = c.TrackingType,
            UnitCount = c.ComponentItems.Count(i => i.Status != ComponentItemStatuses.Lost
                                                    && i.Status != ComponentItemStatuses.Retired),
            ConsumableQuantity = c.ConsumableStocks.Sum(st => st.Quantity),
        });
}
