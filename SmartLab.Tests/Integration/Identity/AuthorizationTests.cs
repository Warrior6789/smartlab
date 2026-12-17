using System.Net;
using Microsoft.EntityFrameworkCore;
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

    /// <summary>
    /// BR-02 (Report 3): every account has at least one role; the Admin account cannot lose its roles, be locked or have its
    /// password reset by a user; the permissions of the Admin role cannot be changed.
    /// </summary>
    [Fact]
    public async Task BR02_admin_account_and_admin_role_are_protected()
    {
        var world = await _factory.WorldAsync();
        var me = await Api.OkAsync(Api.GetAsync(world.Admin, "/api/auth/me"));
        var adminId = Api.Id(me, "userId");
        var adminRoleId = await TestDb.ReadAsync(_factory, db => db.Roles
            .Where(r => r.RoleName == "Admin").Select(r => r.RoleId).FirstAsync());
        var permissionsBefore = await AdminPermissionCountAsync();
        var adminHas = await TestDb.ReadAsync(_factory, db => db.Roles.Where(r => r.RoleId == adminRoleId)
            .SelectMany(r => r.Permissions).Select(p => p.PermissionCode).FirstAsync());
        var n = Scenario.LabWorld.Next();
        var other = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"br02u{n}",
            email = $"br02u{n}@smartlab.test",
            password = ApiFactory.UserPassword,
            fullName = $"Người dùng BR02 {n}",
            role = "LabStaff",
        }));

        var noRole = await Api.PutAsync(world.Admin, $"/api/users/{Api.Id(other, "userId")}/roles", new { roles = Array.Empty<string>() });
        var changeRoles = await Api.PutAsync(world.Admin, $"/api/users/{adminId}/roles", new { roles = new[] { "LabStaff" } });
        var lockAdmin = await Api.PutAsync(world.Admin, $"/api/users/{adminId}", new
        {
            fullName = Api.Text(me, "fullName"),
            email = Api.Text(me, "email"),
            isActive = false,
        });
        var resetAdmin = await Api.PostAsync(world.Admin, $"/api/users/{adminId}/reset-password");
        var removePermission = await Api.SendAsync(world.Admin, HttpMethod.Delete, $"/api/roles/{adminRoleId}/permissions/{adminHas}", null);

        Assert.Equal(HttpStatusCode.BadRequest, noRole.Status);
        Assert.Equal(HttpStatusCode.Forbidden, changeRoles.Status);
        Assert.Equal(HttpStatusCode.Forbidden, lockAdmin.Status);
        Assert.Equal(HttpStatusCode.Forbidden, resetAdmin.Status);
        Assert.Equal(HttpStatusCode.Forbidden, removePermission.Status);

        var adminAfter = await TestDb.ReadAsync(_factory, db => db.Users.Where(u => u.UserId == adminId)
            .Select(u => new { u.IsActive, Roles = u.UserRoles.Select(ur => ur.Role.RoleName).ToList() }).FirstAsync());
        Assert.True(adminAfter.IsActive);
        Assert.Equal(new[] { "Admin" }, adminAfter.Roles);
        Assert.Equal(permissionsBefore, await AdminPermissionCountAsync());
        await Api.LoginAsync(_factory, ApiFactory.AdminEmail, ApiFactory.AdminPassword);
    }

    private Task<int> AdminPermissionCountAsync() => TestDb.ReadAsync(_factory, db => db.Roles
        .Where(r => r.RoleName == "Admin").SelectMany(r => r.Permissions).CountAsync());
}
