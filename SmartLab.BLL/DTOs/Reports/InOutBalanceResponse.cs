using SmartLab.BLL.Common;

namespace SmartLab.BLL.DTOs.Reports;

public class InOutBalanceReportResponse
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public int TotalOpeningQty { get; set; }
    public int TotalInQty { get; set; }
    public int TotalOutQty { get; set; }
    public int TotalClosingQty { get; set; }
    public decimal? TotalClosingValue { get; set; }
    public PagedResult<InOutBalanceRowResponse> Items { get; set; } = new();
}

public class InOutBalanceRowResponse
{
    public Guid ComponentId { get; set; }
    public string ComponentCode { get; set; } = null!;
    public string ComponentName { get; set; } = null!;
    public string? CategoryName { get; set; }
    public string Unit { get; set; } = null!;
    public string TrackingType { get; set; } = null!;
    public int OpeningQty { get; set; }
    public int InQty { get; set; }
    public int OutQty { get; set; }
    public int ClosingQty { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? ClosingValue { get; set; }
}
