using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Ui;

/// <summary>
/// Base of the system tests: each test drives the web app in a browser against the real API and database. Data the
/// step under test needs beforehand is made through the API, the way the earlier steps of the workflow would.
/// </summary>
public abstract class UiTest(UiFixture ui)
{
    protected UiFixture Ui => ui;

    protected Task<LabWorld> WorldAsync() => ui.WorldAsync();

    /// <summary>Runs the test on a new page; on failure keeps a screenshot and the page tree in UI_ARTIFACTS.</summary>
    protected async Task RunAsync(Func<IPage, Task> body, [CallerMemberName] string name = "")
    {
        var page = await ui.NewPageAsync();
        try
        {
            await body(page);
        }
        catch
        {
            await Web.SaveFailureAsync(page, $"{GetType().Name}.{name}");
            throw;
        }
        finally
        {
            // UI_HOLD_MS=<ms>: keep the final screen visible before closing (demo); off by default.
            if (int.TryParse(Environment.GetEnvironmentVariable("UI_HOLD_MS"), out var hold) && hold > 0)
                await Task.Delay(hold);
            await page.Context.CloseAsync();
        }
    }

    /// <summary>
    /// Signs in through the login page. Accounts made in the test data have the temporary-password flag cleared first,
    /// so the web app does not ask to replace the password.
    /// </summary>
    protected async Task LoginAsync(IPage page, string username)
    {
        await TestDb.ReadAsync(ui.Factory, db => db.Users.Where(u => u.Username == username)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.MustChangePassword, false)));
        await Web.LoginAsync(page, username);
    }

    protected Task LoginAdminAsync(IPage page) => Web.LoginAdminAsync(page);

    protected Task<T> DbAsync<T>(Func<SmartLab.DAL.Context.AppDbContext, Task<T>> query) => TestDb.ReadAsync(ui.Factory, query);

    /// <summary>Waits up to 10 seconds for a value read from the database to become the expected one.</summary>
    protected static async Task EventuallyAsync<T>(Func<Task<T>> read, T expected)
    {
        var value = await read();
        for (var i = 0; i < 40 && !EqualityComparer<T>.Default.Equals(value, expected); i++)
        {
            await Task.Delay(250);
            value = await read();
        }

        Assert.Equal(expected, value);
    }

    /// <summary>A project of the class asking for resistors, approved, accepted and handed over through the API.</summary>
    protected async Task<(TestStudent Leader, Guid RequestId)> HandedOverAsync(TestClass cls, int resistors)
    {
        var world = cls.World;
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, resistors));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        ui.Factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
        return (leader, requestId);
    }

    /// <summary>Username of the lecturer of a test class (accounts are named gv{n}, full name "Người dùng gv{n}").</summary>
    protected static async Task<string> LecturerUsernameAsync(LabWorld world, Guid classId)
    {
        var cls = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/classes/{classId}"));
        return Api.Text(cls, "instructorName").Split(' ')[^1];
    }

    protected static string Username(TestStudent student) => "sv" + int.Parse(student.StudentCode[2..]);

    /// <summary>Items of a list answer, paged ({ items: [...] }) or not.</summary>
    protected static IEnumerable<JsonElement> Items(JsonElement answer)
        => (answer.ValueKind == JsonValueKind.Object ? Api.Field(answer, "items") : answer).EnumerateArray();
}
