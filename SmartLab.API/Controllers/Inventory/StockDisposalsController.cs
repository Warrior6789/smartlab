using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartLab.API.Filters;
using SmartLab.BLL.Common;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Inventory;
using SmartLab.BLL.Interfaces.Inventory;

namespace SmartLab.API.Controllers.Inventory;

[ApiController]
[BroadcastChange(RealtimeEntities.Inventory)]
[Route("api/stock-disposals")]
[Produces("application/json")]
[Authorize(Policy = PermissionCodes.InventoryAuditApprove)]
public class StockDisposalsController : ControllerBase
{
    private readonly IStockDisposalService _stockDisposalService;

    public StockDisposalsController(IStockDisposalService stockDisposalService)
    {
        _stockDisposalService = stockDisposalService;
    }

    /// <summary>Số ngày chờ tìm kiếm trước khi được lập phiếu xuất hủy hàng thất lạc.</summary>
    [HttpGet("lost-wait-days")]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetLostWaitDays(CancellationToken ct)
    {
        var waitDays = await _stockDisposalService.GetLostDisposalWaitDaysAsync(ct);
        return Ok(ApiResponse<object>.Ok(new { waitDays }));
    }

    /// <summary>Danh sách phiếu xuất hủy / thanh lý (phân trang, lọc theo phòng, trạng thái, từ khóa).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(ApiResponse<PagedResult<StockDisposalResponse>>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetDisposals(
        [FromQuery] StockDisposalQueryParams query, [FromQuery] PageParams paging, CancellationToken ct)
    {
        var result = await _stockDisposalService.GetDisposalsAsync(query, paging, ct);
        return Ok(ApiResponse<PagedResult<StockDisposalResponse>>.Ok(result));
    }

    /// <summary>Chi tiết phiếu xuất hủy.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApiResponse<StockDisposalDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetDisposal(Guid id, CancellationToken ct)
    {
        var disposal = await _stockDisposalService.GetDisposalByIdAsync(id, ct);
        return Ok(ApiResponse<StockDisposalDetailResponse>.Ok(disposal));
    }

    /// <summary>Lập phiếu xuất hủy / đề xuất thanh lý hàng hư hỏng, quá hạn sử dụng (trạng thái Pending, chưa trừ kho).</summary>
    [HttpPost]
    [ProducesResponseType(typeof(ApiResponse<StockDisposalDetailResponse>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateDisposal([FromBody] CreateStockDisposalRequest request, CancellationToken ct)
    {
        var disposal = await _stockDisposalService.CreateDisposalAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, ApiResponse<StockDisposalDetailResponse>.Ok(disposal, "Tạo phiếu xuất hủy thành công"));
    }

    /// <summary>Quản lý kho / Admin duyệt phiếu xuất hủy (Pending → Completed): trừ tồn kho và ghi sổ kho Retire.</summary>
    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = PermissionCodes.InventoryAuditApprove)]
    [ProducesResponseType(typeof(ApiResponse<StockDisposalDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ApproveDisposal(Guid id, [FromBody] ReviewStockDisposalRequest request, CancellationToken ct)
    {
        var disposal = await _stockDisposalService.ApproveDisposalAsync(id, request, ct);
        return Ok(ApiResponse<StockDisposalDetailResponse>.Ok(disposal, "Đã duyệt phiếu xuất hủy"));
    }

    /// <summary>Quản lý kho / Admin từ chối phiếu xuất hủy (Pending → Rejected), bắt buộc ghi lý do.</summary>
    [HttpPost("{id:guid}/reject")]
    [Authorize(Policy = PermissionCodes.InventoryAuditApprove)]
    [ProducesResponseType(typeof(ApiResponse<StockDisposalDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RejectDisposal(Guid id, [FromBody] ReviewStockDisposalRequest request, CancellationToken ct)
    {
        var disposal = await _stockDisposalService.RejectDisposalAsync(id, request, ct);
        return Ok(ApiResponse<StockDisposalDetailResponse>.Ok(disposal, "Đã từ chối phiếu xuất hủy"));
    }

    /// <summary>Hủy phiếu xuất hủy (Completed/Pending → Cancelled) và hoàn trả tồn kho / trạng thái thiết bị.</summary>
    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(ApiResponse<StockDisposalDetailResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CancelDisposal(Guid id, [FromBody] ReviewStockDisposalRequest request, CancellationToken ct)
    {
        var disposal = await _stockDisposalService.CancelDisposalAsync(id, request, ct);
        return Ok(ApiResponse<StockDisposalDetailResponse>.Ok(disposal, "Đã hủy phiếu xuất hủy và hoàn lại tồn kho"));
    }

    /// <summary>Xuất biên bản xuất hủy / thanh lý ra Excel (.xlsx).</summary>
    [HttpGet("{id:guid}/export")]
    [Produces("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")]
    public async Task<IActionResult> ExportDisposal(Guid id, CancellationToken ct)
    {
        var file = await _stockDisposalService.ExportDisposalAsync(id, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }
}
