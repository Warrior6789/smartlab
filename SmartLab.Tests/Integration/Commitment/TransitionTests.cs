using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartLab.BLL.Services.Inventory;
using SmartLab.DAL.UnitOfWork;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Commitment;

/// <summary>
/// State transitions of the main entities committed at Review 2, including rejected actions.
/// Existing TR method names use the legacy workbook IDs. BM04V14 methods use the current commitment IDs.
/// </summary>
[Collection(ApiCollection.Name)]
public class TransitionTests
{
    private readonly ApiFactory _factory;

    public TransitionTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static Task<ApiResult> ReceiveAsync(LabWorld world, Guid cabinetId, Guid componentId, int quantity)
        => Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-TR-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId, cabinetId, quantity, unitPrice = 500m } },
        });

    private Task<string> ItemStatusAsync(Guid itemId)
        => TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == itemId).Select(i => i.Status).SingleAsync());

    private Task<int> ConsumableQuantityAsync(Guid cabinetId, Guid componentId)
        => TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.CabinetId == cabinetId && s.ComponentId == componentId)
            .Select(s => s.Quantity).FirstOrDefaultAsync());

    private Task<int> CabinetLedgerCountAsync(params Guid[] cabinetIds)
        => TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .CountAsync(t => t.CabinetId.HasValue && cabinetIds.Contains(t.CabinetId.Value)));

    [Fact]
    public async Task BM04V14_TR04_completed_receipt_cannot_be_cancelled_after_stock_is_moved()
    {
        var world = await _factory.WorldAsync();
        var source = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var destination = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var receipt = await Api.OkAsync(ReceiveAsync(world, source, world.ResistorId, 40));
        var receiptId = Api.Id(receipt, "receiptId");
        Assert.Equal("Completed", Api.Text(receipt, "status"));

        await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/consumable-stocks/move",
            new { componentId = world.ResistorId, fromCabinetId = source, toCabinetId = destination, quantity = 12, reason = "Sắp xếp tủ" }));
        var ledgerBefore = await CabinetLedgerCountAsync(source, destination);

        var cancelled = await Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel",
            new { reason = "Muốn hủy sau khi đã chuyển tủ" });

        Assert.Equal(HttpStatusCode.BadRequest, cancelled.Status);
        var saved = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/stock-receipts/{receiptId}"));
        Assert.Equal("Completed", Api.Text(saved, "status"));
        Assert.Equal(28, await ConsumableQuantityAsync(source, world.ResistorId));
        Assert.Equal(12, await ConsumableQuantityAsync(destination, world.ResistorId));
        Assert.Equal(ledgerBefore, await CabinetLedgerCountAsync(source, destination));
    }

    // ---------------------------------------------------------------- WF-01: receipts, units, Cabinets

    [Fact]
    public async Task TR01_receipt_is_created_as_completed()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");

        var receipt = await Api.OkAsync(ReceiveAsync(world, cabinetId, world.ResistorId, 40));

        Assert.Equal("Completed", Api.Text(receipt, "status"));
    }

    [Fact]
    public async Task TR02_completed_receipt_becomes_cancelled_and_takes_its_stock_back()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var receiptId = Api.Id(await Api.OkAsync(ReceiveAsync(world, cabinetId, world.ResistorId, 40)), "receiptId");

        var cancelled = await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel", new { reason = "Nhập nhầm tủ" }));

        Assert.Equal("Cancelled", Api.Text(cancelled, "status"));
        var stock = await TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.CabinetId == cabinetId && s.ComponentId == world.ResistorId).Select(s => s.Quantity).FirstOrDefaultAsync());
        Assert.Equal(0, stock);
    }

    [Fact]
    public async Task TR03_cancelled_receipt_cannot_be_cancelled_again()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var receiptId = Api.Id(await Api.OkAsync(ReceiveAsync(world, cabinetId, world.ResistorId, 40)), "receiptId");
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel", new { reason = "Nhập nhầm tủ" }));

        var again = await Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel", new { reason = "Lần hai" });

        Assert.Equal(HttpStatusCode.Conflict, again.Status);
    }

    [Fact]
    public async Task TR04_received_unit_starts_available_and_can_be_retired()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        Assert.Equal("Available", await ItemStatusAsync(unitId));

        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/component-items/{unitId}/retire", new { status = "Retired", reason = "Hỏng chân nguồn" }));

        Assert.Equal("Retired", await ItemStatusAsync(unitId));
    }

    [Fact]
    public async Task TR05_cabinet_holding_stock_cannot_become_inactive()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);

        var result = await Api.PutAsync(world.Admin, $"/api/cabinets/{cabinetId}",
            new { cabinetName = "Tủ đóng", roomId = world.RoomId, status = "Inactive" });

        Assert.True((int)result.Status >= 400, $"Closing a cabinet with stock must fail, got {result}");
        var status = await TestDb.ReadAsync(_factory, db => db.StorageCabinets.Where(c => c.CabinetId == cabinetId).Select(c => c.Status).SingleAsync());
        Assert.Equal("Active", status);
    }

    // ---------------------------------------------------------------- WF-02: semester and enrollment

    [Fact]
    public async Task TR06_inactive_semester_becomes_active()
    {
        var world = await _factory.WorldAsync();
        var start = LabWorld.VietnamToday().AddDays(200 + LabWorld.Next());
        var semester = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/semesters", new { startDate = start, endDate = start.AddDays(90) }));
        var id = Api.Id(semester, "semesterId");
        var closed = await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/semesters/{id}", new { startDate = start, endDate = start.AddDays(90), isActive = false }));
        Assert.False(Api.Field(closed, "isActive").GetBoolean());

        var activated = await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/semesters/{id}", new { startDate = start, endDate = start.AddDays(90), isActive = true }));

        Assert.True(Api.Field(activated, "isActive").GetBoolean());
    }

    [Fact]
    public async Task TR07_added_student_is_enrolled_as_studying()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var n = LabWorld.Next();

        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/classes/{cls.ClassId}/students",
            new { email = $"tr07.{n}@example.test", studentCode = $"TR{n:D6}", fullName = "Sinh viên TR07" }));

        var status = await TestDb.ReadAsync(_factory, db => db.ClassStudents
            .Where(s => s.ClassId == cls.ClassId && s.Student.StudentCode == $"TR{n:D6}").Select(s => s.Status).SingleAsync());
        Assert.Equal("Studying", status);
    }

    [Fact]
    public async Task TR08_studying_student_becomes_dropped_and_not_twice()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var student = await cls.CreateStudentAsync();
        var url = $"/api/classes/{cls.ClassId}/students/{student.StudentProfileId}/status";

        await Api.OkAsync(Api.PutAsync(world.Admin, url, new { status = "Dropped" }));
        var again = await Api.PutAsync(world.Admin, url, new { status = "Dropped" });

        Assert.True((int)again.Status >= 400, $"Dropping twice must fail, got {again}");
    }

    // ---------------------------------------------------------------- WF-03: invitations

    private static async Task<(TestClass Cls, TestStudent Leader, TestStudent Friend, Guid TeamId)> InvitedAsync(LabWorld world)
    {
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var friend = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = friend.StudentProfileId }));
        return (cls, leader, friend, teamId);
    }

    private Task<string> InvitationStatusAsync(Guid teamId, Guid studentProfileId)
        => TestDb.ReadAsync(_factory, db => db.TeamMembers
            .Where(m => m.TeamId == teamId && m.StudentId == studentProfileId).Select(m => m.Status).SingleAsync());

    [Fact]
    public async Task TR09_pending_invitation_becomes_accepted()
    {
        var world = await _factory.WorldAsync();
        var (_, _, friend, teamId) = await InvitedAsync(world);
        Assert.Equal("Pending", await InvitationStatusAsync(teamId, friend.StudentProfileId));

        await Api.OkAsync(Api.PutAsync(friend.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Accepted" }));

        Assert.Equal("Accepted", await InvitationStatusAsync(teamId, friend.StudentProfileId));
    }

    [Fact]
    public async Task TR10_pending_invitation_becomes_rejected()
    {
        var world = await _factory.WorldAsync();
        var (_, _, friend, teamId) = await InvitedAsync(world);

        await Api.OkAsync(Api.PutAsync(friend.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Rejected" }));

        Assert.Equal("Rejected", await InvitationStatusAsync(teamId, friend.StudentProfileId));
    }

    [Fact]
    public async Task TR11_answered_invitation_cannot_be_answered_again()
    {
        var world = await _factory.WorldAsync();
        var (_, _, friend, teamId) = await InvitedAsync(world);
        await Api.OkAsync(Api.PutAsync(friend.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Accepted" }));

        var again = await Api.PutAsync(friend.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Rejected" });

        Assert.True((int)again.Status >= 400, $"Answering twice must fail, got {again}");
        Assert.Equal("Accepted", await InvitationStatusAsync(teamId, friend.StudentProfileId));
    }

    // ---------------------------------------------------------------- WF-03: project

    private static async Task<string> ProjectStatusAsync(HttpClient client, Guid projectId)
        => Api.Text(await Api.OkAsync(Api.GetAsync(client, $"/api/projects/{projectId}")), "status");

    [Fact]
    public async Task TR12_draft_project_becomes_submitted()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var projectId = await cls.CreateProjectAsync(leader, await cls.CreateTeamAsync(leader), (world.ResistorId, 2));
        Assert.Equal("Draft", await ProjectStatusAsync(leader.Client, projectId));

        await Api.OkAsync(cls.SubmitAsync(leader, projectId));

        Assert.Equal("Submitted", await ProjectStatusAsync(leader.Client, projectId));
    }

    [Fact]
    public async Task TR13_submitted_project_becomes_approved()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));

        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));

        Assert.Equal("Approved", await ProjectStatusAsync(leader.Client, projectId));
    }

    [Fact]
    public async Task TR14_submitted_project_becomes_rejected()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));

        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/reject", new { reason = "Đề tài trùng nhóm khác" }));

        Assert.Equal("Rejected", await ProjectStatusAsync(leader.Client, projectId));
    }

    [Fact]
    public async Task TR15_draft_project_cannot_be_approved()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var projectId = await cls.CreateProjectAsync(leader, await cls.CreateTeamAsync(leader), (world.ResistorId, 2));

        var result = await BorrowSteps.ApproveAsync(cls.Lecturer, projectId);

        Assert.True((int)result.Status >= 400, $"Approving a draft must fail, got {result}");
        Assert.Equal("Draft", await ProjectStatusAsync(leader.Client, projectId));
    }

    [Fact]
    public async Task TR16_submitted_project_is_withdrawn_to_draft_and_its_request_cancelled()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);

        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/withdraw", new { }));

        Assert.Equal("Draft", await ProjectStatusAsync(leader.Client, projectId));
        Assert.Equal("Cancelled", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    // ---------------------------------------------------------------- WF-03: borrow request

    [Fact]
    public async Task TR17_submitting_a_project_creates_a_pending_request()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));

        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);

        Assert.Equal("Pending", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task TR18_pending_request_becomes_approved()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);

        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));

        Assert.Equal("Approved", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task TR19_pending_request_becomes_rejected()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);

        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/reject", new { reason = "Thiếu mô tả mạch" }));

        Assert.Equal("Rejected", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    private static async Task<(TestClass Cls, TestStudent Leader, Guid RequestId)> ApprovedRequestAsync(LabWorld world, params (Guid, int)[] components)
    {
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync(components);
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        return (cls, leader, requestId);
    }

    [Fact]
    public async Task TR20_approved_request_becomes_ready_when_the_lab_accepts()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedRequestAsync(world, (world.ResistorId, 2));

        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));

        Assert.Equal("Ready", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task TR21_approved_request_cannot_be_handed_over_before_the_lab_accepts()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedRequestAsync(world, (world.ResistorId, 2));
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(SmartLab.Tests.Support.TestFiles.Jpeg());
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "File", "ban-giao.jpg");
        form.Add(new StringContent("Issue"), "PhotoType");

        var result = await Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/photos", form);

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
        Assert.Equal("Approved", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    private async Task<(TestClass Cls, TestStudent Leader, Guid RequestId)> BorrowingAsync(LabWorld world, params (Guid, int)[] components)
    {
        var (cls, leader, requestId) = await ApprovedRequestAsync(world, components);
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
        return (cls, leader, requestId);
    }

    [Fact]
    public async Task TR22_ready_request_becomes_borrowing_after_handover()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await BorrowingAsync(world, (world.ResistorId, 2));

        Assert.Equal("Borrowing", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task TR23_borrowing_request_becomes_returned_after_the_full_return()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await BorrowingAsync(world, (world.ResistorId, 2));
        var slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, leader.Client, requestId);

        await Api.OkAsync(BorrowSteps.ReturnAllAsync(world, requestId, slipId));

        Assert.Equal("Returned", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task TR24_borrowing_request_shows_as_overdue_after_the_due_date()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await BorrowingAsync(world, (world.ResistorId, 2));
        await TestDb.ReadAsync(_factory, db => db.BorrowRequests.Where(r => r.BorrowRequestId == requestId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.DueDate, DateTime.UtcNow.AddDays(-3))));

        var detail = await BorrowSteps.DetailAsync(leader.Client, requestId);

        Assert.True(Api.Field(detail, "isOverdue").GetBoolean());
        Assert.Equal("Borrowing", Api.Text(detail, "status"));
    }

    [Fact]
    public async Task TR25_approved_request_becomes_cancelled()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedRequestAsync(world, (world.ResistorId, 2));

        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/borrow-requests/{requestId}/cancel", new { reason = "Đổi đề tài" }));

        Assert.Equal("Cancelled", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task BM04V14_TR23_ready_request_can_be_cancelled_and_releases_reserved_stock()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedRequestAsync(world, (world.ResistorId, 2));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        Assert.Equal("Ready", await BorrowSteps.StatusAsync(leader.Client, requestId));
        var availableBefore = await AvailableResistorsAsync(world);
        var stockBefore = await ConsumableQuantityAsync(world.ConsumableCabinetId, world.ResistorId);
        var ledgerBefore = await CabinetLedgerCountAsync(world.ConsumableCabinetId);

        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/cancel",
            new { reason = "Linh kiện không còn phù hợp khi chuẩn bị giao" }));

        Assert.Equal("Cancelled", await BorrowSteps.StatusAsync(leader.Client, requestId));
        Assert.Equal(availableBefore + 2, await AvailableResistorsAsync(world));
        Assert.Equal(stockBefore, await ConsumableQuantityAsync(world.ConsumableCabinetId, world.ResistorId));
        Assert.Equal(ledgerBefore, await CabinetLedgerCountAsync(world.ConsumableCabinetId));
    }

    [Fact]
    public async Task BM04V14_TR28_lab_accept_is_refused_while_request_is_pending()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        Assert.Equal("Pending", await BorrowSteps.StatusAsync(leader.Client, requestId));
        var availableBefore = await AvailableResistorsAsync(world);
        var stockBefore = await ConsumableQuantityAsync(world.ConsumableCabinetId, world.ResistorId);
        var ledgerBefore = await CabinetLedgerCountAsync(world.ConsumableCabinetId);

        var result = await BorrowSteps.LabAcceptAsync(world.LabStaff, requestId);

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
        Assert.Equal("Pending", await BorrowSteps.StatusAsync(leader.Client, requestId));
        Assert.Equal(availableBefore, await AvailableResistorsAsync(world));
        Assert.Equal(stockBefore, await ConsumableQuantityAsync(world.ConsumableCabinetId, world.ResistorId));
        Assert.Equal(ledgerBefore, await CabinetLedgerCountAsync(world.ConsumableCabinetId));
    }

    private async Task<int> AvailableResistorsAsync(LabWorld world)
    {
        using var scope = _factory.Services.CreateScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var available = await RoomStock.GetAvailableAsync(unitOfWork, world.RoomId, new[] { world.ResistorId }, CancellationToken.None);
        return available.GetValueOrDefault(world.ResistorId);
    }

    [Fact]
    public async Task TR26_borrowing_request_cannot_be_cancelled()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await BorrowingAsync(world, (world.ResistorId, 2));

        var result = await Api.PostAsync(leader.Client, $"/api/borrow-requests/{requestId}/cancel", new { reason = "Không dùng nữa" });

        Assert.True((int)result.Status >= 400, $"Cancelling a loan in progress must fail, got {result}");
        Assert.Equal("Borrowing", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    // ---------------------------------------------------------------- WF-03: return slip

    private static async Task<Guid> PendingSlipAsync(TestStudent leader, Guid requestId)
    {
        var detail = await BorrowSteps.DetailAsync(leader.Client, requestId);
        var item = Api.Field(detail, "items")[0];
        var slip = await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/borrow-requests/{requestId}/return-slips",
            new { lines = new[] { new { borrowItemId = Api.Id(item, "borrowItemId"), quantity = Api.Field(item, "quantity").GetInt32() } } }));
        Assert.Equal("Pending", Api.Text(slip, "status"));
        return Api.Id(slip, "returnSlipId");
    }

    private static async Task<string> SlipStatusAsync(HttpClient client, Guid slipId)
        => Api.Text(await Api.OkAsync(Api.GetAsync(client, $"/api/return-slips/{slipId}")), "status");

    [Fact]
    public async Task TR27_pending_return_slip_becomes_approved()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await BorrowingAsync(world, (world.ResistorId, 2));
        var slipId = await PendingSlipAsync(leader, requestId);

        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/return-slips/{slipId}/approve", new { appointmentDate = DateTime.UtcNow }));

        Assert.Equal("Approved", await SlipStatusAsync(leader.Client, slipId));
    }

    [Fact]
    public async Task TR28_pending_return_slip_becomes_rejected()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await BorrowingAsync(world, (world.ResistorId, 2));
        var slipId = await PendingSlipAsync(leader, requestId);

        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/return-slips/{slipId}/reject", new { reason = "Lab nghỉ tuần này" }));

        Assert.Equal("Rejected", await SlipStatusAsync(leader.Client, slipId));
    }

    [Fact]
    public async Task TR29_approved_return_slip_becomes_completed_after_receipt()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await BorrowingAsync(world, (world.ResistorId, 2));
        var slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, leader.Client, requestId);

        await Api.OkAsync(BorrowSteps.ReturnAllAsync(world, requestId, slipId));

        Assert.Equal("Completed", await SlipStatusAsync(leader.Client, slipId));
    }

    // ---------------------------------------------------------------- WF-04: audit

    private static async Task<Guid> StartAuditAsync(LabWorld world, Guid cabinetId)
        => Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId })), "auditId");

    private static Task<ApiResult> SubmitAsync(LabWorld world, Guid auditId, int resistors, params Guid[] missing)
        => Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = resistors < 0 ? Array.Empty<object>() : new object[] { new { componentId = world.ResistorId, countedQuantity = resistors } },
            missingItemIds = missing,
            extras = Array.Empty<object>(),
        });

    private static async Task<string> AuditStatusAsync(LabWorld world, Guid auditId)
        => Api.Text(await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}")), "status");

    [Fact]
    public async Task BM04V14_TR40_audit_approval_is_refused_before_submission()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 12);
        var auditId = await StartAuditAsync(world, cabinetId);
        Assert.Equal("InProgress", await AuditStatusAsync(world, auditId));
        var ledgerBefore = await CabinetLedgerCountAsync(cabinetId);

        var result = await Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Duyệt trước khi gửi" });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
        Assert.Equal("InProgress", await AuditStatusAsync(world, auditId));
        Assert.Equal(12, await ConsumableQuantityAsync(cabinetId, world.ResistorId));
        Assert.Equal(ledgerBefore, await CabinetLedgerCountAsync(cabinetId));
    }

    [Fact]
    public async Task BM04V14_TR43_completed_audit_cannot_be_cancelled()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 12);
        var auditId = await StartAuditAsync(world, cabinetId);
        await Api.OkAsync(SubmitAsync(world, auditId, 11));
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Chốt số đếm" }));
        Assert.Equal("Completed", await AuditStatusAsync(world, auditId));
        var ledgerBefore = await CabinetLedgerCountAsync(cabinetId);

        var result = await Api.SendAsync(world.LabStaff, HttpMethod.Delete, $"/api/inventory-audits/{auditId}", null);

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
        Assert.Equal("Completed", await AuditStatusAsync(world, auditId));
        Assert.Equal(11, await ConsumableQuantityAsync(cabinetId, world.ResistorId));
        Assert.Equal(ledgerBefore, await CabinetLedgerCountAsync(cabinetId));
    }

    [Fact]
    public async Task TR30_audit_is_started_in_progress()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 12);

        var auditId = await StartAuditAsync(world, cabinetId);

        Assert.Equal("InProgress", await AuditStatusAsync(world, auditId));
    }

    [Fact]
    public async Task TR31_in_progress_audit_becomes_submitted()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 12);
        var auditId = await StartAuditAsync(world, cabinetId);

        await Api.OkAsync(SubmitAsync(world, auditId, 12));

        Assert.Equal("Submitted", await AuditStatusAsync(world, auditId));
    }

    [Fact]
    public async Task TR32_submitted_audit_becomes_completed_once()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 12);
        var auditId = await StartAuditAsync(world, cabinetId);
        await Api.OkAsync(SubmitAsync(world, auditId, 11));

        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Khớp sổ" }));
        var twice = await Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Lần hai" });

        Assert.Equal("Completed", await AuditStatusAsync(world, auditId));
        Assert.Equal(HttpStatusCode.Conflict, twice.Status);
    }

    [Fact]
    public async Task TR33_submitted_audit_goes_back_to_in_progress_for_a_recount()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 12);
        var auditId = await StartAuditAsync(world, cabinetId);
        await Api.OkAsync(SubmitAsync(world, auditId, 11));

        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/recount", new { reason = "Đếm lại hàng dưới" }));

        Assert.Equal("InProgress", await AuditStatusAsync(world, auditId));
    }

    [Fact]
    public async Task TR34_available_unit_missing_in_an_approved_audit_becomes_lost()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var receipt = await Api.OkAsync(ReceiveAsync(world, cabinetId, world.ArduinoId, 2));
        var receiptId = Api.Id(receipt, "receiptId");
        var units = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => db.StockReceiptItems.Any(r => r.ReceiptItemId == i.ReceiptItemId && r.ReceiptId == receiptId))
            .Select(i => i.ItemId).ToListAsync());
        var auditId = await StartAuditAsync(world, cabinetId);
        await Api.OkAsync(SubmitAsync(world, auditId, -1, units[0]));

        Assert.Equal("Available", await ItemStatusAsync(units[0]));
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Mất 1 con" }));

        Assert.Equal("Lost", await ItemStatusAsync(units[0]));
        Assert.Equal("Available", await ItemStatusAsync(units[1]));
    }
}
