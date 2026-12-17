namespace SmartLab.BLL.DTOs.Borrowing;

public class BorrowRequestDetailResponse : BorrowRequestResponse
{
    public string? StudentCode { get; set; }

    public string Purpose { get; set; } = string.Empty;

    /// <summary>Why the lecturer rejected, or why staff cancelled the request.</summary>
    public string? RejectReason { get; set; }

    public List<BorrowItemResponse> Items { get; set; } = new();

    public List<HandoverPhotoResponse> Photos { get; set; } = new();

    /// <summary>The lecturer who approved or rejected the request; null while it waits.</summary>
    public Guid? ReviewedBy { get; set; }

    public string? ReviewedByName { get; set; }

    public DateTime? ReviewedAt { get; set; }

    /// <summary>The lecturer's note when approving; a rejection keeps its reason in RejectReason.</summary>
    public string? ReviewComment { get; set; }

    /// <summary>Newest first.</summary>
    public List<ReturnSlipSummaryResponse> ReturnSlips { get; set; } = new();

    /// <summary>The caller sent the request or leads its team, and the request is being borrowed.</summary>
    public bool CanCreateReturnSlip { get; set; }
}
