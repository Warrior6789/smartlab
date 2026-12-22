using SmartLab.BLL.Common;
using SmartLab.BLL.DTOs.Common;
using SmartLab.BLL.DTOs.Inventory;

namespace SmartLab.BLL.Interfaces.Inventory;

public interface IStockDisposalService
{
    Task<PagedResult<StockDisposalResponse>> GetDisposalsAsync(
        StockDisposalQueryParams query, PageParams paging, CancellationToken ct = default);

    Task<StockDisposalDetailResponse> GetDisposalByIdAsync(Guid disposalId, CancellationToken ct = default);

    Task<StockDisposalDetailResponse> CreateDisposalAsync(CreateStockDisposalRequest request, CancellationToken ct = default);

    Task<StockDisposalDetailResponse> ApproveDisposalAsync(
        Guid disposalId, ReviewStockDisposalRequest request, CancellationToken ct = default);

    Task<StockDisposalDetailResponse> RejectDisposalAsync(
        Guid disposalId, ReviewStockDisposalRequest request, CancellationToken ct = default);

    Task<StockDisposalDetailResponse> CancelDisposalAsync(
        Guid disposalId, ReviewStockDisposalRequest request, CancellationToken ct = default);

    Task<ExportFileResponse> ExportDisposalAsync(Guid disposalId, CancellationToken ct = default);

    Task<int> GetLostDisposalWaitDaysAsync(CancellationToken ct = default);
}
