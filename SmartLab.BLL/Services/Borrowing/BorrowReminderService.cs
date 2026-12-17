using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SmartLab.BLL.Constants;
using SmartLab.BLL.Interfaces.Borrowing;
using SmartLab.BLL.Interfaces.Notifications;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Borrowing;

/// <summary>
/// Every day from the hour in system_settings BORROW_REMINDER_HOUR (Vietnam time): "create a return slip" 7 and 3 days
/// before the due date while some component is on no open return slip, "due tomorrow" to borrowers whose due date is
/// tomorrow, "overdue" on the 1st, 3rd and 7th day after the due date, then every 7 days, while components are still out;
/// "come tomorrow" for Ready requests the lab asked to pick up tomorrow; and "bring it tomorrow" for approved return slips
/// whose appointment is tomorrow. The run of a day is claimed in
/// system_settings (BORROW_REMINDER_LAST_RUN) so a restart or a second instance never sends it twice.
/// </summary>
public class BorrowReminderService : IBorrowReminderService
{
    private const int DefaultOverdueStaffAlertDays = 3;
    private const int DefaultOverdueLecturerAlertDays = 7;
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);
    private static readonly int[] ReturnSlipReminderDays = { 7, 3 };
    private static readonly string[] BorrowedStatuses = { BorrowRequestStatuses.Borrowing, BorrowRequestStatuses.Overdue };

    private readonly IUnitOfWork _uow;
    private readonly IBorrowNotifier _notifier;
    private readonly IChangeBroadcaster _changes;
    private readonly ILogger<BorrowReminderService> _logger;

    public BorrowReminderService(
        IUnitOfWork uow, IBorrowNotifier notifier, IChangeBroadcaster changes, ILogger<BorrowReminderService> logger)
    {
        _uow = uow;
        _notifier = notifier;
        _changes = changes;
        _logger = logger;
    }

    public async Task<int> AnnounceNewlyOverdueAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var overdueBefore = now.AddDays(-1);

        var ids = await _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.Status == BorrowRequestStatuses.Borrowing && r.DueDate < overdueBefore)
            .Select(r => r.BorrowRequestId)
            .ToListAsync(ct);

        if (ids.Count == 0)
            return 0;

        await _uow.Repository<BorrowRequest>().Query()
            .Where(r => ids.Contains(r.BorrowRequestId) && r.Status == BorrowRequestStatuses.Borrowing)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Status, BorrowRequestStatuses.Overdue), ct);

        foreach (var id in ids)
            await _changes.BorrowRequestChangedAsync(id);

        return ids.Count;
    }

    public async Task<int> SendDailyRemindersAsync(CancellationToken ct = default)
    {
        var sendHour = await SystemSettingValues.GetIntAsync(_uow, SystemSettingKeys.BorrowReminderHour, ct);
        if (sendHour == null || sendHour < 0 || sendHour > 23)
        {
            _logger.LogWarning("Borrow reminders skipped: system_settings {Key} must be an hour from 0 to 23",
                SystemSettingKeys.BorrowReminderHour);
            return 0;
        }

        var nowVietnam = DateTime.UtcNow.Add(VietnamUtcOffset);
        if (nowVietnam.Hour < sendHour)
            return 0;

        var today = nowVietnam.Date;
        if (!await ClaimTodayAsync(today, ct))
            return 0;

        var staffAlertDays = await GetPositiveIntSettingAsync(
            SystemSettingKeys.BorrowOverdueStaffAlertDays, DefaultOverdueStaffAlertDays, ct);
        var lecturerAlertDays = await GetPositiveIntSettingAsync(
            SystemSettingKeys.BorrowOverdueLecturerAlertDays, DefaultOverdueLecturerAlertDays, ct);

        var dueBefore = DateTime.SpecifyKind(today.AddDays(ReturnSlipReminderDays.Max() + 1) - VietnamUtcOffset, DateTimeKind.Utc);
        var requests = await _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => BorrowedStatuses.Contains(r.Status) && r.DueDate < dueBefore)
            .OrderBy(r => r.DueDate)
            .Select(r => new { r.BorrowRequestId, r.DueDate })
            .ToListAsync(ct);

        var sent = 0;
        foreach (var request in requests)
        {
            var dueDay = request.DueDate.Add(VietnamUtcOffset).Date;
            var daysOverdue = (today - dueDay).Days;

            if (ReturnSlipReminderDays.Contains(-daysOverdue))
            {
                if (await _notifier.ReturnSlipNeededAsync(request.BorrowRequestId, -daysOverdue, ct))
                    sent++;
            }
            else if (daysOverdue == -1)
            {
                await _notifier.DueSoonAsync(request.BorrowRequestId, ct);
                sent++;
            }
            else if (daysOverdue == 0)
            {
                await _notifier.DueTodayAsync(request.BorrowRequestId, ct);
                sent++;
            }
            else
            {
                if (IsOverdueReminderDay(daysOverdue))
                {
                    await _notifier.OverdueAsync(request.BorrowRequestId, daysOverdue, ct);
                    sent++;
                }

                if (IsEscalationDay(daysOverdue, staffAlertDays))
                {
                    await _notifier.OverdueStaffAlertAsync(request.BorrowRequestId, daysOverdue, ct);
                    sent++;
                }

                if (IsEscalationDay(daysOverdue, lecturerAlertDays))
                {
                    await _notifier.OverdueLecturerAlertAsync(request.BorrowRequestId, daysOverdue, ct);
                    sent++;
                }
            }
        }

        sent += await RemindPickupsAsync(today.AddDays(1), ct);
        sent += await RemindAppointmentsAsync(today.AddDays(1), ct);

        _logger.LogInformation("Borrow reminders for {Day:yyyy-MM-dd}: {Count} sent", today, sent);
        return sent;
    }

    /// <summary>Ready requests to be picked up on the given Vietnam day.</summary>
    private async Task<int> RemindPickupsAsync(DateTime vietnamDay, CancellationToken ct)
    {
        var from = DateTime.SpecifyKind(vietnamDay - VietnamUtcOffset, DateTimeKind.Utc);
        var to = from.AddDays(1);
        var ids = await _uow.Repository<BorrowRequest>().QueryNoTracking()
            .Where(r => r.Status == BorrowRequestStatuses.Ready && r.BorrowDate >= from && r.BorrowDate < to)
            .OrderBy(r => r.RequestCode)
            .Select(r => r.BorrowRequestId)
            .ToListAsync(ct);

        foreach (var id in ids)
            await _notifier.PickupTomorrowAsync(id, ct);

        return ids.Count;
    }

    /// <summary>Approved return slips to be brought on the given Vietnam day.</summary>
    private async Task<int> RemindAppointmentsAsync(DateTime vietnamDay, CancellationToken ct)
    {
        var from = DateTime.SpecifyKind(vietnamDay - VietnamUtcOffset, DateTimeKind.Utc);
        var to = from.AddDays(1);
        var slipIds = await _uow.Repository<BorrowReturnSlip>().QueryNoTracking()
            .Where(s => s.Status == ReturnSlipStatuses.Approved && s.AppointmentDate >= from && s.AppointmentDate < to)
            .OrderBy(s => s.SlipCode)
            .Select(s => s.ReturnSlipId)
            .ToListAsync(ct);

        foreach (var slipId in slipIds)
            await _notifier.ReturnSlipTomorrowAsync(slipId, ct);

        return slipIds.Count;
    }

    internal static bool IsOverdueReminderDay(int daysOverdue)
    {
        if (daysOverdue < 1)
            return false;
        if (daysOverdue == 1 || daysOverdue == 3)
            return true;

        return daysOverdue % 7 == 0;
    }

    internal static bool IsEscalationDay(int daysOverdue, int startDay)
    {
        if (startDay < 1 || daysOverdue < startDay)
            return false;

        return daysOverdue == startDay || (daysOverdue - startDay) % 7 == 0;
    }

    private async Task<int> GetPositiveIntSettingAsync(string key, int fallback, CancellationToken ct)
    {
        var configured = await SystemSettingValues.GetIntAsync(_uow, key, ct);
        if (configured == null || configured < 1)
            return fallback;

        return configured.Value;
    }

    /// <summary>True when this call won today's run: the setting moved to today, or the row did not exist yet.</summary>
    private async Task<bool> ClaimTodayAsync(DateTime today, CancellationToken ct)
    {
        var value = today.ToString("yyyy-MM-dd");
        var now = DateTime.UtcNow;
        var settings = _uow.Repository<SystemSetting>();

        var claimed = await settings.Query()
            .Where(s => s.SettingKey == SystemSettingKeys.BorrowReminderLastRun && s.SettingValue != value)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.SettingValue, value)
                .SetProperty(x => x.UpdatedAt, now), ct);
        if (claimed > 0)
            return true;

        var exists = await settings.QueryNoTracking()
            .AnyAsync(s => s.SettingKey == SystemSettingKeys.BorrowReminderLastRun, ct);
        if (exists)
            return false;

        await settings.AddAsync(new SystemSetting
        {
            SettingKey = SystemSettingKeys.BorrowReminderLastRun,
            SettingValue = value,
            Description = "Ngày (giờ Việt Nam) gần nhất đã gửi mail nhắc hạn trả",
            UpdatedAt = now,
        }, ct);
        try
        {
            await _uow.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            return false;
        }
    }
}
