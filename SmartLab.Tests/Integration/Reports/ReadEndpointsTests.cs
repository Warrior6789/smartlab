using System.Net;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Integration.Reports;

/// <summary>Every list, dashboard and report page opens (200) on a database that already has borrows and receipts.</summary>
[Collection(ApiCollection.Name)]
public class ReadEndpointsTests
{
    private readonly ApiFactory _factory;

    public ReadEndpointsTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("/api/audit-logs")]
    [InlineData("/api/borrow-requests")]
    [InlineData("/api/borrow-requests/other-labs")]
    [InlineData("/api/cabinets")]
    [InlineData("/api/categories")]
    [InlineData("/api/classes")]
    [InlineData("/api/component-items")]
    [InlineData("/api/components")]
    [InlineData("/api/consumable-stocks")]
    [InlineData("/api/courses")]
    [InlineData("/api/inventory-audits")]
    [InlineData("/api/inventory-transactions")]
    [InlineData("/api/issue-reports")]
    [InlineData("/api/lab-rooms")]
    [InlineData("/api/notifications/my")]
    [InlineData("/api/notifications/unread-count")]
    [InlineData("/api/permissions")]
    [InlineData("/api/projects")]
    [InlineData("/api/projects/final-submissions")]
    [InlineData("/api/projects/pending-approval")]
    [InlineData("/api/reports/borrowing/by-class")]
    [InlineData("/api/reports/borrowing/damages")]
    [InlineData("/api/reports/borrowing/overdue")]
    [InlineData("/api/reports/borrowing/summary")]
    [InlineData("/api/reports/borrowing/top-components")]
    [InlineData("/api/reports/dashboard")]
    [InlineData("/api/reports/inventory/losses")]
    [InlineData("/api/reports/inventory/low-stock")]
    [InlineData("/api/reports/inventory/receipts")]
    [InlineData("/api/reports/inventory/stock-summary")]
    [InlineData("/api/reports/inventory/stock-value")]
    [InlineData("/api/reports/inventory/warranty-expiring")]
    [InlineData("/api/reports/issues")]
    [InlineData("/api/return-slips")]
    [InlineData("/api/roles")]
    [InlineData("/api/semesters")]
    [InlineData("/api/stock-receipts")]
    [InlineData("/api/system-settings")]
    [InlineData("/api/users")]
    public async Task Admin_opens_the_page(string url)
    {
        var world = await _factory.WorldAsync();

        var result = await Api.GetAsync(world.Admin, url);

        Assert.True(result.Status == HttpStatusCode.OK, result.ToString());
    }

    [Fact]
    public async Task Stock_card_of_a_component_opens()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.GetAsync(world.Admin, $"/api/reports/inventory/movements?componentId={world.ResistorId}");

        Assert.True(result.Status == HttpStatusCode.OK, result.ToString());
    }

    [Theory]
    [InlineData("/api/reports/dashboard")]
    [InlineData("/api/reports/inventory/stock-summary")]
    [InlineData("/api/reports/inventory/low-stock")]
    [InlineData("/api/reports/inventory/warranty-expiring")]
    [InlineData("/api/stock-receipts")]
    [InlineData("/api/inventory-audits")]
    public async Task Inventory_manager_opens_the_page(string url)
    {
        var world = await _factory.WorldAsync();

        var result = await Api.GetAsync(world.Inventory, url);

        Assert.True(result.Status == HttpStatusCode.OK, result.ToString());
    }

    [Theory]
    [InlineData("/api/borrow-requests")]
    [InlineData("/api/return-slips")]
    [InlineData("/api/issue-reports")]
    [InlineData("/api/component-items")]
    [InlineData("/api/reports/dashboard")]
    public async Task Lab_staff_opens_the_page(string url)
    {
        var world = await _factory.WorldAsync();

        var result = await Api.GetAsync(world.LabStaff, url);

        Assert.True(result.Status == HttpStatusCode.OK, result.ToString());
    }

    [Fact]
    public async Task Student_and_lecturer_open_their_own_pages()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, _) = await cls.SubmittedProjectAsync((world.ResistorId, 1));

        foreach (var url in new[] { "/api/borrow-requests/my", "/api/classes/my", "/api/team-invitations/me", "/api/components" })
        {
            var result = await Api.GetAsync(student.Client, url);
            Assert.True(result.Status == HttpStatusCode.OK, $"{url}: {result}");
        }

        foreach (var url in new[] { "/api/borrow-requests/teaching", "/api/classes/my", "/api/projects/pending-approval", "/api/reports/borrowing/summary" })
        {
            var result = await Api.GetAsync(cls.Lecturer, url);
            Assert.True(result.Status == HttpStatusCode.OK, $"{url}: {result}");
        }
    }
}
