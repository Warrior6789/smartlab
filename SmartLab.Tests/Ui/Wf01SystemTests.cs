using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;
using static Microsoft.Playwright.Assertions;

namespace SmartLab.Tests.Ui;

/// <summary>WF-01 lab and stock setup, through the web app (main and alternative flow of F-13, F-02, F-03, F-04).</summary>
[Collection(UiCollection.Name)]
public class Wf01SystemTests(UiFixture ui) : UiTest(ui)
{
    private const string Lab = "LAB-01 · Phòng IoT 1";

    [UiFact]
    public Task F13_main_inventory_manager_adds_a_cabinet_and_it_gets_a_code_of_the_lab() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var name = $"Tủ hệ thống {LabWorld.Next()}";

        await LoginAsync(page, "kho01");
        await page.GotoAsync("/class-setup/admin/cabinets");
        await page.GetByRole(AriaRole.Button, new() { Name = "Thêm", Exact = true }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Thêm tủ mới" });
        await dialog.GetByLabel("Tên tủ").FillAsync(name);
        await Web.SelectAsync(dialog, "Phòng lab chứa tủ", Lab);
        await Web.SelectAsync(dialog, "Loại tủ", "Tiêu hao (vật tư đếm số lượng)");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Tạo mới" }).ClickAsync();

        await Expect(dialog).ToBeHiddenAsync();
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = name });
        await Expect(row).ToContainTextAsync(new Regex(@"LAB-01-T\d+"));
        var cabinet = await DbAsync(db => db.StorageCabinets.SingleAsync(c => c.CabinetName == name));
        Assert.Equal(world.RoomId, cabinet.RoomId);
        Assert.Equal("CONSUMABLE", cabinet.TrackingType);
        Assert.Equal("ACTIVE", cabinet.Status.ToUpperInvariant());
        Assert.Matches(@"^LAB-01-T\d+$", cabinet.CabinetCode);
        await Expect(row).ToContainTextAsync("Đang hoạt động");
    });

    [UiFact]
    public Task F13_alternative_empty_cabinet_is_renamed_and_closed() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var oldName = await DbAsync(db => db.StorageCabinets.Where(c => c.CabinetId == cabinetId).Select(c => c.CabinetName).SingleAsync());
        var newName = $"Tủ đổi tên {LabWorld.Next()}";

        await LoginAsync(page, "kho01");
        await page.GotoAsync("/class-setup/admin/cabinets");
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = oldName }).GetByRole(AriaRole.Button, new() { Name = "Sửa" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Cập nhật tủ" });
        await dialog.GetByLabel("Tên tủ").FillAsync(newName);
        await Web.SelectAsync(dialog, "Trạng thái", "Ngừng hoạt động");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Cập nhật" }).ClickAsync();

        await Expect(dialog).ToBeHiddenAsync();
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = newName })).ToContainTextAsync("Ngừng hoạt động");
        var cabinet = await DbAsync(db => db.StorageCabinets.SingleAsync(c => c.CabinetId == cabinetId));
        Assert.Equal(newName, cabinet.CabinetName);
        Assert.NotEqual("ACTIVE", cabinet.Status.ToUpperInvariant());
    });

    [UiFact]
    public Task F02_main_inventory_manager_declares_a_high_value_component() => RunAsync(async page =>
    {
        var name = $"Raspberry Pi hệ thống {LabWorld.Next()}";

        await LoginAsync(page, "kho01");
        await page.GotoAsync("/class-setup/admin/components/new");
        await page.GetByLabel("Tên linh kiện").FillAsync(name);
        await Web.SelectAsync(page, "Danh mục", "Linh kiện cơ bản");
        await Web.SelectAsync(page, "Loại quản lý", "Giá trị cao (có Serial & Bảo hành)");
        await page.GetByLabel("Tồn tối thiểu").FillAsync("0");
        await Web.SelectAsync(page, "Thuộc lab", Lab);
        await page.Keyboard.PressAsync("Escape");
        await page.GetByRole(AriaRole.Button, new() { Name = "Lưu linh kiện" }).ClickAsync();

        await Expect(page).Not.ToHaveURLAsync(new Regex("/components/new$"));
        var component = await DbAsync(db => db.Components.Include(c => c.Category).SingleAsync(c => c.ComponentName == name));
        Assert.Equal("HIGH_VALUE", component.TrackingType);
        Assert.Equal("Linh kiện cơ bản", component.Category.CategoryName);
        Assert.False(string.IsNullOrWhiteSpace(component.ComponentCode));
        Assert.True(component.IsActive);
        var world = await WorldAsync();
        Assert.True(await DbAsync(db => db.LabRoomComponents.AnyAsync(l => l.ComponentId == component.ComponentId && l.RoomId == world.RoomId)));
        // Reopen persisted record in Web UI to verify saved details & category (BM04 TC-F-02-SM)
        await page.GotoAsync($"/class-setup/admin/components/{component.ComponentId}/edit");
        await Expect(page.GetByLabel("Tên linh kiện")).ToHaveValueAsync(name);
        await Expect(page.GetByText("Linh kiện cơ bản").First).ToBeVisibleAsync();
    });

    [UiFact]
    public Task F02_alternative_component_is_edited_and_saved() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var componentId = await NewComponentAsync(world, "CONSUMABLE");
        var oldName = await ComponentNameAsync(componentId);
        var newName = $"Tụ điện sửa {LabWorld.Next()}";

        await LoginAsync(page, "kho01");
        await page.GotoAsync($"/class-setup/admin/components/{componentId}/edit");
        await Expect(page.GetByLabel("Tên linh kiện")).ToHaveValueAsync(oldName);
        await page.GetByLabel("Tên linh kiện").FillAsync(newName);
        await page.GetByLabel("Tồn tối thiểu").FillAsync("15");
        await page.GetByRole(AriaRole.Button, new() { Name = "Lưu thay đổi" }).ClickAsync();

        await Expect(page).Not.ToHaveURLAsync(new Regex("/edit$"));
        var component = await DbAsync(db => db.Components.SingleAsync(c => c.ComponentId == componentId));
        Assert.Equal(newName, component.ComponentName);
        Assert.Equal(15, component.MinStock);
    });

    [UiFact]
    public Task F03_main_receipt_adds_consumables_to_the_chosen_cabinet() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var componentId = await NewComponentAsync(world, "CONSUMABLE");
        var componentName = await ComponentNameAsync(componentId);

        await LoginAsync(page, "kho01");
        await OpenReceiptAsync(page, $"HD-UI-{LabWorld.Next()}");
        await FillLineAsync(page, componentName, "40", "Tủ tiêu hao", price: "1500");
        await page.GetByRole(AriaRole.Button, new() { Name = "Lưu và nhập kho" }).ClickAsync();
        await Web.ConfirmIfAskedAsync(page);

        await EventuallyAsync(() => DbAsync(db => db.ConsumableStocks
            .Where(s => s.ComponentId == componentId && s.CabinetId == world.ConsumableCabinetId).SumAsync(s => s.Quantity)), 40);
        // Verify linked Receipt ledger transaction (BM04 TC-F-03-SM)
        var receiptTx = await DbAsync(db => db.InventoryTransactions
            .Where(t => t.ComponentId == componentId && t.CabinetId == world.ConsumableCabinetId && t.Type == "Receipt" && t.ReceiptId != null)
            .SumAsync(t => t.QuantityChange));
        Assert.Equal(40, receiptTx);
    });

    [UiFact]
    public Task F03_alternative_donated_reusable_components_become_units() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var componentId = await NewComponentAsync(world, "REUSABLE");
        var componentName = await ComponentNameAsync(componentId);

        await LoginAsync(page, "kho01");
        await OpenReceiptAsync(page, $"HD-TANG-{LabWorld.Next()}");
        await FillLineAsync(page, componentName, "2", "Tủ tái sử dụng", price: null);
        await page.GetByRole(AriaRole.Button, new() { Name = "Lưu và nhập kho" }).ClickAsync();
        await Web.ConfirmIfAskedAsync(page);

        await EventuallyAsync(() => DbAsync(db => db.ComponentItems
            .CountAsync(i => i.ComponentId == componentId && i.CabinetId == world.ReusableCabinetId)), 2);
        var items = await DbAsync(db => db.ComponentItems.Where(i => i.ComponentId == componentId).ToListAsync());
        Assert.Equal(2, items.Select(i => i.ItemCode).Distinct().Count());
        Assert.All(items, i => Assert.True(i.PurchasePrice is null or 0m));
        Assert.All(items, i => Assert.NotNull(i.ReceiptItemId));
        Assert.Equal(2, await DbAsync(db => db.InventoryTransactions
            .Where(t => t.ComponentId == componentId && t.CabinetId == world.ReusableCabinetId && t.Type == "Receipt" && t.ReceiptId != null)
            .SumAsync(t => t.QuantityChange)));
        // Also receive same reusable component into a second compatible cabinet (BM04 TC-F-03-SE)
        var secondCabinet = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        await ReceiveAsync(world, componentId, secondCabinet, 1);
        Assert.Equal(3, await DbAsync(db => db.ComponentItems.CountAsync(i => i.ComponentId == componentId)));
        Assert.Equal(2, await DbAsync(db => db.ComponentItems.Where(i => i.ComponentId == componentId).Select(i => i.CabinetId).Distinct().CountAsync()));
    });

    [UiFact]
    public Task F04_main_lab_staff_moves_consumables_to_another_cabinet() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var componentId = await NewComponentAsync(world, "CONSUMABLE");
        await ReceiveAsync(world, componentId, world.ConsumableCabinetId, 30);
        var targetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var targetName = await DbAsync(db => db.StorageCabinets.Where(c => c.CabinetId == targetId).Select(c => c.CabinetName).SingleAsync());
        var componentName = await ComponentNameAsync(componentId);

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync($"/class-setup/admin/cabinets/{world.ConsumableCabinetId}");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Vật tư tiêu hao" }).ClickAsync();
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = componentName }).GetByRole(AriaRole.Button, new() { Name = "Chuyển tủ" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await Web.SelectAsync(dialog, "Chuyển đến tủ", targetName);
        await dialog.GetByLabel("Số lượng chuyển").FillAsync("12");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Chuyển tủ" }).ClickAsync();

        await Expect(dialog).ToBeHiddenAsync();
        var srcQty = await StockAsync(componentId, world.ConsumableCabinetId);
        var dstQty = await StockAsync(componentId, targetId);
        Assert.Equal(18, srcQty);
        Assert.Equal(12, dstQty);
        Assert.Equal(30, srcQty + dstQty);
        Assert.True(await DbAsync(db => db.InventoryTransactions.AnyAsync(t => t.ComponentId == componentId && t.CabinetId == targetId && t.QuantityChange == 12)));
    });

    [UiFact]
    public Task F04_alternative_lab_staff_moves_one_unit_between_reusable_cabinets() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var componentId = await NewComponentAsync(world, "REUSABLE");
        await ReceiveAsync(world, componentId, world.ReusableCabinetId, 1);
        var item = await DbAsync(db => db.ComponentItems.SingleAsync(i => i.ComponentId == componentId));
        var targetId = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var targetName = await DbAsync(db => db.StorageCabinets.Where(c => c.CabinetId == targetId).Select(c => c.CabinetName).SingleAsync());

        await LoginAsync(page, "labstaff01");
        await page.GotoAsync($"/class-setup/admin/cabinets/{world.ReusableCabinetId}");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Từng thiết bị" }).ClickAsync();
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = item.ItemCode }).GetByRole(AriaRole.Button, new() { Name = "Chuyển tủ" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await Web.SelectAsync(dialog, "Tủ đích", targetName);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Chuyển tủ" }).ClickAsync();

        await Expect(dialog).ToBeHiddenAsync();
        await EventuallyAsync(() => DbAsync(db => db.ComponentItems.Where(i => i.ItemId == item.ItemId).Select(i => i.CabinetId).SingleAsync()), targetId);
        Assert.Equal(0, await DbAsync(db => db.ComponentItems.CountAsync(i => i.ItemId == item.ItemId && i.CabinetId == world.ReusableCabinetId)));
        Assert.True(await DbAsync(db => db.InventoryTransactions.AnyAsync(t => t.ItemId == item.ItemId && t.CabinetId == targetId)));
    });

    private async Task OpenReceiptAsync(IPage page, string invoice)
    {
        await page.GotoAsync("/class-setup/admin/stock-inwards");
        await Web.SelectAsync(page, "Lab nhận hàng", Lab);
        await page.GetByLabel("Nhà cung cấp").FillAsync("Công ty Linh kiện Hệ thống");
        await page.GetByLabel("Số hóa đơn / Chứng từ").FillAsync(invoice);
        await page.GetByLabel("Ngày xuất hóa đơn").FillAsync(LabWorld.VietnamToday().ToString("yyyy-MM-dd"));
    }

    /// <summary>Fills the first line of the receipt; without a price the line is a donation.</summary>
    private static async Task FillLineAsync(IPage page, string componentName, string quantity, string cabinet, string? price)
    {
        var row = page.GetByRole(AriaRole.Row).Filter(new() { Has = page.GetByLabel("Tủ cất") }).First;
        await row.GetByLabel("Linh kiện").FillAsync(componentName);
        await page.GetByRole(AriaRole.Option).Filter(new() { HasText = componentName }).First.ClickAsync();
        await row.GetByLabel("SL").FillAsync(quantity);
        if (price == null)
            await row.GetByLabel("Cho tặng / Tài trợ (0₫)").CheckAsync();
        else
            await row.GetByLabel("Đơn giá (VNĐ)").FillAsync(price);
        await Web.SelectAsync(row, "Tủ cất", cabinet);
    }

    private Task<int> StockAsync(Guid componentId, Guid cabinetId)
        => DbAsync(db => db.ConsumableStocks.Where(s => s.ComponentId == componentId && s.CabinetId == cabinetId).SumAsync(s => s.Quantity));

    private Task<string> ComponentNameAsync(Guid componentId)
        => DbAsync(db => db.Components.Where(c => c.ComponentId == componentId).Select(c => c.ComponentName).SingleAsync());

    /// <summary>New component of the lab with its own name, so its stock belongs to this test only.</summary>
    internal static async Task<Guid> NewComponentAsync(LabWorld world, string trackingType)
    {
        var resistor = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/components/{world.ResistorId}"));
        var component = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/components", new
        {
            categoryId = Api.Id(resistor, "categoryId"),
            componentName = $"Linh kiện hệ thống {LabWorld.Next()}",
            trackingType,
            unit = "cái",
            minStock = 0,
            roomIds = new[] { world.RoomId },
        }));
        return Api.Id(component, "componentId");
    }

    internal static Task ReceiveAsync(LabWorld world, Guid componentId, Guid cabinetId, int quantity)
        => Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new object[] { new { componentId, cabinetId, quantity, unitPrice = 1000m } },
        }));
}
