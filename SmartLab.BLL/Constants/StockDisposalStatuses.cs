namespace SmartLab.BLL.Constants;

public static class StockDisposalStatuses
{
    public const string Pending = "Pending";
    public const string Completed = "Completed";
    public const string Rejected = "Rejected";
    public const string Cancelled = "Cancelled";

    public static readonly IReadOnlyList<string> All = new[] { Pending, Completed, Rejected, Cancelled };

    public static string? Normalize(string? status) => StatusLookup.Find(All, status);
}
