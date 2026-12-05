namespace SmartLab.BLL.DTOs.Borrowing;

public class BorrowRequestSummaryResponse
{
    public Guid BorrowRequestId { get; set; }

    public string RequestCode { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    /// <summary>What the request is for; a supplementary request also carries the team's reason.</summary>
    public string Purpose { get; set; } = string.Empty;

    public Guid RoomId { get; set; }

    public string RoomCode { get; set; } = string.Empty;

    public string RoomName { get; set; } = string.Empty;

    public DateTime RequestDate { get; set; }

    /// <summary>Day the lab asks the student to come and take the components; null until the lab accepts the request.</summary>
    public DateTime? BorrowDate { get; set; }

    public DateTime DueDate { get; set; }

    public string? RejectReason { get; set; }

    /// <summary>The lecturer who approved or rejected the request; null while it waits.</summary>
    public Guid? ReviewedBy { get; set; }

    public string? ReviewedByName { get; set; }

    public DateTime? ReviewedAt { get; set; }

    /// <summary>The lecturer's note when approving; a rejection keeps its reason in RejectReason.</summary>
    public string? ReviewComment { get; set; }
}
