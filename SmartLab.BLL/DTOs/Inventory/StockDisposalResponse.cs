namespace SmartLab.BLL.DTOs.Inventory;

public class StockDisposalResponse
{
    public Guid DisposalId { get; set; }
    public string DisposalCode { get; set; } = null!;
    public Guid RoomId { get; set; }
    public string RoomCode { get; set; } = null!;
    public string RoomName { get; set; } = null!;
    public string Reason { get; set; } = null!;
    public string? Note { get; set; }
    public string Status { get; set; } = null!;
    public Guid CreatedBy { get; set; }
    public string CreatedByName { get; set; } = null!;
    public DateTime CreatedAt { get; set; }
    public Guid? ReviewedBy { get; set; }
    public string? ReviewedByName { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
    public int ItemCount { get; set; }
    public int TotalQuantity { get; set; }
    public decimal? TotalValue { get; set; }
    public string? ComponentSummary { get; set; }
}
