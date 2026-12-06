using System.Net;
using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Integration.IssueReports;

/// <summary>MF8: only lab staff record issues; a recorded damage is confirmed at once and the unit leaves the stock.</summary>
[Collection(ApiCollection.Name)]
public class IssueReportTests
{
    private readonly ApiFactory _factory;

    public IssueReportTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static Task<ApiResult> ReportAsync(HttpClient client, Guid unitId, string issueType, string description)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(unitId.ToString()), "ComponentItemId");
        form.Add(new StringContent(issueType), "IssueType");
        form.Add(new StringContent(description), "Description");
        var image = new ByteArrayContent(TestFiles.Jpeg());
        image.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(image, "Image", "hong.jpg");
        return Api.PostAsync(client, "/api/issue-reports", form);
    }

    [Fact]
    public async Task Lab_staff_records_damage_in_the_cabinet()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);

        var report = await Api.OkAsync(ReportAsync(world.LabStaff, unitId, "Damaged", "Chân nạp bị gãy"));

        Assert.Equal("Confirmed", Api.Text(report, "status"));
        var status = await TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == unitId).Select(i => i.Status).FirstAsync());
        Assert.Equal("Retired", status);
        var reason = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.ItemId == unitId && t.Type == "Retire").Select(t => t.Reason).FirstAsync());
        Assert.StartsWith("Thanh lý", reason);
    }

    [Fact]
    public async Task Lost_unit_is_written_as_that_lost()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);

        await Api.OkAsync(ReportAsync(world.LabStaff, unitId, "Lost", "Không thấy trong tủ"));

        var status = await TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == unitId).Select(i => i.Status).FirstAsync());
        Assert.Equal("Lost", status);
        var reason = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.ItemId == unitId && t.Type == "Retire").Select(t => t.Reason).FirstAsync());
        Assert.StartsWith("Thất lạc", reason);
    }

    [Fact]
    public async Task Students_cannot_record_issues()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var student = await cls.CreateStudentAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);

        var result = await ReportAsync(student.Client, unitId, "Damaged", "Hỏng");

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }
}
