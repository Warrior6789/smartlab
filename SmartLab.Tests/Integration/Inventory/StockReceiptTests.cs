using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Inventory;

/// <summary>MF1: a stock receipt adds stock and writes the ledger; cancelling it takes the stock back out.</summary>
[Collection(ApiCollection.Name)]
public class StockReceiptTests
{
    private readonly ApiFactory _factory;

    public StockReceiptTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static Task<ApiResult> ReceiveAsync(LabWorld world, string invoiceNumber, int resistors, int arduinos, DateTime? invoiceDate = null)
    {
        var items = new List<object>();
        if (resistors > 0)
            items.Add(new { componentId = world.ResistorId, cabinetId = world.ConsumableCabinetId, quantity = resistors, unitPrice = 500m });
        if (arduinos > 0)
            items.Add(new { componentId = world.ArduinoId, cabinetId = world.ReusableCabinetId, quantity = arduinos, unitPrice = 250000m });

        return Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber,
            invoiceDate = invoiceDate ?? DateTime.UtcNow.Date,
            items,
        });
    }

    private Task<int> ResistorsAsync(LabWorld world)
        => TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.ComponentId == world.ResistorId && s.CabinetId == world.ConsumableCabinetId)
            .Select(s => s.Quantity)
            .FirstOrDefaultAsync());

    private Task<int> ArduinoUnitsAsync(LabWorld world)
        => TestDb.ReadAsync(_factory, db => db.ComponentItems.CountAsync(i => i.ComponentId == world.ArduinoId));

    [Fact]
    public async Task Receipt_adds_stock_units_and_ledger_rows()
    {
        var world = await _factory.WorldAsync();
        var resistors = await ResistorsAsync(world);
        var units = await ArduinoUnitsAsync(world);

        var receipt = await Api.OkAsync(ReceiveAsync(world, $"HD-{LabWorld.Next()}", 50, 3));
        var receiptId = Api.Id(receipt, "receiptId");

        Assert.Equal(resistors + 50, await ResistorsAsync(world));
        Assert.Equal(units + 3, await ArduinoUnitsAsync(world));
        var ledger = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.ReceiptId == receiptId && t.Type == "Receipt")
            .SumAsync(t => t.QuantityChange));
        Assert.Equal(53, ledger);
    }

    [Fact]
    public async Task Same_invoice_of_the_same_supplier_is_refused()
    {
        var world = await _factory.WorldAsync();
        var invoice = $"HD-{LabWorld.Next()}";
        await Api.OkAsync(ReceiveAsync(world, invoice, 5, 0));

        var again = await ReceiveAsync(world, invoice, 5, 0);

        Assert.Equal(HttpStatusCode.Conflict, again.Status);
    }

    [Fact]
    public async Task Invoice_date_in_the_future_is_refused()
    {
        var world = await _factory.WorldAsync();

        var result = await ReceiveAsync(world, $"HD-{LabWorld.Next()}", 5, 0, DateTime.UtcNow.AddDays(3));

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task Reusable_line_in_a_consumable_cabinet_is_refused()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId = world.ArduinoId, cabinetId = world.ConsumableCabinetId, quantity = 1, unitPrice = 1000m } },
        });

        Assert.True((int)result.Status is 400 or 409, result.ToString());
    }

    [Fact]
    public async Task Cancel_needs_a_reason_and_takes_the_stock_back()
    {
        var world = await _factory.WorldAsync();
        var before = await ResistorsAsync(world);
        var receipt = await Api.OkAsync(ReceiveAsync(world, $"HD-{LabWorld.Next()}", 20, 0));
        var receiptId = Api.Id(receipt, "receiptId");

        var empty = await Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel", new { reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, empty.Status);

        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel", new { reason = "Nhập nhầm" }));

        Assert.Equal(before, await ResistorsAsync(world));
        var cancelRows = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .CountAsync(t => t.ReceiptId == receiptId && t.Type == "ReceiptCancel"));
        Assert.True(cancelRows > 0);
    }
}
