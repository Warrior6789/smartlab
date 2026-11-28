namespace SmartLab.BLL.Constants;

/// <summary>Values of notifications.ref_type: what ref_id points to, so FE knows which screen to open.</summary>
public static class NotificationRefTypes
{
    public const string BorrowRequest = "BorrowRequest";
    public const string BorrowApproval = "BorrowApproval";
    public const string BorrowExtension = "BorrowExtension";
    public const string Project = "Project";

    /// <summary>A return slip (ref_id is the slip id): opens the slip page.</summary>
    public const string ReturnSlip = "ReturnSlip";

    /// <summary>A project's final submission (ref_id is the project id): opens the final review screen.</summary>
    public const string FinalSubmission = "FinalSubmission";
    public const string Team = "Team";

    /// <summary>A class, e.g. its team formation deadline.</summary>
    public const string Class = "Class";

    /// <summary>An inventory count of one cabinet.</summary>
    public const string InventoryAudit = "InventoryAudit";
}
