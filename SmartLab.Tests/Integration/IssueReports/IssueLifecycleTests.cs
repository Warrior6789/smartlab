using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLab.DAL.Entities;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Integration.IssueReports;

/// <summary>F-10: issues linked to a loan (on return or while borrowed), lookup, resolve/cancel of open reports and who sees them.</summary>
[Collection(ApiCollection.Name)]
public class IssueLifecycleTests
{
    private readonly ApiFactory _factory;

    public IssueLifecycleTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static Task<ApiResult> ReportAsync(HttpClient client, Guid unitId, string issueType, string description, bool replace = false, bool image = true)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(unitId.ToString()), "ComponentItemId" },
            { new StringContent(issueType), "IssueType" },
            { new StringContent(description), "Description" },
            { new StringContent(replace ? "true" : "false"), "Replace" },
        };
        if (image)
        {
            var content = new ByteArrayContent(TestFiles.Jpeg());
            content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            form.Add(content, "Image", "hong.jpg");
        }

        return Api.PostAsync(client, "/api/issue-reports", form);
    }

    /// <summary>A student borrowing one Arduino unit: returns the student, request, its unit line and the unit.</summary>
    private async Task<(TestStudent Student, TestClass Class, Guid RequestId, Guid LineId, Guid UnitId)> BorrowingArduinoAsync()
    {
        var world = await _factory.WorldAsync();
        await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ArduinoId, 1));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = student.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));

        var line = Api.Field(await BorrowSteps.DetailAsync(world.LabStaff, requestId), "items").EnumerateArray().Single();
        var lineId = Api.Id(line, "borrowItemId");
        var unitId = await TestDb.ReadAsync(_factory, db => db.BorrowItems.Where(b => b.BorrowItemId == lineId)
            .Select(b => b.ComponentItemId!.Value).SingleAsync());
        return (student, cls, requestId, lineId, unitId);
    }

    private Task<string> UnitStatusAsync(Guid unitId)
        => TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == unitId).Select(i => i.Status).SingleAsync());

    private Task<IssueReport?> ReportOfAsync(Guid unitId)
        => TestDb.ReadAsync(_factory, db => db.IssueReports.Where(r => r.ComponentItemId == unitId)
            .OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync());

    private async Task<ApiResult> ReturnUnitAsync(LabWorld world, TestStudent student, Guid requestId, Guid lineId, string condition)
    {
        var slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, student.Client, requestId);
        var photo = Api.Id(await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Return", slipId), "photoId");
        return await Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/return", new
        {
            photoId = photo,
            cabinetId = world.ConsumableCabinetId,
            returnSlipId = slipId,
            lines = new[] { new { borrowItemId = lineId, condition, damagePhotoId = condition == "Damaged" ? photo : (Guid?)null } },
        });
    }

    [Theory]
    [InlineData("Lost", "Lost")]
    [InlineData("Damaged", "Retired")]
    public async Task Unit_returned_damaged_or_lost_gets_a_confirmed_report_linked_to_the_loan(string condition, string unitStatus)
    {
        var world = await _factory.WorldAsync();
        var (student, _, requestId, lineId, unitId) = await BorrowingArduinoAsync();

        await Api.OkAsync(ReturnUnitAsync(world, student, requestId, lineId, condition));

        Assert.Equal(unitStatus, await UnitStatusAsync(unitId));
        var report = await ReportOfAsync(unitId);
        Assert.NotNull(report);
        Assert.Equal("Confirmed", report!.Status);
        Assert.Equal(condition, report.IssueType);
        var list = await Api.OkAsync(Api.GetAsync(student.Client, "/api/issue-reports?size=100"));
        Assert.Contains(report.IssueReportId.ToString(), list.ToString());
        Assert.NotEqual("Borrowing", await BorrowSteps.StatusAsync(student.Client, requestId));
    }

    [Fact]
    public async Task Lent_unit_reported_burnt_is_replaced_from_the_cabinet()
    {
        var world = await _factory.WorldAsync();
        var (student, _, requestId, _, unitId) = await BorrowingArduinoAsync();

        var report = await Api.OkAsync(ReportAsync(world.LabStaff, unitId, "Burnt", "Cháy chip nguồn", replace: true));

        Assert.Equal("Confirmed", Api.Text(report, "status"));
        Assert.Equal(JsonValueKind.String, Api.Field(report, "replacementBorrowItemId").ValueKind);
        Assert.Equal("Retired", await UnitStatusAsync(unitId));
        var detail = await BorrowSteps.DetailAsync(student.Client, requestId);
        Assert.True(Api.Field(detail, "items").GetArrayLength() >= 2, detail.ToString());
    }

    [Fact]
    public async Task Lent_unit_reported_lost_closes_its_line()
    {
        var world = await _factory.WorldAsync();
        var (_, _, _, lineId, unitId) = await BorrowingArduinoAsync();

        await Api.OkAsync(ReportAsync(world.LabStaff, unitId, "Lost", "Sinh viên làm mất", image: false));

        Assert.Equal("Lost", await UnitStatusAsync(unitId));
        var lineStatus = await TestDb.ReadAsync(_factory, db => db.BorrowItems.Where(b => b.BorrowItemId == lineId).Select(b => b.Status).SingleAsync());
        Assert.Equal("Lost", lineStatus);
    }

    [Fact]
    public async Task Invalid_issue_reports_are_refused()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var retired = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        await Api.OkAsync(ReportAsync(world.LabStaff, retired, "Damaged", "Gãy chân"));

        var badType = await ReportAsync(world.LabStaff, unitId, "Wet", "Ướt");
        var noDescription = await ReportAsync(world.LabStaff, unitId, "Damaged", " ");
        var tooLong = await ReportAsync(world.LabStaff, unitId, "Damaged", new string('a', 1001));
        var replaceInCabinet = await ReportAsync(world.LabStaff, unitId, "Damaged", "Hỏng", replace: true);
        var alreadyRetired = await ReportAsync(world.LabStaff, retired, "Lost", "Mất");
        var unknownUnit = await ReportAsync(world.LabStaff, Guid.NewGuid(), "Lost", "Mất");
        var byInventory = await ReportAsync(world.Inventory, unitId, "Lost", "Mất");

        Assert.Equal(HttpStatusCode.BadRequest, badType.Status);
        Assert.Equal(HttpStatusCode.BadRequest, noDescription.Status);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.Status);
        Assert.Equal(HttpStatusCode.BadRequest, replaceInCabinet.Status);
        Assert.Equal(HttpStatusCode.BadRequest, alreadyRetired.Status);
        Assert.Equal(HttpStatusCode.NotFound, unknownUnit.Status);
        Assert.Equal(HttpStatusCode.Forbidden, byInventory.Status);
        Assert.Equal("Available", await UnitStatusAsync(unitId));
    }

    [Fact]
    public async Task Staff_of_another_lab_cannot_report_the_unit()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var n = LabWorld.Next();
        await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"lab{n}", role = "LabStaff", email = $"lab{n}@smartlab.test",
            password = ApiFactory.UserPassword, fullName = $"Nhân viên {n}",
        }));
        var stranger = await Api.LoginAsync(_factory, $"lab{n}", ApiFactory.UserPassword);

        var result = await ReportAsync(stranger, unitId, "Lost", "Mất");

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    [Fact]
    public async Task Lookup_finds_a_unit_by_code_and_explains_problems()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var code = await TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == unitId).Select(i => i.ItemCode).SingleAsync());

        var found = await Api.OkAsync(Api.GetAsync(world.LabStaff, $"/api/issue-reports/lookup?code={Uri.EscapeDataString(code!)}"));
        var empty = await Api.GetAsync(world.LabStaff, "/api/issue-reports/lookup?code=");
        var unknown = await Api.GetAsync(world.LabStaff, "/api/issue-reports/lookup?code=KHONG-CO-MA");

        Assert.Contains(unitId.ToString(), found.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, empty.Status);
        Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
    }

    [Fact]
    public async Task Lookup_of_a_lent_unit_shows_the_borrower()
    {
        var world = await _factory.WorldAsync();
        var (student, _, _, _, unitId) = await BorrowingArduinoAsync();
        var code = await TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == unitId).Select(i => i.ItemCode).SingleAsync());

        var found = await Api.OkAsync(Api.GetAsync(world.LabStaff, $"/api/issue-reports/lookup?code={Uri.EscapeDataString(code!)}"));

        Assert.Contains(student.StudentCode, found.ToString());
    }

    /// <summary>Open reports come from older versions of the app; they are written straight into the database.</summary>
    private async Task<Guid> OpenReportAsync(Guid unitId, Guid reportedBy)
    {
        var id = Guid.NewGuid();
        await TestDb.ReadAsync(_factory, async db =>
        {
            db.IssueReports.Add(new IssueReport
            {
                IssueReportId = id,
                ComponentItemId = unitId,
                ReportedBy = reportedBy,
                IssueType = "Damaged",
                Description = "Báo cáo cũ đang mở",
                Status = "Open",
                CreatedAt = DateTime.UtcNow,
            });
            return await db.SaveChangesAsync();
        });
        return id;
    }

    private static async Task<Guid> UserIdAsync(HttpClient client)
        => Api.Id(await Api.OkAsync(Api.GetAsync(client, "/api/auth/me")), "userId");

    [Fact]
    public async Task Open_report_is_rejected_by_lab_staff_and_cannot_be_resolved_twice()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var reportId = await OpenReportAsync(unitId, await UserIdAsync(world.LabStaff));

        var blocked = await ReportAsync(world.LabStaff, unitId, "Lost", "Mất");
        var badResult = await Api.PostAsync(world.LabStaff, $"/api/issue-reports/{reportId}/resolve", new { result = "Maybe" });
        var rejected = await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/issue-reports/{reportId}/resolve", new { result = "Rejected", note = "Vẫn chạy tốt" }));
        var twice = await Api.PostAsync(world.LabStaff, $"/api/issue-reports/{reportId}/resolve", new { result = "Confirmed" });

        Assert.Equal(HttpStatusCode.Conflict, blocked.Status);
        Assert.Equal(HttpStatusCode.BadRequest, badResult.Status);
        Assert.Equal("Rejected", Api.Text(rejected, "status"));
        Assert.Equal(HttpStatusCode.Conflict, twice.Status);
        Assert.Equal("Available", await UnitStatusAsync(unitId));
    }

    [Fact]
    public async Task Open_report_confirmed_takes_the_unit_out_of_stock()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var reportId = await OpenReportAsync(unitId, await UserIdAsync(world.LabStaff));

        var confirmed = await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/issue-reports/{reportId}/resolve", new { result = "Confirmed" }));

        Assert.Equal("Confirmed", Api.Text(confirmed, "status"));
        Assert.Equal("Retired", await UnitStatusAsync(unitId));
    }

    [Fact]
    public async Task Only_the_reporter_or_admin_cancels_an_open_report()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var reportId = await OpenReportAsync(unitId, await UserIdAsync(world.LabStaff));

        var byInventory = await Api.PostAsync(world.Inventory, $"/api/issue-reports/{reportId}/cancel");
        var cancelled = await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/issue-reports/{reportId}/cancel"));
        var again = await Api.PostAsync(world.Admin, $"/api/issue-reports/{reportId}/cancel");
        var missing = await Api.PostAsync(world.Admin, $"/api/issue-reports/{Guid.NewGuid()}/cancel");

        Assert.Equal(HttpStatusCode.Forbidden, byInventory.Status);
        Assert.Equal("Cancelled", Api.Text(cancelled, "status"));
        Assert.Equal(HttpStatusCode.Conflict, again.Status);
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }

    [Fact]
    public async Task Reports_are_listed_and_filtered_by_role_scope()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var report = await Api.OkAsync(ReportAsync(world.LabStaff, unitId, "Damaged", "Nứt mạch"));
        var reportId = Api.Id(report, "issueReportId");
        var cls = await world.CreateClassAsync();
        var outsider = await cls.CreateStudentAsync();

        var asInventory = await Api.OkAsync(Api.GetAsync(world.Inventory, "/api/issue-reports?status=Confirmed&issueType=Damaged&size=100"));
        var detail = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/issue-reports/{reportId}"));
        var asStudent = await Api.OkAsync(Api.GetAsync(outsider.Client, "/api/issue-reports?size=100"));
        var studentDetail = await Api.GetAsync(outsider.Client, $"/api/issue-reports/{reportId}");
        var badFilter = await Api.GetAsync(world.Inventory, "/api/issue-reports?status=Weird");
        var missing = await Api.GetAsync(world.Inventory, $"/api/issue-reports/{Guid.NewGuid()}");

        Assert.Contains(reportId.ToString(), asInventory.ToString());
        Assert.Equal("Nứt mạch", Api.Text(detail, "description"));
        Assert.DoesNotContain(reportId.ToString(), asStudent.ToString());
        Assert.True((int)studentDetail.Status is 403 or 404, studentDetail.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, badFilter.Status);
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }
}
