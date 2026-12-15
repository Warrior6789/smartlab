namespace SmartLab.BLL.Interfaces.Borrowing;

/// <summary>Daily reminders to borrowers: create a return slip, due tomorrow, overdue, pickup or return appointment tomorrow.</summary>
public interface IBorrowReminderService
{
    /// <summary>
    /// Runs the reminders of today (Vietnam time) once: does nothing before the send hour or when today already ran,
    /// even with several app instances. Returns how many reminders were sent.
    /// </summary>
    Task<int> SendDailyRemindersAsync(CancellationToken ct = default);

    /// <summary>
    /// Marks Borrowing loans past due_date as Overdue and tells open screens about them.
    /// Returns how many were transitioned.
    /// </summary>
    Task<int> AnnounceNewlyOverdueAsync(CancellationToken ct = default);
}
