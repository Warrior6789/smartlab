using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Inventory;

/// <summary>MF11: moving a unit between cabinets of the lab and retiring a unit.</summary>
[Collection(ApiCollection.Name)]
public class ComponentItemTests
{
    private readonly ApiFactory _factory;

    public ComponentItemTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Lab_staff_moves_a_unit_to_another_cabinet_of_the_lab()
    {
        var world = await _factory.WorldAsync();
        var toCabinetId = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var fromCabinetId = world.ReusableCabinetId;

        await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/component-items/move", new
        {
            componentId = world.ArduinoId,
            fromCabinetId,
            fromStatus = "Available",
            itemIds = new[] { unitId },
            toCabinetId,
        }));

        var now = await TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == unitId).Select(i => i.CabinetId).FirstAsync());
        Assert.Equal(toCabinetId, now);
        var moves = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.ItemId == unitId && t.Type == "Move"));
        Assert.True(moves > 0);
    }

    [Fact]
    public async Task Inventory_manager_cannot_move_units()
    {
        var world = await _factory.WorldAsync();
        var toCabinetId = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);

        var result = await Api.PostAsync(world.Inventory, "/api/component-items/move", new
        {
            componentId = world.ArduinoId,
            fromCabinetId = world.ReusableCabinetId,
            fromStatus = "Available",
            itemIds = new[] { unitId },
            toCabinetId,
        });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    [Fact]
    public async Task Retiring_needs_a_reason_and_writes_the_ledger()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);

        var empty = await Api.PostAsync(world.Inventory, $"/api/component-items/{unitId}/retire", new { status = "Retired", reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, empty.Status);

        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/component-items/{unitId}/retire", new { status = "Retired", reason = "Chập mạch khi kiểm tra" }));

        var status = await TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == unitId).Select(i => i.Status).FirstAsync());
        Assert.Equal("Retired", status);
        var retire = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.ItemId == unitId && t.Type == "Retire"));
        Assert.Equal(1, retire);
    }
}
