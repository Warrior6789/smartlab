namespace SmartLab.BLL.DTOs.Academic;

/// <summary>Borrow request window, return due date, and supplementary quota for a project.</summary>
public class BorrowDeadlineResponse
{
    /// <summary>Start (00:00 Vietnam time) of the last day to return.</summary>
    public DateTime DueDate { get; set; }

    /// <summary>Start (00:00 Vietnam time) of the last day new or supplementary borrow requests can be submitted.</summary>
    public DateTime BorrowCloseDate { get; set; }

    public string SemesterCode { get; set; } = string.Empty;

    /// <summary>Days from today to the last day to return; negative once it has passed.</summary>
    public int DaysLeft { get; set; }

    /// <summary>Days from today to the borrow submission cutoff; negative once it has passed.</summary>
    public int DaysLeftToBorrow { get; set; }

    public int CutoffDaysBeforeDue { get; set; }

    public bool CanBorrow { get; set; }

    /// <summary>When supplementary borrowing opened for this project (when the project was approved).</summary>
    public DateTime? SupplementaryOpenDate { get; set; }

    /// <summary>Distinct supplementary submissions already used (excluding rejected/cancelled).</summary>
    public int SupplementaryUsedCount { get; set; }

    public int SupplementaryMaxTimes { get; set; }

    public int SupplementaryRemainingCount { get; set; }

    public bool CanSupplementaryBorrow { get; set; }
}
