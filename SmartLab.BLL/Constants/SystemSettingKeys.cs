namespace SmartLab.BLL.Constants;

/// <summary>Keys of system_settings rows.</summary>
public static class SystemSettingKeys
{
    /// <summary>Components come back this many days before the semester ends (0 or more; 7 when missing).</summary>
    public const string BorrowDaysBeforeSemesterEnd = "BORROW_DAYS_BEFORE_SEMESTER_END";

    /// <summary>New and supplementary borrow requests stop this many days before due_date (0 or more; 3 when missing).</summary>
    public const string BorrowCutoffDaysBeforeDue = "BORROW_CUTOFF_DAYS_BEFORE_DUE";

    /// <summary>Maximum supplementary borrow submissions per project, excluding rejected/cancelled (0 or more; 3 when missing).</summary>
    public const string SupplementaryBorrowMaxTimes = "SUPPLEMENTARY_BORROW_MAX_TIMES";

    /// <summary>Vietnam date (yyyy-MM-dd) of the last daily due / overdue reminder run, so each day runs only once.</summary>
    public const string BorrowReminderLastRun = "BORROW_REMINDER_LAST_RUN";

    /// <summary>Vietnam hour (0-23) from which the daily due / overdue reminders are sent.</summary>
    public const string BorrowReminderHour = "BORROW_REMINDER_HOUR";

    /// <summary>Days overdue after which assigned lab staff are alerted to contact the borrower (3 when missing).</summary>
    public const string BorrowOverdueStaffAlertDays = "BORROW_OVERDUE_STAFF_ALERT_DAYS";

    /// <summary>Days overdue after which the class lecturer is alerted to follow up with the borrower (7 when missing).</summary>
    public const string BorrowOverdueLecturerAlertDays = "BORROW_OVERDUE_LECTURER_ALERT_DAYS";

    /// <summary>Highest max_students a class can have (1 to ClassRules.AbsoluteMaxStudents; 35 when missing).</summary>
    public const string ClassMaxStudentsLimit = "CLASS_MAX_STUDENTS_LIMIT";

    /// <summary>max_students of a new class when the request leaves it empty (1 to the limit; 30 when missing).</summary>
    public const string ClassDefaultMaxStudents = "CLASS_DEFAULT_MAX_STUDENTS";

    /// <summary>Days a Lost item must wait before a stock disposal can be created (0 or more; 7 when missing).</summary>
    public const string LostDisposalWaitDays = "LOST_DISPOSAL_WAIT_DAYS";

    /// <summary>Minimum inventory audit line accuracy percentage to pass annual evaluation (1-100; 95 when missing).</summary>
    public const string AuditTargetAccuracyPct = "AUDIT_TARGET_ACCURACY_PCT";

    /// <summary>Maximum allowed absolute discrepancy value percentage of audited value (0-100; 2 when missing).</summary>
    public const string AuditMaxDiscrepancyValuePct = "AUDIT_MAX_DISCREPANCY_VALUE_PCT";

    /// <summary>Maximum allowed annual net loss percentage of stock value (0-100; 1 when missing).</summary>
    public const string AuditMaxLossRatePct = "AUDIT_MAX_LOSS_RATE_PCT";

    /// <summary>Planned number of inventory audit rounds per year (1-50; 4 when missing).</summary>
    public const string AuditPlannedPerYear = "AUDIT_PLANNED_PER_YEAR";
}
