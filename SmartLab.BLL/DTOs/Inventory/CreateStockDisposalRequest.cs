namespace SmartLab.BLL.DTOs.Inventory;

public class CreateStockDisposalRequest
{
    public Guid RoomId { get; set; }
    public string Reason { get; set; } = null!;
    public string? Note { get; set; }
    public List<CreateStockDisposalItemRequest> Items { get; set; } = new();
}
