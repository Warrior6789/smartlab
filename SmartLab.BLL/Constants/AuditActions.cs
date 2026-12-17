namespace SmartLab.BLL.Constants;

/// <summary>Values of audit_logs.action.</summary>
public static class AuditActions
{
    public const string Login = "LOGIN";
    public const string ChangePassword = "CHANGE_PASSWORD";
    public const string CreateUser = "CREATE_USER";
    public const string UpdateUser = "UPDATE_USER";
    public const string AssignRoles = "ASSIGN_ROLES";
    public const string ResetPassword = "RESET_PASSWORD";
    public const string ActivateUser = "ACTIVATE_USER";
    public const string AddPermission = "ADD_PERMISSION";
    public const string RemovePermission = "REMOVE_PERMISSION";
    public const string UpdateSetting = "UPDATE_SETTING";

    public const string CreateSemester = "CREATE_SEMESTER";
    public const string UpdateSemester = "UPDATE_SEMESTER";
    public const string CreateClass = "CREATE_CLASS";
    public const string UpdateClass = "UPDATE_CLASS";
    public const string ImportRoster = "IMPORT_ROSTER";
    public const string ApproveProject = "APPROVE_PROJECT";
    public const string RejectProject = "REJECT_PROJECT";
    public const string ApproveFinal = "APPROVE_FINAL";
    public const string RejectFinal = "REJECT_FINAL";

    public const string LabAcceptBorrow = "LAB_ACCEPT_BORROW";
    public const string IssueBorrow = "ISSUE_BORROW";
    public const string ReturnBorrow = "RETURN_BORROW";
    public const string CloseBorrowLost = "CLOSE_BORROW_LOST";
    public const string CancelBorrow = "CANCEL_BORROW";

    public const string CreateStockReceipt = "CREATE_STOCK_RECEIPT";
    public const string CancelStockReceipt = "CANCEL_STOCK_RECEIPT";
    public const string CreateStockDisposal = "CREATE_STOCK_DISPOSAL";
    public const string ApproveStockDisposal = "APPROVE_STOCK_DISPOSAL";
    public const string RejectStockDisposal = "REJECT_STOCK_DISPOSAL";
    public const string SubmitAudit = "SUBMIT_AUDIT";
    public const string ApproveAudit = "APPROVE_AUDIT";
    public const string RecountAudit = "RECOUNT_AUDIT";
    public const string ConfirmIssueReport = "CONFIRM_ISSUE_REPORT";
    public const string RejectIssueReport = "REJECT_ISSUE_REPORT";
}
