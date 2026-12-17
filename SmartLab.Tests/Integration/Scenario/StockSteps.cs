using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Integration.Scenario;

/// <summary>Fresh stock for one test, so tests never fight over the same unit or cabinet.</summary>
public static class StockSteps
{
    /// <summary>One new Arduino unit received into the reusable cabinet; returns its item id.</summary>
    public static async Task<Guid> ReceiveArduinoUnitAsync(ApiFactory factory, LabWorld world)
    {
        var receipt = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId = world.ArduinoId, cabinetId = world.ReusableCabinetId, quantity = 1, unitPrice = 1000m } },
        }));
        var receiptId = Api.Id(receipt, "receiptId");
        return await TestDb.ReadAsync(factory, db => db.ComponentItems
            .Where(i => db.StockReceiptItems.Any(r => r.ReceiptItemId == i.ReceiptItemId && r.ReceiptId == receiptId))
            .Select(i => i.ItemId)
            .SingleAsync());
    }

    /// <summary>A new cabinet of the lab; consumable cabinets get the given number of resistors.</summary>
    public static async Task<Guid> NewCabinetAsync(LabWorld world, string trackingType, int resistors = 0)
    {
        var cabinet = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/cabinets",
            new { cabinetName = $"Tủ {LabWorld.Next()}", roomId = world.RoomId, trackingType }));
        var cabinetId = Api.Id(cabinet, "cabinetId");
        if (resistors > 0)
        {
            await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
            {
                supplierName = "Công ty Linh kiện Test",
                invoiceNumber = $"HD-{LabWorld.Next()}",
                invoiceDate = DateTime.UtcNow.Date,
                items = new[] { new { componentId = world.ResistorId, cabinetId, quantity = resistors, unitPrice = 500m } },
            }));
        }

        return cabinetId;
    }
}
