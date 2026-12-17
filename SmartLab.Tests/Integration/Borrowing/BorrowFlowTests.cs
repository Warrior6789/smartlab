using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Borrowing;

/// <summary>MF3 → MF6 end to end on the real API and database: register, approve, hand over, return.</summary>
[Collection(ApiCollection.Name)]
public class BorrowFlowTests
{
    private readonly ApiFactory _factory;

    public BorrowFlowTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private Task<int> ConsumableStockAsync(Guid componentId, Guid cabinetId)
        => TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.ComponentId == componentId && s.CabinetId == cabinetId)
            .Select(s => s.Quantity)
            .FirstOrDefaultAsync());

    [Fact]
    public async Task Project_goes_from_registration_to_full_return()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 10), (world.ArduinoId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        Assert.Equal("Pending", await BorrowSteps.StatusAsync(student.Client, requestId));

        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId, "Lab chỉ cấp 8 điện trở", (world.ResistorId, 8)));
        var approved = await BorrowSteps.DetailAsync(student.Client, requestId);
        Assert.Equal("Approved", Api.Text(approved, "status"));
        var resistorLine = Api.Field(approved, "items").EnumerateArray().Single(i => Api.Id(i, "componentId") == world.ResistorId);
        Assert.Equal(8, Api.Field(resistorLine, "quantity").GetInt32());

        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        Assert.Equal("Ready", await BorrowSteps.StatusAsync(student.Client, requestId));

        var resistorsBefore = await ConsumableStockAsync(world.ResistorId, world.ConsumableCabinetId);
        _factory.CardChecker.StudentCodeOnCard = student.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        Assert.Equal("Match", Api.Text(photo, "aiResult"));
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));

        Assert.Equal("Borrowing", await BorrowSteps.StatusAsync(student.Client, requestId));
        Assert.Equal(resistorsBefore - 8, await ConsumableStockAsync(world.ResistorId, world.ConsumableCabinetId));
        var borrowRows = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .CountAsync(t => t.BorrowRequestId == requestId && t.Type == "Borrow"));
        Assert.True(borrowRows >= 2, $"Expected ledger rows for the handover, got {borrowRows}");

        var slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, student.Client, requestId);
        await Api.OkAsync(BorrowSteps.ReturnAllAsync(world, requestId, slipId));

        Assert.Equal("Returned", await BorrowSteps.StatusAsync(student.Client, requestId));
        Assert.Equal(resistorsBefore, await ConsumableStockAsync(world.ResistorId, world.ConsumableCabinetId));
        var borrowedUnits = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .CountAsync(i => i.Status == "Borrowed"
                             && db.BorrowItems.Any(b => b.BorrowRequestId == requestId && b.ComponentItemId == i.ItemId)));
        Assert.Equal(0, borrowedUnits);
        var slip = await Api.OkAsync(Api.GetAsync(student.Client, $"/api/return-slips/{slipId}"));
        Assert.Equal("Completed", Api.Text(slip, "status"));
    }

    [Fact]
    public async Task Handover_without_matching_card_needs_a_reason()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 1));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));

        _factory.CardChecker.StudentCodeOnCard = "SE999999";
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        var result = await BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId"));

        Assert.Equal("Mismatch", Api.Text(photo, "aiResult"));
        Assert.Equal(400, (int)result.Status);
        Assert.Equal("Ready", await BorrowSteps.StatusAsync(student.Client, requestId));
    }

    [Fact]
    public async Task Return_needs_an_approved_slip()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = student.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));

        var returnPhoto = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Return");
        var item = Api.Field(await BorrowSteps.DetailAsync(world.LabStaff, requestId), "items")[0];
        var result = await Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/return", new
        {
            photoId = Api.Id(returnPhoto, "photoId"),
            cabinetId = world.ConsumableCabinetId,
            lines = new[] { new { borrowItemId = Api.Id(item, "borrowItemId"), returnedQuantity = 2 } },
        });

        Assert.Equal(400, (int)result.Status);
        Assert.Equal("Chỉ nhận trả theo phiếu trả của sinh viên đã được lab duyệt", result.Message);
    }

    [Fact]
    public async Task Student_can_cancel_before_the_lab_hands_over()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 3));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));

        await Api.OkAsync(Api.PostAsync(student.Client, $"/api/borrow-requests/{requestId}/cancel", new { reason = "Đổi đề tài" }));

        Assert.Equal("Cancelled", await BorrowSteps.StatusAsync(student.Client, requestId));
    }
}
