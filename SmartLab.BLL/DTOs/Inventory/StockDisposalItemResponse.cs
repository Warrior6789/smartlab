namespace SmartLab.BLL.DTOs.Inventory;

public class StockDisposalItemResponse
{
    public Guid DisposalItemId { get; set; }
    public Guid ComponentId { get; set; }
    public string ComponentCode { get; set; } = null!;
    public string ComponentName { get; set; } = null!;
    public string TrackingType { get; set; } = null!;
    public Guid CabinetId { get; set; }
    public string CabinetCode { get; set; } = null!;
    public Guid? ItemId { get; set; }
    public string? ItemCode { get; set; }
    public string? SerialNumber { get; set; }
    public int Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? LineTotal => UnitPrice.HasValue ? UnitPrice.Value * Quantity : null;
    public string? Note { get; set; }

    /// <summary>Borrow request linked via an IssueReport for this unit, when disposed after a loan loss/damage.</summary>
    public Guid? BorrowRequestId { get; set; }
    public string? BorrowRequestCode { get; set; }
    public string? BorrowerName { get; set; }
    public string? BorrowerCode { get; set; }
}
