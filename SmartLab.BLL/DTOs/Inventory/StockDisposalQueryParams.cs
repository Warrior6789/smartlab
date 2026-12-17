namespace SmartLab.BLL.DTOs.Inventory;

public class StockDisposalQueryParams
{
    public Guid? RoomId { get; set; }
    public string? Status { get; set; }
    public string? Search { get; set; }
}
