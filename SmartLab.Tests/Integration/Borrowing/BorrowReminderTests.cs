using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartLab.BLL.Constants;
using SmartLab.BLL.Interfaces.Borrowing;
using SmartLab.DAL.Context;
using SmartLab.DAL.Entities;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Borrowing;

/// <summary>
/// F-12: the daily reminder job (normally run by BorrowReminderWorker, which is off in tests) called directly against the
/// real database. Due dates are moved in the database to put each loan on the day the rule is about.
/// </summary>
[Collection(ApiCollection.Name)]
public class BorrowReminderTests
{
    private static readonly TimeSpan Vietnam = TimeSpan.FromHours(7);
    private readonly ApiFactory _factory;

    public BorrowReminderTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static DateTime VietnamToday => DateTime.UtcNow.Add(Vietnam).Date;

    /// <summary>Due date stored as the UTC start of the Vietnam day <paramref name="days"/> from today.</summary>
    private static DateTime DueIn(int days) => DateTime.SpecifyKind(VietnamToday.AddDays(days) - Vietnam, DateTimeKind.Utc);

    private async Task<T> WithServicesAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider);
    }

    private Task SetSettingAsync(string key, string? value) => WithServicesAsync(async sp =>
    {
        var db = sp.GetRequiredService<AppDbContext>();
        var row = await db.SystemSettings.FirstOrDefaultAsync(s => s.SettingKey == key);
        if (value == null)
        {
            if (row != null)
                db.SystemSettings.Remove(row);
        }
        else if (row == null)
        {
            db.SystemSettings.Add(new SystemSetting { SettingKey = key, SettingValue = value, UpdatedAt = DateTime.UtcNow });
        }
        else
        {
            row.SettingValue = value;
        }

        await db.SaveChangesAsync();
        return 0;
    });

    /// <summary>Runs today's reminders as if the job had not run yet today.</summary>
    private async Task<int> RunRemindersAsync()
    {
        await SetSettingAsync(SystemSettingKeys.BorrowReminderHour, "0");
        await SetSettingAsync(SystemSettingKeys.BorrowReminderLastRun, null);
        return await WithServicesAsync(sp => sp.GetRequiredService<IBorrowReminderService>().SendDailyRemindersAsync());
    }

    private Task SetDueAsync(Guid requestId, DateTime due) => WithServicesAsync(sp =>
        sp.GetRequiredService<AppDbContext>().BorrowRequests
            .Where(r => r.BorrowRequestId == requestId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.DueDate, due)));

    private Task<List<string>> TitlesForAsync(Guid userId) => TestDb.ReadAsync(_factory, db => db.Notifications
        .Where(n => n.UserId == userId)
        .Select(n => n.Title)
        .ToListAsync());

    /// <summary>A project whose components were handed over: the request is Borrowing.</summary>
    private async Task<(TestStudent Student, Guid RequestId, string Code)> BorrowingAsync(TestClass cls)
    {
        var world = cls.World;
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = student.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
        var code = Api.Text(await BorrowSteps.DetailAsync(student.Client, requestId), "requestCode");
        return (student, requestId, code);
    }

    [Theory]
    [InlineData(7, "còn 7 ngày, hãy tạo phiếu trả")]
    [InlineData(3, "còn 3 ngày, hãy tạo phiếu trả")]
    [InlineData(1, "sắp đến hạn trả")]
    [InlineData(0, "đến hạn trả hôm nay")]
    [InlineData(-1, "quá hạn trả 1 ngày")]
    [InlineData(-3, "quá hạn trả 3 ngày")]
    [InlineData(-14, "quá hạn trả 14 ngày")]
    public async Task Borrower_gets_the_reminder_of_the_day(int dueInDays, string expected)
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, requestId, code) = await BorrowingAsync(cls);
        await SetDueAsync(requestId, DueIn(dueInDays));

        var sent = await RunRemindersAsync();

        Assert.True(sent >= 1);
        var titles = await TitlesForAsync(student.UserId);
        Assert.Contains(titles, t => t.Contains(code) && t.Contains(expected, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(-2)]
    [InlineData(-5)]
    public async Task No_reminder_on_other_days(int dueInDays)
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, requestId, code) = await BorrowingAsync(cls);
        await SetDueAsync(requestId, DueIn(dueInDays));
        var before = (await TitlesForAsync(student.UserId)).Count;

        await RunRemindersAsync();

        var after = await TitlesForAsync(student.UserId);
        Assert.Equal(before, after.Count);
        _ = code;
    }

    [Fact]
    public async Task Reminders_run_once_a_day()
    {
        await RunRemindersAsync();

        var second = await WithServicesAsync(sp => sp.GetRequiredService<IBorrowReminderService>().SendDailyRemindersAsync());

        Assert.Equal(0, second);
    }

    [Fact]
    public async Task Reminders_wait_for_the_configured_hour()
    {
        await SetSettingAsync(SystemSettingKeys.BorrowReminderLastRun, null);
        var nextHour = (DateTime.UtcNow.Add(Vietnam).Hour + 1) % 24;
        await SetSettingAsync(SystemSettingKeys.BorrowReminderHour, nextHour == 0 ? "99" : nextHour.ToString());

        var sent = await WithServicesAsync(sp => sp.GetRequiredService<IBorrowReminderService>().SendDailyRemindersAsync());

        Assert.Equal(0, sent);
        await SetSettingAsync(SystemSettingKeys.BorrowReminderHour, "0");
    }

    [Fact]
    public async Task Invalid_reminder_hour_sends_nothing()
    {
        await SetSettingAsync(SystemSettingKeys.BorrowReminderLastRun, null);
        await SetSettingAsync(SystemSettingKeys.BorrowReminderHour, "abc");

        var sent = await WithServicesAsync(sp => sp.GetRequiredService<IBorrowReminderService>().SendDailyRemindersAsync());

        Assert.Equal(0, sent);
        await SetSettingAsync(SystemSettingKeys.BorrowReminderHour, "0");
    }

    [Fact]
    public async Task Student_is_told_to_pick_up_tomorrow()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 1));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/lab-accept",
            new { pickupDate = DueIn(1).AddHours(10) }));

        await RunRemindersAsync();

        Assert.Contains(await TitlesForAsync(student.UserId), t => t.Contains("Ngày mai đến nhận đồ"));
    }

    [Fact]
    public async Task Student_is_told_to_bring_the_return_tomorrow()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, requestId, _) = await BorrowingAsync(cls);
        var detail = await BorrowSteps.DetailAsync(student.Client, requestId);
        var lines = Api.Field(detail, "items").EnumerateArray()
            .Select(i => new { borrowItemId = Api.Id(i, "borrowItemId"), quantity = Api.Field(i, "quantity").GetInt32() })
            .ToArray();
        var slip = await Api.OkAsync(Api.PostAsync(student.Client, $"/api/borrow-requests/{requestId}/return-slips", new { lines }));
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/return-slips/{Api.Id(slip, "returnSlipId")}/approve",
            new { appointmentDate = DueIn(1).AddHours(10) }));
        var before = (await TitlesForAsync(student.UserId)).Count;

        await RunRemindersAsync();

        Assert.True((await TitlesForAsync(student.UserId)).Count > before);
    }

    [Fact]
    public async Task Loans_that_became_overdue_yesterday_are_announced()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (_, requestId, _) = await BorrowingAsync(cls);
        await SetDueAsync(requestId, DateTime.UtcNow.AddHours(-36));

        var announced = await WithServicesAsync(sp => sp.GetRequiredService<IBorrowReminderService>().AnnounceNewlyOverdueAsync());

        Assert.True(announced >= 1);
    }

    [Fact]
    public async Task Overdue_request_shows_as_overdue_to_the_lecturer_of_the_class_only()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var other = await world.CreateClassAsync();
        var (student, requestId, _) = await BorrowingAsync(cls);
        await SetDueAsync(requestId, DueIn(-3));

        var mine = await Api.OkAsync(Api.GetAsync(cls.Lecturer, "/api/borrow-requests/teaching?overdue=true&size=100"));
        var others = await Api.OkAsync(Api.GetAsync(other.Lecturer, "/api/borrow-requests/teaching?overdue=true&size=100"));
        var detailForOther = await Api.GetAsync(other.Lecturer, $"/api/borrow-requests/{requestId}");

        var row = Api.Field(mine, "items").EnumerateArray().Single(r => Api.Id(r, "borrowRequestId") == requestId);
        Assert.True(Api.Field(row, "isOverdue").GetBoolean());
        Assert.DoesNotContain(Api.Field(others, "items").EnumerateArray(), r => Api.Id(r, "borrowRequestId") == requestId);
        Assert.True((int)detailForOther.Status is 403 or 404, detailForOther.ToString());
        _ = student;
    }
}
