using System.Net;
using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Inventory;

/// <summary>MF11: lab staff count a cabinet, stock only changes when an inventory manager (not the counter) approves.</summary>
[Collection(ApiCollection.Name)]
public class InventoryAuditTests
{
    private readonly ApiFactory _factory;

    public InventoryAuditTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private Task<int> ResistorsAsync(LabWorld world, Guid cabinetId)
        => TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.ComponentId == world.ResistorId && s.CabinetId == cabinetId)
            .Select(s => s.Quantity)
            .FirstOrDefaultAsync());

    /// <summary>Lab staff count a fresh cabinet of 20 resistors and find 19.</summary>
    private static async Task<Guid> CountOneMissingAsync(LabWorld world, Guid cabinetId)
    {
        var audit = await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId }));
        var auditId = Api.Id(audit, "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = world.ResistorId, countedQuantity = 19 } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        }));
        return auditId;
    }

    [Fact]
    public async Task Stock_changes_only_after_approval()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 20);

        var auditId = await CountOneMissingAsync(world, cabinetId);

        Assert.Equal(20, await ResistorsAsync(world, cabinetId));
        var submitted = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}"));
        Assert.Equal("Submitted", Api.Text(submitted, "status"));

        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Đã đối chiếu" }));

        Assert.Equal(19, await ResistorsAsync(world, cabinetId));
        var adjust = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.AuditId == auditId && t.Type == "Adjust")
            .SumAsync(t => t.QuantityChange));
        Assert.Equal(-1, adjust);
    }

    [Fact]
    public async Task Lab_staff_cannot_approve_a_count()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 20);
        var auditId = await CountOneMissingAsync(world, cabinetId);

        var result = await Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/approve", new { });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
        Assert.Equal(20, await ResistorsAsync(world, cabinetId));
    }

    [Fact]
    public async Task Second_count_of_the_same_cabinet_waits()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 20);
        await CountOneMissingAsync(world, cabinetId);

        var result = await Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
    }

    [Fact]
    public async Task Recount_needs_a_reason()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 20);
        var auditId = await CountOneMissingAsync(world, cabinetId);

        var empty = await Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/recount", new { reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, empty.Status);

        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/recount", new { reason = "Đếm lại tủ T01" }));
        var audit = await Api.OkAsync(Api.GetAsync(world.LabStaff, $"/api/inventory-audits/{auditId}"));
        Assert.Equal("InProgress", Api.Text(audit, "status"));
    }
}
