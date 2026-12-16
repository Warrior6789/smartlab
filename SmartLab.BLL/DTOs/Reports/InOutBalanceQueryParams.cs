namespace SmartLab.BLL.DTOs.Reports;

public class InOutBalanceQueryParams
{
    public Guid? RoomId { get; set; }
    public Guid? CategoryId { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
    public string? Search { get; set; }
    public bool OnlyWithActivity { get; set; }
}
