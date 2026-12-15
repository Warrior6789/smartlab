namespace SmartLab.BLL.DTOs.Inventory;

public class CreateStockDisposalItemRequest
{
    public Guid ComponentId { get; set; }
    public Guid CabinetId { get; set; }
    public Guid? ItemId { get; set; }
    public int Quantity { get; set; } = 1;
    public string? Note { get; set; }
}
