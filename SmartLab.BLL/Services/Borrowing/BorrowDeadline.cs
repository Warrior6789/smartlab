using Microsoft.EntityFrameworkCore;
using SmartLab.BLL.Common.Exceptions;
using SmartLab.BLL.Constants;
using SmartLab.DAL.Entities;
using SmartLab.DAL.UnitOfWork;

namespace SmartLab.BLL.Services.Borrowing;

/// <summary>
/// Components are borrowed for the semester of the class: students enter no dates, and everything comes back a few days
/// before the semester ends (system_settings BORROW_DAYS_BEFORE_SEMESTER_END) so the lab can check it before the next one.
/// </summary>
internal static class BorrowDeadline
{
    private const int DefaultDaysBeforeEnd = 7;
    private const int DefaultCutoffDaysBeforeDue = 3;
    private const int DefaultMaxSupplementaryTimes = 3;
    private static readonly TimeSpan VietnamUtcOffset = TimeSpan.FromHours(7);

    public sealed record Deadline(
        DateTime DueDate,
        DateTime BorrowCloseDate,
        string SemesterCode,
        bool IsSemesterActive,
        int DaysLeft,
        int DaysLeftToBorrow,
        int CutoffDaysBeforeDue)
    {
        public bool CanBorrow => IsSemesterActive && DaysLeftToBorrow >= 0;
    }

    /// <summary>
    /// The return due date and request submission cutoff for a class, as the start (00:00 Vietnam time) of those days.
    /// </summary>
    public static async Task<Deadline> GetAsync(IUnitOfWork uow, Guid? classId, CancellationToken ct)
    {
        var semester = await uow.Repository<Class>().QueryNoTracking()
                           .Where(c => c.ClassId == classId)
                           .Select(c => new { c.Semester.SemesterCode, c.Semester.EndDate, c.Semester.IsActive })
                           .FirstOrDefaultAsync(ct)
                       ?? throw new BadRequestException("Project chưa thuộc lớp học nào nên không mượn được");

        var daysBefore = await SystemSettingValues.GetIntAsync(uow, SystemSettingKeys.BorrowDaysBeforeSemesterEnd, ct);
        if (daysBefore == null || daysBefore < 0)
            daysBefore = DefaultDaysBeforeEnd;

        var cutoffDays = await SystemSettingValues.GetIntAsync(uow, SystemSettingKeys.BorrowCutoffDaysBeforeDue, ct);
        if (cutoffDays == null || cutoffDays < 0)
            cutoffDays = DefaultCutoffDaysBeforeDue;

        var lastReturnDay = semester.EndDate.AddDays(-daysBefore.Value);
        var lastBorrowDay = lastReturnDay.AddDays(-cutoffDays.Value);
        var today = DateOnly.FromDateTime(DateTime.UtcNow.Add(VietnamUtcOffset));
        var dueDate = ToVietnamDayStartUtc(lastReturnDay);
        var borrowCloseDate = ToVietnamDayStartUtc(lastBorrowDay);

        return new Deadline(
            dueDate,
            borrowCloseDate,
            semester.SemesterCode,
            semester.IsActive,
            lastReturnDay.DayNumber - today.DayNumber,
            lastBorrowDay.DayNumber - today.DayNumber,
            cutoffDays.Value);
    }

    public static async Task<int> GetSupplementaryMaxTimesAsync(IUnitOfWork uow, CancellationToken ct)
    {
        var maxTimes = await SystemSettingValues.GetIntAsync(uow, SystemSettingKeys.SupplementaryBorrowMaxTimes, ct);
        if (maxTimes == null || maxTimes < 0)
            return DefaultMaxSupplementaryTimes;

        return maxTimes.Value;
    }

    /// <summary>The due date for a new request; 400 once the borrow cutoff or return due date has passed.</summary>
    public static async Task<DateTime> GetDueDateForNewRequestAsync(IUnitOfWork uow, Guid? classId, CancellationToken ct)
    {
        var deadline = await GetAsync(uow, classId, ct);
        if (!deadline.IsSemesterActive)
            throw new BadRequestException($"Học kỳ {deadline.SemesterCode} hiện không còn hoạt động để mượn linh kiện");
        if (deadline.DaysLeft < 0)
            throw new BadRequestException($"Học kỳ {deadline.SemesterCode} đã hết thời gian mượn linh kiện");
        if (deadline.DaysLeftToBorrow < 0)
            throw new BadRequestException(
                $"Đã hết thời hạn gửi đơn mượn linh kiện (hạn chót {VietnamDay.Text(deadline.BorrowCloseDate)}, trước hạn trả {deadline.CutoffDaysBeforeDue} ngày)");

        return deadline.DueDate;
    }

    private static DateTime ToVietnamDayStartUtc(DateOnly day)
        => DateTime.SpecifyKind(day.ToDateTime(TimeOnly.MinValue) - VietnamUtcOffset, DateTimeKind.Utc);
}
