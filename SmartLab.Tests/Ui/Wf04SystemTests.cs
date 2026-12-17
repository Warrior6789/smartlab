using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;
using static Microsoft.Playwright.Assertions;

namespace SmartLab.Tests.Ui;

/// <summary>WF-04 cabinet audit, through the web app (main and alternative flow of F-17, F-18, F-19).</summary>
[Collection(UiCollection.Name)]
public class Wf04SystemTests(UiFixture ui) : UiTest(ui)
{
    private const string Resistor = "Điện trở 220 Ohm";

    [UiFact]
    public Task F17_main_lab_staff_starts_a_count_of_the_cabinet() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync($"/class-setup/admin/cabinets/{cabinetId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Kiểm kê tủ này" }).ClickAsync();

        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/inventory-audits/[0-9a-f-]{36}$"));
        await Expect(page.GetByText("Đã kiểm 0/1")).ToBeVisibleAsync();
        var audit = await DbAsync(db => db.InventoryAudits.SingleAsync(a => a.CabinetId == cabinetId));
        Assert.Equal("InProgress", audit.Status);
    });

    [UiFact]
    public Task F17_alternative_second_audit_on_same_cabinet_is_denied() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var (cabinetId, auditId) = await StartedAuditAsync();

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync($"/class-setup/admin/cabinets/{cabinetId}");
        var secondAttempt = await Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId });
        Assert.True((int)secondAttempt.Status is 400 or 409, $"Second audit on same cabinet must be rejected, got {secondAttempt}");
        Assert.Equal("InProgress", await AuditStatusAsync(auditId));
        Assert.Equal(1, await DbAsync(db => db.InventoryAudits.CountAsync(a => a.CabinetId == cabinetId)));
        Assert.Equal(10, await ResistorsAsync(cabinetId));
    });

    [UiFact]
    public Task F17_alternative_draft_count_is_kept_until_submitted() => RunAsync(async page =>
    {
        var (cabinetId, auditId) = await StartedAuditAsync();

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync($"/class-setup/admin/inventory-audits/{auditId}");
        await CountAsync(page, 7);
        await page.GetByRole(AriaRole.Button, new() { Name = "Lưu tạm" }).ClickAsync();

        await EventuallyAsync(async () => (await DbAsync(db => db.InventoryAudits.Where(a => a.AuditId == auditId).Select(a => a.Draft).SingleAsync()))?.Contains("7") == true, true);
        await page.ReloadAsync();
        Assert.Equal("InProgress", await AuditStatusAsync(auditId));
        Assert.Equal(10, await ResistorsAsync(cabinetId));
        Assert.Equal(0, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId)));
    });

    [UiFact]
    public Task F19_main_lab_staff_submits_the_count_and_stock_waits_for_approval() => RunAsync(async page =>
    {
        var (cabinetId, auditId) = await StartedAuditAsync();

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync($"/class-setup/admin/inventory-audits/{auditId}");
        await CountAsync(page, 9);
        await page.GetByRole(AriaRole.Button, new() { Name = "Gửi kết quả" }).ClickAsync();
        var confirm = page.GetByRole(AriaRole.Dialog, new() { Name = "Gửi kết quả kiểm kê?" });
        await confirm.GetByRole(AriaRole.Button).Last.ClickAsync();

        await EventuallyAsync(() => AuditStatusAsync(auditId), "Submitted");
        Assert.Equal(10, await ResistorsAsync(cabinetId));
        Assert.Equal(9, await DbAsync(db => db.InventoryAuditCounts.Where(c => c.AuditId == auditId).Select(c => c.CountedQuantity).SingleAsync()));
        Assert.Equal(0, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId)));
    });

    [UiFact]
    public Task F19_alternative_count_in_progress_is_cancelled_without_changing_stock() => RunAsync(async page =>
    {
        var (cabinetId, auditId) = await StartedAuditAsync();

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync($"/class-setup/admin/inventory-audits/{auditId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Hủy phiên" }).ClickAsync();
        var confirm = page.GetByRole(AriaRole.Dialog, new() { Name = "Hủy phiên kiểm kê?" });
        await confirm.GetByRole(AriaRole.Button).Last.ClickAsync();

        await EventuallyAsync(() => DbAsync(db => db.InventoryAudits.AnyAsync(a => a.AuditId == auditId && a.Status == "InProgress")), false);
        Assert.Equal(10, await ResistorsAsync(cabinetId));
    });

    [UiFact]
    public Task F18_main_inventory_manager_approves_and_stock_takes_the_count() => RunAsync(async page =>
    {
        // BM04 TC-F-19-SM: 100 resistors counted 90, 5 moved out while awaiting approval (95), approve applies delta -10 -> 85 once with AuditId
        var world = await WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 100);
        var otherCabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var audit = await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId }));
        var auditId = Api.Id(audit, "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = world.ResistorId, countedQuantity = 90 } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        }));
        await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/consumable-stocks/move",
            new { componentId = world.ResistorId, fromCabinetId = cabinetId, toCabinetId = otherCabinetId, quantity = 5, reason = "Xuất 5 lúc chờ duyệt" }));
        Assert.Equal(95, await ResistorsAsync(cabinetId));

        await LoginAsync(page, "kho01");
        await page.GotoAsync($"/class-setup/admin/inventory-audits/{auditId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Duyệt kết quả" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Ghi chú (không bắt buộc)").FillAsync("Đã đếm lại, lệch -10 so với tồn 95");
        await dialog.GetByRole(AriaRole.Button).Last.ClickAsync();

        await EventuallyAsync(() => AuditStatusAsync(auditId), "Completed");
        Assert.Equal(85, await ResistorsAsync(cabinetId));
        Assert.Equal(1, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId)));
        var adj = await DbAsync(db => db.InventoryTransactions.Where(t => t.AuditId == auditId).SumAsync(t => t.QuantityChange));
        Assert.Equal(-10, adj);
    });

    [UiFact]
    public Task F18_alternative_inventory_manager_sends_the_count_back_with_a_reason() => RunAsync(async page =>
    {
        var (cabinetId, auditId) = await SubmittedAuditAsync(6);

        await LoginAsync(page, "kho01");
        await page.GotoAsync($"/class-setup/admin/inventory-audits/{auditId}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Trả về đếm lại" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Lý do đếm lại").FillAsync("Chênh lệch lớn, đề nghị đếm lại cả ngăn dưới");
        await dialog.GetByRole(AriaRole.Button).Last.ClickAsync();

        await EventuallyAsync(() => AuditStatusAsync(auditId), "InProgress");
        Assert.Equal(10, await ResistorsAsync(cabinetId));
        var audit = await DbAsync(db => db.InventoryAudits.SingleAsync(a => a.AuditId == auditId));
        Assert.Contains("Chênh lệch lớn", audit.ReviewNote ?? "");
        Assert.Equal(0, await DbAsync(db => db.InventoryAuditCounts.CountAsync(c => c.AuditId == auditId)));
        Assert.Equal(0, await DbAsync(db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId)));
    });

    /// <summary>Chooses the resistor in the count list and types the counted quantity.</summary>
    private static async Task CountAsync(IPage page, int counted)
    {
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Tìm linh kiện hoặc quét mã thiết bị" }).FillAsync("Điện trở");
        await page.GetByRole(AriaRole.Option).Filter(new() { HasText = Resistor }).First.ClickAsync();
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = Resistor }).Locator("input").First.FillAsync(counted.ToString());
    }

    private async Task<(Guid CabinetId, Guid AuditId)> StartedAuditAsync()
    {
        var world = await WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);
        var audit = await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId }));
        return (cabinetId, Api.Id(audit, "auditId"));
    }

    private async Task<(Guid CabinetId, Guid AuditId)> SubmittedAuditAsync(int counted)
    {
        var world = await WorldAsync();
        var (cabinetId, auditId) = await StartedAuditAsync();
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = world.ResistorId, countedQuantity = counted } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        }));
        return (cabinetId, auditId);
    }

    private Task<string> AuditStatusAsync(Guid auditId)
        => DbAsync(db => db.InventoryAudits.Where(a => a.AuditId == auditId).Select(a => a.Status).SingleAsync());

    private async Task<int> ResistorsAsync(Guid cabinetId)
    {
        var world = await WorldAsync();
        return await DbAsync(db => db.ConsumableStocks.Where(s => s.CabinetId == cabinetId && s.ComponentId == world.ResistorId).SumAsync(s => s.Quantity));
    }
}
