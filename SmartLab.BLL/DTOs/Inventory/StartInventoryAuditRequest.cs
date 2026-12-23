namespace SmartLab.BLL.DTOs.Inventory;

public class StartInventoryAuditRequest
{
    public Guid? RoomId { get; set; }
    public string? TrackingType { get; set; }
    public Guid? CategoryId { get; set; }
    public Guid? CabinetId { get; set; }
    public string? Note { get; set; }
}
