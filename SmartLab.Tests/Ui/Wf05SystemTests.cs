using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;
using static Microsoft.Playwright.Assertions;

namespace SmartLab.Tests.Ui;

/// <summary>WF-05 reports, through the web app (main and alternative flow of F-20, F-21, F-22).</summary>
[Collection(UiCollection.Name)]
public class Wf05SystemTests(UiFixture ui) : UiTest(ui)
{
    [UiFact]
    public Task F20_main_borrowing_report_counts_the_request_handed_over_in_the_period() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cls = await world.CreateClassAsync();
        await HandedOverAsync(cls, 3);
        // Unissued Approved request in same class must NOT be counted as handed over (BM04 TC-F-20-SM)
        var (_, unissuedProjectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, unissuedProjectId));
        var classCode = await ClassCodeAsync(cls.ClassId);

        await LoginAsync(page, "kho01");
        await OpenBorrowReportAsync(page);
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = classCode });
        await Expect(row.GetByRole(AriaRole.Cell).Nth(1)).ToHaveTextAsync("1");
    });

    [UiFact]
    public Task F20_alternative_period_without_handovers_shows_no_row_for_the_class() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cls = await world.CreateClassAsync();
        await HandedOverAsync(cls, 2);
        var classCode = await ClassCodeAsync(cls.ClassId);
        var today = LabWorld.VietnamToday();

        await LoginAsync(page, "kho01");
        await OpenBorrowReportAsync(page);
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = classCode })).ToBeVisibleAsync();
        var from = today.AddDays(-60);
        var to = today.AddDays(-31);
        static string Dmy(DateOnly d) => d.ToString("dd'/'MM'/'yyyy", System.Globalization.CultureInfo.InvariantCulture);
        await page.GetByLabel("Từ ngày").FillAsync(from.ToString("yyyy-MM-dd"));
        await page.GetByLabel("Đến ngày").FillAsync(to.ToString("yyyy-MM-dd"));

        // The report has moved to the new period: nothing of the class was requested or handed over in it. The class may keep
        // its row, because "Đang giữ" counts what is held now, not in the period.
        await Expect(page.GetByText($"{Dmy(from)} – {Dmy(to)}")).ToBeVisibleAsync();
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = classCode });
        var cells = row.GetByRole(AriaRole.Cell);
        await Expect(cells.Nth(1)).ToHaveTextAsync("0");   // Số đơn
        await Expect(cells.Nth(3)).ToHaveTextAsync("0");   // Đã giao
    });

    [UiFact]
    public Task F21_main_lecturer_sees_the_usage_of_the_class_counted_by_team() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cls = await world.CreateClassAsync();
        // Same team with 2 eligible handed-over requests -> 2 requests, 1 distinct team (BM04 TC-F-21-SM)
        var (leader, req1) = await HandedOverAsync(cls, 2);
        var projectId = await DbAsync(db => db.BorrowRequests.Where(r => r.BorrowRequestId == req1).Select(r => r.ProjectId!.Value).SingleAsync());
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/supplementary-borrow", new
        {
            reason = "Bổ sung linh kiện cho cùng nhóm",
            components = new[] { new { componentId = world.ResistorId, quantity = 1 } },
        }));
        var req2 = await DbAsync(db => db.BorrowRequests
            .Where(r => r.ProjectId == projectId && r.BorrowRequestId != req1)
            .Select(r => r.BorrowRequestId).SingleAsync());
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, req2));
        Ui.Factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo2 = await BorrowSteps.UploadPhotoAsync(world.LabStaff, req2, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, req2, Api.Id(photo2, "photoId")));
        var classCode = await ClassCodeAsync(cls.ClassId);

        await LoginAsync(page, await LecturerUsernameAsync(world, cls.ClassId));
        await OpenBorrowReportAsync(page);
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = classCode });
        await Expect(row.GetByRole(AriaRole.Cell).Nth(1)).ToHaveTextAsync("2");
        await Expect(row.GetByRole(AriaRole.Cell).Nth(2)).ToHaveTextAsync("1");
    });

    [UiFact]
    public Task F21_alternative_lecturer_sees_only_their_own_class() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var mine = await world.CreateClassAsync();
        var other = await world.CreateClassAsync();
        await HandedOverAsync(mine, 1);
        await HandedOverAsync(other, 1);
        var mineCode = await ClassCodeAsync(mine.ClassId);
        var otherCode = await ClassCodeAsync(other.ClassId);

        await LoginAsync(page, await LecturerUsernameAsync(world, mine.ClassId));
        await OpenBorrowReportAsync(page);
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = mineCode })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = otherCode })).ToHaveCountAsync(0);
    });

    [UiFact]
    public Task F22_main_stock_report_shows_the_quantity_in_the_cabinets() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var componentId = await Wf01SystemTests.NewComponentAsync(world, "CONSUMABLE");
        var secondCabinet = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        await Wf01SystemTests.ReceiveAsync(world, componentId, world.ConsumableCabinetId, 15);
        await Wf01SystemTests.ReceiveAsync(world, componentId, secondCabinet, 10);
        var name = await DbAsync(db => db.Components.Where(c => c.ComponentId == componentId).Select(c => c.ComponentName).SingleAsync());

        await LoginAsync(page, "kho01");
        await page.GotoAsync("/reports");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Tìm tên, mã linh kiện..." }).First.FillAsync(name);
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = name });
        await Expect(row).ToContainTextAsync("25 cái");
        await Expect(row).ToContainTextAsync("Còn hàng");
    });

    [UiFact]
    public Task F22_alternative_out_of_stock_filter_lists_a_component_without_available_units() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var componentId = await Wf01SystemTests.NewComponentAsync(world, "REUSABLE");
        await Wf01SystemTests.ReceiveAsync(world, componentId, world.ReusableCabinetId, 1);
        var itemId = await DbAsync(db => db.ComponentItems.Where(i => i.ComponentId == componentId).Select(i => i.ItemId).SingleAsync());
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/component-items/{itemId}/retire", new { status = "Retired", reason = "Cháy chip, không sửa được" }));
        var name = await DbAsync(db => db.Components.Where(c => c.ComponentId == componentId).Select(c => c.ComponentName).SingleAsync());

        // Also test consumable split across 2 cabinets with Lab-level reservation making available == 0 (BM04 TC-F-22-SE)
        var consId = await Wf01SystemTests.NewComponentAsync(world, "CONSUMABLE");
        var secondCab = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        await Wf01SystemTests.ReceiveAsync(world, consId, world.ConsumableCabinetId, 3);
        await Wf01SystemTests.ReceiveAsync(world, consId, secondCab, 2);
        var cls = await world.CreateClassAsync();
        var (_, projId) = await cls.SubmittedProjectAsync((consId, 5));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projId));
        var consName = await DbAsync(db => db.Components.Where(c => c.ComponentId == consId).Select(c => c.ComponentName).SingleAsync());

        await LoginAsync(page, "kho01");
        await page.GotoAsync("/reports");
        await Web.SelectAsync(page, "Hiện", "Hết hàng");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Tìm tên, mã linh kiện..." }).First.FillAsync(name);
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = name })).ToContainTextAsync("Hết hàng");
        // Verify 2-cabinet consumable aggregates 3+2=5 once across cabinets and single Lab-level reservation == 5
        await Web.SelectAsync(page, "Hiện", "Tất cả");
        await page.GetByRole(AriaRole.Textbox, new() { Name = "Tìm tên, mã linh kiện..." }).First.FillAsync(consName);
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = consName })).ToContainTextAsync("5 cái");
        var reservedInLab = await DbAsync(db => db.BorrowItems
            .Where(i => i.ComponentId == consId && i.BorrowRequest.RoomId == world.RoomId && (i.BorrowRequest.Status == "Approved" || i.BorrowRequest.Status == "Ready"))
            .SumAsync(i => i.Quantity));
        Assert.Equal(5, reservedInLab);
    });

    private static async Task OpenBorrowReportAsync(IPage page)
    {
        await page.GotoAsync("/reports");
        var tab = page.GetByRole(AriaRole.Tab, new() { Name = "Mượn trả" });
        if (await tab.GetAttributeAsync("aria-selected") != "true")
            await tab.ClickAsync();
    }

    private Task<string> ClassCodeAsync(Guid classId)
        => DbAsync(db => db.Classes.Where(c => c.ClassId == classId).Select(c => c.ClassCode).SingleAsync());
}
