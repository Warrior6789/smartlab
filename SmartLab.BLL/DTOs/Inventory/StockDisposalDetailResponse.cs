namespace SmartLab.BLL.DTOs.Inventory;

public class StockDisposalDetailResponse : StockDisposalResponse
{
    public List<StockDisposalItemResponse> Items { get; set; } = new();
}
