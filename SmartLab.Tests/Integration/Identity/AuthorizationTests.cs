using System.Net;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Integration.Identity;

/// <summary>Every endpoint needs a login, and each role only reaches what its permissions allow.</summary>
[Collection(ApiCollection.Name)]
public class AuthorizationTests
{
    private readonly ApiFactory _factory;

    public AuthorizationTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("GET", "/api/users")]
    [InlineData("GET", "/api/borrow-requests")]
    [InlineData("GET", "/api/stock-receipts")]
    [InlineData("GET", "/api/projects/pending-approval")]
    [InlineData("GET", "/api/auth/me")]
    [InlineData("POST", "/api/components")]
    public async Task Without_login_gets_401(string method, string url)
    {
        var result = await Api.SendAsync(_factory.CreateClient(), new HttpMethod(method), url, new { });

        Assert.Equal(HttpStatusCode.Unauthorized, result.Status);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/api/public/stats")]
    public async Task Public_pages_need_no_login(string url)
    {
        var response = await _factory.CreateClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/users")]
    [InlineData("POST", "/api/stock-receipts")]
    [InlineData("POST", "/api/components")]
    [InlineData("GET", "/api/audit-logs")]
    [InlineData("POST", "/api/semesters")]
    public async Task Student_gets_403_on_staff_work(string method, string url)
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var student = await cls.CreateStudentAsync();

        var result = await Api.SendAsync(student.Client, new HttpMethod(method), url, new { });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    [Fact]
    public async Task Lab_staff_cannot_create_stock_receipts()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.PostAsync(world.LabStaff, "/api/stock-receipts", new { });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    [Fact]
    public async Task Inventory_manager_cannot_approve_projects()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 1));

        var result = await Api.PostAsync(world.Inventory, $"/api/projects/{projectId}/approve", new { adjustments = Array.Empty<object>() });

        Assert.True(result.Status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, result.ToString());
        var project = await Api.OkAsync(Api.GetAsync(student.Client, $"/api/projects/{projectId}"));
        Assert.Equal("Submitted", Api.Text(project, "status"));
    }

    [Fact]
    public async Task Lecturer_cannot_approve_a_project_of_another_class()
    {
        var world = await _factory.WorldAsync();
        var mine = await world.CreateClassAsync();
        var other = await world.CreateClassAsync();
        var (_, projectId) = await other.SubmittedProjectAsync((world.ResistorId, 1));

        var result = await Api.PostAsync(mine.Lecturer, $"/api/projects/{projectId}/approve", new { adjustments = Array.Empty<object>() });

        Assert.True(result.Status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, result.ToString());
    }

    [Fact]
    public async Task Student_cannot_read_another_students_borrow_request()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (owner, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 1));
        var stranger = await cls.CreateStudentAsync();
        var requestId = await Scenario.BorrowSteps.BorrowRequestIdAsync(owner.Client, projectId);

        var result = await Api.GetAsync(stranger.Client, $"/api/borrow-requests/{requestId}");

        Assert.True(result.Status is HttpStatusCode.Forbidden or HttpStatusCode.NotFound, result.ToString());
    }
}
