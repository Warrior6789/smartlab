using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartLab.DAL.Entities;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Commitment;

/// <summary>
/// Dedicated BM04 v1.4 compliance tests closing missing TRs (TR-10, TR-31, TR-32), moving local-only TRs
/// (TR-04, TR-23, TR-28, TR-40, TR-43) into CI, and verifying previously partial BM04 v1.4 conditions
/// (TR-04 used stock, TR-11 auto-reject denial, TR-25/27 partial &amp; overdue return, TR-30/31/32 issue history,
/// TR-35 intervening issue delta 95->85, TR-39 recovery to loss-reporting cabinet, F-17 InventoryManager denial,
/// F-06/F-07 course-Lab stock &amp; single reservation, E2E-02 through team formation, and WF-05 reporting rules).
/// </summary>
[Collection(ApiCollection.Name)]
public class Bm04ComplianceTests
{
    private readonly ApiFactory _factory;

    public Bm04ComplianceTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd");

    private Task<int> ConsumableAsync(Guid cabinetId, Guid componentId)
        => TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.CabinetId == cabinetId && s.ComponentId == componentId)
            .Select(s => s.Quantity)
            .FirstOrDefaultAsync());

    private Task<string> ItemStatusAsync(Guid itemId)
        => TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => i.ItemId == itemId)
            .Select(i => i.Status)
            .SingleAsync());

    private static Task<ApiResult> ReceiveConsumableAsync(LabWorld world, Guid cabinetId, Guid componentId, int quantity)
        => Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện BM04",
            invoiceNumber = $"HD-BM04-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId, cabinetId, quantity, unitPrice = 500m } },
        });

    private async Task<Guid> NewConsumableComponentAsync(LabWorld world, Guid roomId, string name)
    {
        var category = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/categories",
            new { categoryName = $"Danh mục BM04 {LabWorld.Next()}" }));
        var component = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/components", new
        {
            categoryId = Api.Id(category, "categoryId"),
            componentName = $"{name} {LabWorld.Next()}",
            trackingType = "CONSUMABLE",
            unit = "cái",
            minStock = 0,
            roomIds = new[] { roomId },
        }));
        return Api.Id(component, "componentId");
    }

    private async Task<(TestClass Cls, TestStudent Leader, Guid RequestId)> BorrowingAsync(LabWorld world, params (Guid, int)[] components)
    {
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync(components);
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
        return (cls, leader, requestId);
    }

    private async Task<(TestStudent Student, Guid RequestId, Guid LineId, Guid UnitId)> BorrowingArduinoUnitAsync(LabWorld world)
    {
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
        var unitId = await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(b => b.BorrowItemId == lineId)
            .Select(b => b.ComponentItemId!.Value)
            .SingleAsync());
        return (student, requestId, lineId, unitId);
    }

    private async Task<Guid> CreateLegacyOpenIssueReportAsync(Guid unitId, Guid reportedBy, Guid? borrowItemId = null)
    {
        var id = Guid.NewGuid();
        await TestDb.ReadAsync(_factory, async db =>
        {
            db.IssueReports.Add(new IssueReport
            {
                IssueReportId = id,
                ComponentItemId = unitId,
                BorrowItemId = borrowItemId,
                ReportedBy = reportedBy,
                IssueType = "Damaged",
                Description = "Báo cáo sự cố Open BM04",
                Status = "Open",
                CreatedAt = DateTime.UtcNow,
            });
            return await db.SaveChangesAsync();
        });
        return id;
    }

    private static async Task<Guid> UserIdAsync(HttpClient client)
        => Api.Id(await Api.OkAsync(Api.GetAsync(client, "/api/auth/me")), "userId");

    // ================================================================ WF-01: TR-04 (moved AND used)

    /// <summary>BM04 v1.4 TR-04: Deny cancellation of Completed receipt after goods moved between Cabinets.</summary>
    [Fact]
    public async Task BM04_TR04_completed_receipt_cannot_be_cancelled_after_goods_moved()
    {
        var world = await _factory.WorldAsync();
        var c1 = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var c2 = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "Tụ BM04-Move");
        var receiptId = Api.Id(await Api.OkAsync(ReceiveConsumableAsync(world, c1, comp, 40)), "receiptId");

        await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/consumable-stocks/move",
            new { componentId = comp, fromCabinetId = c1, toCabinetId = c2, quantity = 5, reason = "Chuyển tủ kiểm tra TR-04" }));

        var cancel = await Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel",
            new { reason = "Thử hủy sau khi đã chuyển tủ" });

        Assert.True((int)cancel.Status is 400 or 409, $"Expected 400/409 when cancelling moved receipt, got {cancel}");
        var status = await TestDb.ReadAsync(_factory, db => db.StockReceipts
            .Where(r => r.ReceiptId == receiptId).Select(r => r.Status).SingleAsync());
        Assert.Equal("Completed", status);
        Assert.Equal(35, await ConsumableAsync(c1, comp));
        Assert.Equal(5, await ConsumableAsync(c2, comp));
        var cancelLedger = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .CountAsync(t => t.ReceiptId == receiptId && t.Type == "ReceiptCancel"));
        Assert.Equal(0, cancelLedger);
    }

    /// <summary>BM04 v1.4 TR-04: Deny cancellation of Completed receipt after goods have been issued/used.</summary>
    [Fact]
    public async Task BM04_TR04_completed_receipt_cannot_be_cancelled_after_goods_used()
    {
        var world = await _factory.WorldAsync();
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "Cảm biến BM04-Use");
        var receiptId = Api.Id(await Api.OkAsync(ReceiveConsumableAsync(world, world.ConsumableCabinetId, comp, 20)), "receiptId");

        await BorrowingAsync(world, (comp, 5));

        var cancel = await Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel",
            new { reason = "Thử hủy sau khi đã xuất mượn" });

        Assert.True((int)cancel.Status is 400 or 409, $"Expected 400/409 when cancelling used receipt, got {cancel}");
        var status = await TestDb.ReadAsync(_factory, db => db.StockReceipts
            .Where(r => r.ReceiptId == receiptId).Select(r => r.Status).SingleAsync());
        Assert.Equal("Completed", status);
        Assert.Equal(15, await ConsumableAsync(world.ConsumableCabinetId, comp));
        var cancelLedger = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .CountAsync(t => t.ReceiptId == receiptId && t.Type == "ReceiptCancel"));
        Assert.Equal(0, cancelLedger);
    }

    // ================================================================ WF-02: TR-10, TR-11, E2E-02

    /// <summary>BM04 v1.4 TR-10 &amp; TR-11 (F-05, DS-02b): Accepting one invite auto-rejects competing invites in the same class ONLY, preserves another class's Pending invite, and denies accepting the auto-rejected invite.</summary>
    [Fact]
    public async Task BM04_TR10_TR11_competing_invitations_auto_reject_same_class_only_and_deny_accept()
    {
        var world = await _factory.WorldAsync();
        var classX = await world.CreateClassAsync();
        var classY = await world.CreateClassAsync();

        var leaderA = await classX.CreateStudentAsync();
        var leaderB = await classX.CreateStudentAsync();
        var wanted = await classX.CreateStudentAsync();

        // Enroll the same student in Class Y as well
        var studentInfo = await TestDb.ReadAsync(_factory, db => db.StudentProfiles
            .Where(s => s.StudentProfileId == wanted.StudentProfileId)
            .Select(s => new { s.StudentCode, s.User.Email, s.User.FullName })
            .SingleAsync());
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/classes/{classY.ClassId}/students",
            new { email = studentInfo.Email, studentCode = studentInfo.StudentCode, fullName = studentInfo.FullName }));
        var leaderC = await classY.CreateStudentAsync();

        var teamA = await classX.CreateTeamAsync(leaderA);
        var teamB = await classX.CreateTeamAsync(leaderB);
        var teamC = await classY.CreateTeamAsync(leaderC);

        await Api.OkAsync(Api.PostAsync(leaderA.Client, $"/api/teams/{teamA}/invitations", new { studentProfileId = wanted.StudentProfileId }));
        await Api.OkAsync(Api.PostAsync(leaderB.Client, $"/api/teams/{teamB}/invitations", new { studentProfileId = wanted.StudentProfileId }));
        await Api.OkAsync(Api.PostAsync(leaderC.Client, $"/api/teams/{teamC}/invitations", new { studentProfileId = wanted.StudentProfileId }));

        // Accept Team A in Class X
        await Api.OkAsync(Api.PutAsync(wanted.Client, $"/api/team-invitations/{teamA}/response", new { decision = "Accepted" }));

        var statusA = await TestDb.ReadAsync(_factory, db => db.TeamMembers
            .Where(m => m.TeamId == teamA && m.StudentId == wanted.StudentProfileId).Select(m => m.Status).SingleAsync());
        var statusB = await TestDb.ReadAsync(_factory, db => db.TeamMembers
            .Where(m => m.TeamId == teamB && m.StudentId == wanted.StudentProfileId).Select(m => m.Status).SingleAsync());
        var statusC = await TestDb.ReadAsync(_factory, db => db.TeamMembers
            .Where(m => m.TeamId == teamC && m.StudentId == wanted.StudentProfileId).Select(m => m.Status).SingleAsync());

        // TR-10: A Accepted, B auto-Rejected in Class X, C remains Pending in Class Y
        Assert.Equal("Accepted", statusA);
        Assert.Equal("Rejected", statusB);
        Assert.Equal("Pending", statusC);

        // TR-11: Deny acceptance after automatic rejection
        var acceptAutoRejected = await Api.PutAsync(wanted.Client, $"/api/team-invitations/{teamB}/response", new { decision = "Accepted" });
        Assert.True((int)acceptAutoRejected.Status is 400 or 404 or 409, $"Expected denial on auto-rejected invite, got {acceptAutoRejected}");
        var statusBAfter = await TestDb.ReadAsync(_factory, db => db.TeamMembers
            .Where(m => m.TeamId == teamB && m.StudentId == wanted.StudentProfileId).Select(m => m.Status).SingleAsync());
        Assert.Equal("Rejected", statusBAfter);
    }

    /// <summary>BM04 v1.4 TC-E2E-02 (DS-02a): Full WF-02 from semester/course/class/lecturer/roster through team creation, invitation, and accepted membership.</summary>
    [Fact]
    public async Task BM04_E2E_WF02_setup_enrollment_and_team_formation_end_to_end()
    {
        var world = await _factory.WorldAsync();
        var n = LabWorld.Next();
        var start = LabWorld.VietnamToday().AddDays(400 + n);
        var semester = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/semesters", new { startDate = start, endDate = start.AddDays(100) }));
        var semesterId = Api.Id(semester, "semesterId");
        var course = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/courses",
            new { courseCode = $"BM04C{n}", courseName = "IoT BM04", credits = 3, isActive = true, roomId = world.RoomId }));
        var cls = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes",
            new { courseId = Api.Id(course, "courseId"), semesterId, maxStudents = 30 }));
        var classId = Api.Id(cls, "classId");

        await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"gvbm{n}",
            email = $"gvbm{n}@smartlab.test",
            password = ApiFactory.UserPassword,
            fullName = $"Giảng viên BM04 {n}",
            role = "Lecturer",
            instructorCode = $"GVBM{n}",
        }));
        await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes/assign-instructor",
            new { classId, instructorCode = $"GVBM{n}", fullName = $"Giảng viên BM04 {n}", email = $"gvbm{n}@smartlab.test" }));
        var lecturerClient = await Api.LoginAsync(_factory, $"gvbm{n}", ApiFactory.UserPassword);
        await Api.OkAsync(Api.PutAsync(lecturerClient, $"/api/classes/{classId}/team-formation/settings", new
        {
            minTeamSize = 1,
            maxTeamSize = 4,
            deadline = DateTime.UtcNow.AddDays(30),
        }));

        var csv = "MSSV;Họ tên;Email;Ngành;Khóa\n"
                  + $"BM{n:D6}1;Sinh viên Trưởng nhóm;bm{n}a@example.test;SE;K20\n"
                  + $"BM{n:D6}2;Sinh viên Thành viên;bm{n}b@example.test;SE;K20\n";
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        var import = await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/classes/{classId}/roster",
            new MultipartFormDataContent { { file, "file", "roster.csv" } }));
        Assert.Equal(2, Api.Field(import, "enrolledStudents").GetInt32());

        // Also create two logged-in students in this class to exercise team creation, invitation, and acceptance
        var leader = await world.CreateStudentAsync(classId);
        var classmate = await world.CreateStudentAsync(classId);
        var team = await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/classes/{classId}/teams", new { teamName = $"Nhóm E2E {n}" }));
        var teamId = Api.Id(team, "teamId");
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = classmate.StudentProfileId }));
        await Api.OkAsync(Api.PutAsync(classmate.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Accepted" }));

        var acceptedMembers = await TestDb.ReadAsync(_factory, db => db.TeamMembers
            .CountAsync(m => m.TeamId == teamId && m.Status == "Accepted"));
        Assert.Equal(2, acceptedMembers);
    }

    // ================================================================ WF-03: TR-23, TR-28, TR-30, TR-31, TR-32, TR-25/27, F-06/07

    /// <summary>BM04 v1.4 TR-23 (F-08, BR-25): Ready → Cancelled releases reservation without stock posting.</summary>
    [Fact]
    public async Task BM04_TR23_ready_request_cancelled_releases_reservation_without_stock_posting()
    {
        var world = await _factory.WorldAsync();
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "IC BM04-TR23");
        await Api.OkAsync(ReceiveConsumableAsync(world, world.ConsumableCabinetId, comp, 10));

        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((comp, 4));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        Assert.Equal("Ready", await BorrowSteps.StatusAsync(leader.Client, requestId));

        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/cancel",
            new { reason = "Linh kiện không phù hợp trước bàn giao" }));

        Assert.Equal("Cancelled", await BorrowSteps.StatusAsync(leader.Client, requestId));
        var reserved = await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(i => i.BorrowRequestId == requestId && (i.BorrowRequest.Status == "Approved" || i.BorrowRequest.Status == "Ready"))
            .SumAsync(i => i.Quantity));
        Assert.Equal(0, reserved);
        Assert.Equal(10, await ConsumableAsync(world.ConsumableCabinetId, comp));
        var ledgerCount = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == requestId));
        Assert.Equal(0, ledgerCount);
    }

    /// <summary>BM04 v1.4 TR-28 (F-08, BR-17): Deny Lab Accept before Lecturer approval; remains Pending.</summary>
    [Fact]
    public async Task BM04_TR28_pending_request_cannot_be_lab_accepted_before_approval()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        Assert.Equal("Pending", await BorrowSteps.StatusAsync(leader.Client, requestId));

        var attempt = await BorrowSteps.LabAcceptAsync(world.LabStaff, requestId);

        Assert.True((int)attempt.Status is 400 or 409, $"Lab Accept on Pending must fail, got {attempt}");
        Assert.Equal("Pending", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    /// <summary>BM04 v1.4 TR-30 (F-10, BR-41): Legacy Open issue report confirmed updates unit status (Available -> Retired) and repeat resolve returns 409.</summary>
    [Fact]
    public async Task BM04_TR30_open_issue_report_confirmed_updates_unit_and_preserves_history()
    {
        var world = await _factory.WorldAsync();
        var unitId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var staffId = await UserIdAsync(world.LabStaff);
        var reportId = await CreateLegacyOpenIssueReportAsync(unitId, staffId, borrowItemId: null);

        var confirmed = await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/issue-reports/{reportId}/resolve",
            new { result = "Confirmed", note = "Xác nhận hỏng từ báo cáo Open" }));

        Assert.Equal("Confirmed", Api.Text(confirmed, "status"));
        Assert.Equal("Retired", await ItemStatusAsync(unitId));
        var repeat = await Api.PostAsync(world.Admin, $"/api/issue-reports/{reportId}/resolve", new { result = "Confirmed" });
        Assert.Equal(HttpStatusCode.Conflict, repeat.Status);
    }

    /// <summary>BM04 v1.4 TR-31 (F-10, Report 3 §3.11.2): Legacy Open issue report rejected preserves unit and borrow history.</summary>
    [Fact]
    public async Task BM04_TR31_open_issue_report_rejected_preserves_unit_and_borrow_history()
    {
        var world = await _factory.WorldAsync();
        var (_, _, lineId, unitId) = await BorrowingArduinoUnitAsync(world);
        var staffId = await UserIdAsync(world.LabStaff);
        var reportId = await CreateLegacyOpenIssueReportAsync(unitId, staffId, lineId);

        var rejected = await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/issue-reports/{reportId}/resolve",
            new { result = "Rejected", note = "Thiết bị kiểm tra lại vẫn hoạt động" }));

        Assert.Equal("Rejected", Api.Text(rejected, "status"));
        Assert.Equal("Borrowed", await ItemStatusAsync(unitId));
        var linkedLine = await TestDb.ReadAsync(_factory, db => db.IssueReports
            .Where(r => r.IssueReportId == reportId).Select(r => r.BorrowItemId).SingleAsync());
        Assert.Equal(lineId, linkedLine);
        var repeat = await Api.PostAsync(world.LabStaff, $"/api/issue-reports/{reportId}/resolve", new { result = "Confirmed" });
        Assert.Equal(HttpStatusCode.Conflict, repeat.Status);
    }

    /// <summary>BM04 v1.4 TR-32 (F-10, BR-41): Legacy Open issue report cancelled by authorised actor retains unit/borrow history; unauthorised actor gets 403.</summary>
    [Fact]
    public async Task BM04_TR32_open_issue_report_cancelled_by_authorised_retains_history()
    {
        var world = await _factory.WorldAsync();
        var (_, _, lineId, unitId) = await BorrowingArduinoUnitAsync(world);
        var staffId = await UserIdAsync(world.LabStaff);
        var reportId = await CreateLegacyOpenIssueReportAsync(unitId, staffId, lineId);

        var unauthorized = await Api.PostAsync(world.Inventory, $"/api/issue-reports/{reportId}/cancel");
        Assert.Equal(HttpStatusCode.Forbidden, unauthorized.Status);

        var cancelled = await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/issue-reports/{reportId}/cancel"));
        Assert.Equal("Cancelled", Api.Text(cancelled, "status"));
        Assert.Equal("Borrowed", await ItemStatusAsync(unitId));
        var linkedLine = await TestDb.ReadAsync(_factory, db => db.IssueReports
            .Where(r => r.IssueReportId == reportId).Select(r => r.BorrowItemId).SingleAsync());
        Assert.Equal(lineId, linkedLine);

        var repeat = await Api.PostAsync(world.Admin, $"/api/issue-reports/{reportId}/cancel");
        Assert.Equal(HttpStatusCode.Conflict, repeat.Status);
    }

    /// <summary>BM04 v1.4 TR-25 &amp; TR-27 (F-10): Partial return (1 of 2 tracked units) keeps Overdue loan open; final return of 2nd unit closes Overdue → Returned.</summary>
    [Fact]
    public async Task BM04_TR25_TR27_partial_return_stays_open_and_overdue_closes_on_final_return()
    {
        var world = await _factory.WorldAsync();
        await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var (_, leader, requestId) = await BorrowingAsync(world, (world.ArduinoId, 2));

        // Force Overdue state
        await TestDb.ReadAsync(_factory, db => db.BorrowRequests
            .Where(r => r.BorrowRequestId == requestId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.DueDate, DateTime.UtcNow.AddDays(-2))));
        var overdueDetail = await BorrowSteps.DetailAsync(leader.Client, requestId);
        Assert.True(Api.Field(overdueDetail, "isOverdue").GetBoolean());

        var items = Api.Field(overdueDetail, "items").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        var line1 = Api.Id(items[0], "borrowItemId");
        var line2 = Api.Id(items[1], "borrowItemId");

        // Partial return of unit 1/2
        var slip1 = Api.Id(await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/borrow-requests/{requestId}/return-slips",
            new { lines = new[] { new { borrowItemId = line1, quantity = 1 } } })), "returnSlipId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/return-slips/{slip1}/approve", new { appointmentDate = DateTime.UtcNow }));
        var photo1 = Api.Id(await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Return", slip1), "photoId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/return", new
        {
            photoId = photo1,
            cabinetId = world.ReusableCabinetId,
            returnSlipId = slip1,
            lines = new[] { new { borrowItemId = line1, condition = "Good" } },
        }));

        // Still open after partial return
        Assert.Equal("Borrowing", await BorrowSteps.StatusAsync(leader.Client, requestId));

        // Final return of unit 2/2
        var slip2 = Api.Id(await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/borrow-requests/{requestId}/return-slips",
            new { lines = new[] { new { borrowItemId = line2, quantity = 1 } } })), "returnSlipId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/return-slips/{slip2}/approve", new { appointmentDate = DateTime.UtcNow }));
        var photo2 = Api.Id(await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Return", slip2), "photoId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/return", new
        {
            photoId = photo2,
            cabinetId = world.ReusableCabinetId,
            returnSlipId = slip2,
            lines = new[] { new { borrowItemId = line2, condition = "Good" } },
        }));

        Assert.Equal("Returned", await BorrowSteps.StatusAsync(leader.Client, requestId));
        var ledgerNet = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.BorrowRequestId == requestId).SumAsync(t => t.QuantityChange));
        Assert.Equal(0, ledgerNet);
    }

    /// <summary>BM04 v1.4 F-06 &amp; F-07 (TR-18): Item stocked only in another Lab is rejected without creating a Pending request; approval reserves once and stays Approved (not Ready).</summary>
    [Fact]
    public async Task BM04_F06_F07_other_lab_stock_rejected_and_approval_reserves_once()
    {
        var world = await _factory.WorldAsync();
        var otherRoomId = Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms",
            new { roomName = $"Lab Khác BM04 {LabWorld.Next()}" })), "roomId");
        var otherCabinetId = Api.Id(await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/cabinets",
            new { cabinetName = $"Tủ Khác {LabWorld.Next()}", roomId = otherRoomId, trackingType = "CONSUMABLE" })), "cabinetId");
        var otherLabOnlyComp = await NewConsumableComponentAsync(world, otherRoomId, "Linh kiện Lab khác");
        await Api.OkAsync(ReceiveConsumableAsync(world, otherCabinetId, otherLabOnlyComp, 50));

        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);

        var badProjectResp = await Api.PostAsync(leader.Client, $"/api/teams/{teamId}/project", new
        {
            title = $"Dự án Lab khác {LabWorld.Next()}",
            description = "Kiểm tra từ chối linh kiện ngoài Lab môn học",
            components = new[] { new { componentId = otherLabOnlyComp, quantity = 2 } },
            selfSuppliedItems = Array.Empty<object>(),
        });
        Assert.True((int)badProjectResp.Status >= 400, $"Requesting component from another Lab must fail, got {badProjectResp}");
        var requestsForTeam = await TestDb.ReadAsync(_factory, db => db.BorrowRequests.CountAsync(r => r.Project != null && r.Project.TeamId == teamId));
        Assert.Equal(0, requestsForTeam);

        // Valid submission in course Lab -> Approval reserves once and stays Approved (not Ready)
        var (leader2, goodProject) = await cls.SubmittedProjectAsync((world.ResistorId, 3));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader2.Client, goodProject);
        var stockBefore = await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId);

        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, goodProject));

        Assert.Equal("Approved", await BorrowSteps.StatusAsync(leader2.Client, requestId));
        Assert.Equal(stockBefore, await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId));
        var reservedRows = await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(i => i.BorrowRequestId == requestId).SumAsync(i => i.Quantity));
        Assert.Equal(3, reservedRows);
    }

    // ================================================================ WF-04: TR-40, TR-43, TR-35 (95->85), TR-39, F-17-AP

    /// <summary>BM04 v1.4 F-17-AP: Inventory Manager is denied starting a Cabinet audit (403 Forbidden).</summary>
    [Fact]
    public async Task BM04_F17_AP_inventory_manager_cannot_start_audit()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);

        var attempt = await Api.PostAsync(world.Inventory, "/api/inventory-audits", new { cabinetId });

        Assert.Equal(HttpStatusCode.Forbidden, attempt.Status);
    }

    /// <summary>BM04 v1.4 TR-40 (F-19): Deny approving an InProgress audit before submission; state, stock and ledger unchanged.</summary>
    [Fact]
    public async Task BM04_TR40_in_progress_audit_cannot_be_approved_before_submission()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 25);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId })), "auditId");

        var attempt = await Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Duyệt sớm" });

        Assert.True((int)attempt.Status is 400 or 409, $"Approving InProgress audit must fail, got {attempt}");
        var audit = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}"));
        Assert.Equal("InProgress", Api.Text(audit, "status"));
        Assert.Equal(25, await ConsumableAsync(cabinetId, world.ResistorId));
        var adjCount = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId));
        Assert.Equal(0, adjCount);
    }

    /// <summary>BM04 v1.4 TR-43 (F-19): Deny cancelling a Completed audit; state, stock and ledger unchanged.</summary>
    [Fact]
    public async Task BM04_TR43_completed_audit_cannot_be_cancelled()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 25);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId })), "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = world.ResistorId, countedQuantity = 23 } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        }));
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Duyệt xong" }));

        var cancel = await Api.SendAsync(world.LabStaff, HttpMethod.Delete, $"/api/inventory-audits/{auditId}", null);

        Assert.True((int)cancel.Status is 400 or 409, $"Cancelling Completed audit must fail, got {cancel}");
        var audit = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}"));
        Assert.Equal("Completed", Api.Text(audit, "status"));
        Assert.Equal(23, await ConsumableAsync(cabinetId, world.ResistorId));
    }

    /// <summary>BM04 v1.4 TR-35 &amp; DS-04a (F-19): 100 resistors counted as 90 (delta -10); 5 moved/issued while awaiting approval (current stock = 95); approval applies delta -10 to current stock → 85.</summary>
    [Fact]
    public async Task BM04_TR35_DS04a_intervening_movement_applies_delta_to_current_stock_95_to_85()
    {
        var world = await _factory.WorldAsync();
        var cabinetA = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var cabinetB = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "Điện trở BM04-95-85");
        await Api.OkAsync(ReceiveConsumableAsync(world, cabinetA, comp, 100));

        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId = cabinetA })), "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = comp, countedQuantity = 90 } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        }));
        Assert.Equal(100, await ConsumableAsync(cabinetA, comp));

        // Intervening outflow of 5 while awaiting approval -> current stock becomes 95
        await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/consumable-stocks/move",
            new { componentId = comp, fromCabinetId = cabinetA, toCabinetId = cabinetB, quantity = 5, reason = "Xuất 5 trong lúc chờ duyệt" }));
        Assert.Equal(95, await ConsumableAsync(cabinetA, comp));

        // Manager approves -> applies delta -10 to current stock 95 -> 85
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Duyệt lệch -10" }));

        Assert.Equal(85, await ConsumableAsync(cabinetA, comp));
        var audit = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}"));
        Assert.Equal("Completed", Api.Text(audit, "status"));
        var delta = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.AuditId == auditId && t.ComponentId == comp)
            .SumAsync(t => t.QuantityChange));
        Assert.Equal(-10, delta);
    }

    /// <summary>BM04 v1.4 TR-39 (F-19, FIX-06): Manager recovers exact-code Lost unit back to its loss-reporting Cabinet without creating a duplicate receipt.</summary>
    [Fact]
    public async Task BM04_TR39_lost_unit_exact_code_recovered_to_loss_reporting_cabinet()
    {
        var world = await _factory.WorldAsync();
        var lossCabinet = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var receipt = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện BM04",
            invoiceNumber = $"HD-TR39-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId = world.ArduinoId, cabinetId = lossCabinet, quantity = 1, unitPrice = 250000m } },
        }));
        var receiptId = Api.Id(receipt, "receiptId");
        var unitId = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => db.StockReceiptItems.Any(r => r.ReceiptItemId == i.ReceiptItemId && r.ReceiptId == receiptId))
            .Select(i => i.ItemId).SingleAsync());

        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId = lossCabinet })), "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit",
            new { consumables = Array.Empty<object>(), missingItemIds = new[] { unitId }, extras = Array.Empty<object>() }));
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Xác nhận thiếu" }));
        Assert.Equal("Lost", await ItemStatusAsync(unitId));

        var totalUnitsBefore = await TestDb.ReadAsync(_factory, db => db.ComponentItems.CountAsync(i => i.ComponentId == world.ArduinoId));

        // Recover exact unit back to the SAME loss-reporting Cabinet
        await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/component-items/move", new
        {
            componentId = world.ArduinoId,
            fromCabinetId = lossCabinet,
            fromStatus = "Lost",
            toStatus = "Available",
            toCabinetId = lossCabinet,
            itemIds = new[] { unitId },
            reason = $"Khôi phục đúng mã về tủ báo mất (Audit {auditId})",
        }));

        var item = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => i.ItemId == unitId).Select(i => new { i.Status, i.CabinetId }).SingleAsync());
        Assert.Equal("Available", item.Status);
        Assert.Equal(lossCabinet, item.CabinetId);
        Assert.Equal(totalUnitsBefore, await TestDb.ReadAsync(_factory, db => db.ComponentItems.CountAsync(i => i.ComponentId == world.ArduinoId)));
    }

    // ================================================================ WF-05: F-20, F-21, F-22 (E2E-05 / DS-05a)

    /// <summary>BM04 v1.4 F-20, F-21, F-22 (E2E-05 / DS-05a): Counts 2 handed-over requests and 1 distinct team while excluding unissued Pending requests, and counts Lab reservations once across multiple Cabinets.</summary>
    [Fact]
    public async Task BM04_WF05_first_handover_distinct_team_and_single_lab_reservation()
    {
        var world = await _factory.WorldAsync();
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "Module WF05");
        var cab2 = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        await Api.OkAsync(ReceiveConsumableAsync(world, world.ConsumableCabinetId, comp, 30));
        await Api.OkAsync(ReceiveConsumableAsync(world, cab2, comp, 20));

        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);

        // Request 1: project borrow request -> Approved -> Ready -> Borrowing (handed over)
        var projectId = await cls.CreateProjectAsync(leader, teamId, (comp, 4));
        await Api.OkAsync(cls.SubmitAsync(leader, projectId));
        var req1 = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, req1));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo1 = await BorrowSteps.UploadPhotoAsync(world.LabStaff, req1, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, req1, Api.Id(photo1, "photoId")));

        // Request 2: supplementary borrow request by SAME team -> Approved -> Ready -> Borrowing (handed over)
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/supplementary-borrow", new
        {
            reason = "Bổ sung linh kiện lần 2",
            components = new[] { new { componentId = comp, quantity = 3 } },
        }));
        var req2 = await TestDb.ReadAsync(_factory, db => db.BorrowRequests
            .Where(r => r.ProjectId == projectId && r.BorrowRequestId != req1)
            .Select(r => r.BorrowRequestId)
            .SingleAsync());
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, req2));
        var photo2 = await BorrowSteps.UploadPhotoAsync(world.LabStaff, req2, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, req2, Api.Id(photo2, "photoId")));

        // Request 3: supplementary borrow request Approved (reserved 5, NOT handed over!)
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/supplementary-borrow", new
        {
            reason = "Bổ sung chờ nhận",
            components = new[] { new { componentId = comp, quantity = 5 } },
        }));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));

        var period = $"fromDate={Day(LabWorld.VietnamToday().AddDays(-1))}&toDate={Day(LabWorld.VietnamToday())}";
        var byClass = await Api.OkAsync(Api.GetAsync(cls.Lecturer, $"/api/reports/borrowing/by-class?{period}"));
        var row = byClass.EnumerateArray().Single(r => Api.Id(r, "classId") == cls.ClassId);

        // F-20: 2 handed-over requests (excludes Approved/unissued req3)
        Assert.Equal(2, Api.Field(row, "requestCount").GetInt32());
        // F-21: 1 distinct team despite 2 handed-over requests
        Assert.Equal(1, Api.Field(row, "teamCount").GetInt32());

        // F-22: On-hand across 2 Cabinets = (30 + 20 - 4 - 3) = 43, and Lab reservation = 5 counted ONCE across Cabinets
        var stockPage = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/reports/inventory/stock-summary?roomId={world.RoomId}&size=200"));
        var compRow = Api.Field(stockPage, "items").EnumerateArray().Single(r => Api.Id(r, "componentId") == comp);
        Assert.Equal(43, Api.Field(compRow, "available").GetInt32());
        Assert.Equal(43, Api.Field(compRow, "systemQuantity").GetInt32());
        var reservedInLab = await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(i => i.ComponentId == comp
                        && i.BorrowRequest.RoomId == world.RoomId
                        && (i.BorrowRequest.Status == "Approved" || i.BorrowRequest.Status == "Ready"))
            .SumAsync(i => i.Quantity));
        Assert.Equal(5, reservedInLab);
    }

    // ================================================================ Closing all remaining Partial TR & API gaps

    /// <summary>BM04 v1.4 TR-02: Tracked unit receipt creates Available unit linked to receipt in compatible Cabinet; incompatible Cabinet rejected.</summary>
    [Fact]
    public async Task BM04_TR02_tracked_unit_receipt_link_and_compatible_cabinet()
    {
        var world = await _factory.WorldAsync();
        var bad = await Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện BM04",
            invoiceNumber = $"HD-TR02-BAD-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId = world.ArduinoId, cabinetId = world.ConsumableCabinetId, quantity = 1, unitPrice = 250000m } },
        });
        Assert.True((int)bad.Status is 400 or 409, $"Incompatible Cabinet must be rejected, got {bad}");

        var good = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện BM04",
            invoiceNumber = $"HD-TR02-OK-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId = world.ArduinoId, cabinetId = world.ReusableCabinetId, quantity = 1, unitPrice = 250000m } },
        }));
        var receiptId = Api.Id(good, "receiptId");
        var unit = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => db.StockReceiptItems.Any(r => r.ReceiptItemId == i.ReceiptItemId && r.ReceiptId == receiptId))
            .Select(i => new { i.ItemId, i.Status, i.CabinetId, i.ReceiptItemId })
            .SingleAsync());
        Assert.Equal("Available", unit.Status);
        Assert.Equal(world.ReusableCabinetId, unit.CabinetId);
        Assert.NotNull(unit.ReceiptItemId);
    }

    /// <summary>BM04 v1.4 TR-03 &amp; TR-05: Untouched receipt cancelled reverses stock and ledger once; repeat cancel returns 409 with persisted state and unchanged stock/ledger.</summary>
    [Fact]
    public async Task BM04_TR03_TR05_untouched_receipt_cancel_reverses_once_and_repeat_denied()
    {
        var world = await _factory.WorldAsync();
        var cab = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "Điện trở TR03-05");
        var receiptId = Api.Id(await Api.OkAsync(ReceiveConsumableAsync(world, cab, comp, 30)), "receiptId");
        Assert.Equal(30, await ConsumableAsync(cab, comp));

        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel", new { reason = "Hủy phiếu chưa đụng" }));
        Assert.Equal(0, await ConsumableAsync(cab, comp));
        var cancelSum = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.ReceiptId == receiptId && t.Type == "ReceiptCancel").SumAsync(t => t.QuantityChange));
        Assert.Equal(-30, cancelSum);
        var cancelRowsBefore = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .CountAsync(t => t.ReceiptId == receiptId && t.Type == "ReceiptCancel"));

        var repeat = await Api.PostAsync(world.Inventory, $"/api/stock-receipts/{receiptId}/cancel", new { reason = "Hủy lần 2" });
        Assert.Equal(HttpStatusCode.Conflict, repeat.Status);
        var status = await TestDb.ReadAsync(_factory, db => db.StockReceipts.Where(r => r.ReceiptId == receiptId).Select(r => r.Status).SingleAsync());
        Assert.Equal("Cancelled", status);
        Assert.Equal(0, await ConsumableAsync(cab, comp));
        var cancelRowsAfter = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .CountAsync(t => t.ReceiptId == receiptId && t.Type == "ReceiptCancel"));
        Assert.Equal(cancelRowsBefore, cancelRowsAfter);
    }

    /// <summary>BM04 v1.4 TR-07: Roster import enrolls valid students as Studying and skips duplicate enrollment on re-import.</summary>
    [Fact]
    public async Task BM04_TR07_roster_import_enrolls_studying_and_skips_duplicate()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var n = LabWorld.Next();
        var csv = "MSSV;Họ tên;Email;Ngành;Khóa\n"
                  + $"R7A{n:D5};SV Roster 1;r7a{n}@example.test;SE;K20\n"
                  + $"R7B{n:D5};SV Roster 2;r7b{n}@example.test;SE;K20\n";

        async Task<ApiResult> UploadAsync()
        {
            var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
            file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
            return await Api.PostAsync(world.Admin, $"/api/classes/{cls.ClassId}/roster",
                new MultipartFormDataContent { { file, "file", "roster.csv" } });
        }

        var first = await Api.OkAsync(UploadAsync());
        Assert.Equal(2, Api.Field(first, "enrolledStudents").GetInt32());

        var second = await UploadAsync();
        Assert.Equal(HttpStatusCode.Conflict, second.Status);
        var count = await TestDb.ReadAsync(_factory, db => db.ClassStudents
            .CountAsync(s => s.ClassId == cls.ClassId && s.Status == "Studying"));
        Assert.Equal(2, count);
    }

    /// <summary>BM04 v1.4 TR-12, TR-13, TR-17, TR-19, TR-20: Submit links 1 Pending request; withdraw cancels request with 0 ledger; reject clears reservation; resubmit transitions Rejected → Submitted.</summary>
    [Fact]
    public async Task BM04_TR12_TR13_TR17_TR19_TR20_project_submit_withdraw_reject_and_resubmit()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        var projectId = await cls.CreateProjectAsync(leader, teamId, (world.ResistorId, 3));

        // TR-12 & TR-17: Draft -> Submitted creates 1 linked Pending request
        await Api.OkAsync(cls.SubmitAsync(leader, projectId));
        var req1 = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        Assert.Equal("Pending", await BorrowSteps.StatusAsync(leader.Client, req1));

        // TR-20: Withdraw Submitted -> Draft cancels request with 0 ledger
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/withdraw", new { }));
        Assert.Equal("Cancelled", await BorrowSteps.StatusAsync(leader.Client, req1));
        Assert.Equal(0, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == req1)));

        // Re-submit & Reject (TR-19: no remaining reservation)
        await Api.OkAsync(cls.SubmitAsync(leader, projectId));
        var req2 = await TestDb.ReadAsync(_factory, db => db.BorrowRequests
            .Where(r => r.ProjectId == projectId && r.Status == "Pending").Select(r => r.BorrowRequestId).SingleAsync());
        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/reject", new { reason = "Bổ sung sơ đồ khối" }));
        Assert.Equal("Rejected", await BorrowSteps.StatusAsync(leader.Client, req2));
        var reservedAfterReject = await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(i => i.BorrowRequestId == req2 && (i.BorrowRequest.Status == "Approved" || i.BorrowRequest.Status == "Ready"))
            .SumAsync(i => i.Quantity));
        Assert.Equal(0, reservedAfterReject);

        // TR-13: Rejected -> Submitted on resubmit
        await Api.OkAsync(cls.SubmitAsync(leader, projectId));
        var projAfter = await Api.OkAsync(Api.GetAsync(leader.Client, $"/api/projects/{projectId}"));
        Assert.Equal("Submitted", Api.Text(projAfter, "status"));
    }

    /// <summary>BM04 v1.4 TR-21, TR-22, TR-24, TR-29: Approved->Cancelled releases reservation; Lab Accept sets Ready without debit; handover posts once; repeat handover denied with unchanged stock/ledger.</summary>
    [Fact]
    public async Task BM04_TR21_TR22_TR24_TR29_cancel_approved_accept_handover_and_repeat_denial()
    {
        var world = await _factory.WorldAsync();
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "IC TR21-29");
        await Api.OkAsync(ReceiveConsumableAsync(world, world.ConsumableCabinetId, comp, 20));

        // TR-22: Approved -> Cancelled releases reservation
        var clsA = await world.CreateClassAsync();
        var (leaderA, projA) = await clsA.SubmittedProjectAsync((comp, 4));
        var reqA = await BorrowSteps.BorrowRequestIdAsync(leaderA.Client, projA);
        await Api.OkAsync(BorrowSteps.ApproveAsync(clsA.Lecturer, projA));
        await Api.OkAsync(Api.PostAsync(leaderA.Client, $"/api/borrow-requests/{reqA}/cancel", new { reason = "Hủy trước chuẩn bị" }));
        Assert.Equal("Cancelled", await BorrowSteps.StatusAsync(leaderA.Client, reqA));
        Assert.Equal(0, await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(i => i.BorrowRequestId == reqA && (i.BorrowRequest.Status == "Approved" || i.BorrowRequest.Status == "Ready")).SumAsync(i => i.Quantity)));

        // TR-21, TR-24, TR-29
        var clsB = await world.CreateClassAsync();
        var (leaderB, projB) = await clsB.SubmittedProjectAsync((comp, 5));
        var reqB = await BorrowSteps.BorrowRequestIdAsync(leaderB.Client, projB);
        await Api.OkAsync(BorrowSteps.ApproveAsync(clsB.Lecturer, projB));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, reqB));
        Assert.Equal("Ready", await BorrowSteps.StatusAsync(leaderB.Client, reqB));
        Assert.Equal(20, await ConsumableAsync(world.ConsumableCabinetId, comp));

        _factory.CardChecker.StudentCodeOnCard = leaderB.StudentCode;
        var photo = Api.Id(await BorrowSteps.UploadPhotoAsync(world.LabStaff, reqB, "Issue"), "photoId");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, reqB, photo));
        Assert.Equal("Borrowing", await BorrowSteps.StatusAsync(leaderB.Client, reqB));
        Assert.Equal(15, await ConsumableAsync(world.ConsumableCabinetId, comp));
        var txBefore = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == reqB));

        // TR-29: repeat handover denied; state, stock, ledger unchanged
        var repeat = await BorrowSteps.IssueAllAsync(world, reqB, photo);
        Assert.True((int)repeat.Status >= 400, $"Repeat handover must fail, got {repeat}");
        Assert.Equal("Borrowing", await BorrowSteps.StatusAsync(leaderB.Client, reqB));
        Assert.Equal(15, await ConsumableAsync(world.ConsumableCabinetId, comp));
        Assert.Equal(txBefore, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.BorrowRequestId == reqB)));
    }

    /// <summary>BM04 v1.4 TR-33, TR-36, TR-38, TR-41, TR-42: Full audit lifecycle verifying snapshot/no-posting, recount clears counts, cancel Submitted denied, Lost unit retains code &amp; decrements once, repeat approve denied.</summary>
    [Fact]
    public async Task BM04_TR33_TR36_TR38_TR41_TR42_audit_recount_lost_code_retention_and_denials()
    {
        var world = await _factory.WorldAsync();
        var cab = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var receipt = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện BM04",
            invoiceNumber = $"HD-TR38-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId = world.ArduinoId, cabinetId = cab, quantity = 2, unitPrice = 250000m } },
        }));
        var receiptId = Api.Id(receipt, "receiptId");
        var units = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => db.StockReceiptItems.Any(r => r.ReceiptItemId == i.ReceiptItemId && r.ReceiptId == receiptId))
            .Select(i => new { i.ItemId, i.ItemCode })
            .ToListAsync());
        var target = units[0];

        // TR-33: Start audit -> InProgress, no posting
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId = cab })), "auditId");
        Assert.Equal(0, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId)));

        // Submit -> TR-36 Recount returns to InProgress, no posting
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit",
            new { consumables = Array.Empty<object>(), missingItemIds = new[] { target.ItemId }, extras = Array.Empty<object>() }));
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/recount", new { reason = "Kiểm lại mã thiết bị" }));
        var afterRecount = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}"));
        Assert.Equal("InProgress", Api.Text(afterRecount, "status"));
        Assert.Equal("Available", await ItemStatusAsync(target.ItemId));
        Assert.Equal(0, await TestDb.ReadAsync(_factory, db => db.InventoryAuditCounts.CountAsync(c => c.AuditId == auditId)));
        Assert.Equal(0, await TestDb.ReadAsync(_factory, db => db.InventoryAuditExtras.CountAsync(e => e.AuditId == auditId)));
        Assert.Equal("Kiểm lại mã thiết bị", await TestDb.ReadAsync(_factory, db => db.InventoryAudits.Where(a => a.AuditId == auditId).Select(a => a.ReviewNote).SingleAsync()));
        Assert.Equal(0, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId)));

        // Re-submit -> TR-41 Cancel while Submitted denied (409), state/stock/ledger unchanged
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit",
            new { consumables = Array.Empty<object>(), missingItemIds = new[] { target.ItemId }, extras = Array.Empty<object>() }));
        var cancelSubmitted = await Api.SendAsync(world.LabStaff, HttpMethod.Delete, $"/api/inventory-audits/{auditId}", null);
        Assert.Equal(HttpStatusCode.Conflict, cancelSubmitted.Status);
        Assert.Equal("Submitted", Api.Text(await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}")), "status"));

        // TR-38: Approve -> Lost, retains ItemCode, single decrement linked to AuditId
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Xác nhận mất 1 unit" }));
        var lostUnit = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => i.ItemId == target.ItemId).Select(i => new { i.Status, i.ItemCode }).SingleAsync());
        Assert.Equal("Lost", lostUnit.Status);
        Assert.Equal(target.ItemCode, lostUnit.ItemCode);
        var auditTxCount = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId));
        Assert.Equal(1, auditTxCount);

        // TR-42: Repeat approve returns 409, status & ledger count unchanged
        var repeatApprove = await Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Duyệt lại" });
        Assert.Equal(HttpStatusCode.Conflict, repeatApprove.Status);
        Assert.Equal("Completed", Api.Text(await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}")), "status"));
        Assert.Equal(auditTxCount, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId)));
    }

    /// <summary>BM04 v1.4 F-18-AP: Unauthorised Staff from another Lab is denied submitting an audit count (403 Forbidden).</summary>
    [Fact]
    public async Task BM04_F18_AP_other_lab_staff_cannot_submit_audit_count()
    {
        var world = await _factory.WorldAsync();
        var cab = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 15);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId = cab })), "auditId");

        var n = LabWorld.Next();
        var otherUser = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"strangerstaff{n}",
            email = $"strangerstaff{n}@smartlab.test",
            password = ApiFactory.UserPassword,
            fullName = $"NV Lab Khác {n}",
            role = "LabStaff",
        }));
        var otherRoom = Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms", new { roomName = $"Lab Khác F18 {n}" })), "roomId");
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{otherRoom}/staff", new { userId = Api.Id(otherUser, "userId") }));
        var otherStaff = await Api.LoginAsync(_factory, $"strangerstaff{n}", ApiFactory.UserPassword);

        var attempt = await Api.PostAsync(otherStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = world.ResistorId, countedQuantity = 10 } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        });

        Assert.Equal(HttpStatusCode.Forbidden, attempt.Status);
        Assert.Equal("InProgress", Api.Text(await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}")), "status"));
    }

    // ================================================================ Closing remaining PDF Unit/API & ImplDiff checks

    /// <summary>BM04 v1.4 TC-F-07-AI: Rejected excess quantity approval leaves request Pending with 0 partial reservation.</summary>
    [Fact]
    public async Task BM04_F07_AI_rejected_excess_quantity_leaves_no_partial_reservation()
    {
        var world = await _factory.WorldAsync();
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "IC F07-AI");
        await Api.OkAsync(ReceiveConsumableAsync(world, world.ConsumableCabinetId, comp, 5));
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((comp, 3));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        var detail = await BorrowSteps.DetailAsync(cls.Lecturer, requestId);
        var lineId = Api.Id(Api.Field(detail, "items")[0], "borrowItemId");

        var attempt = await Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/approve", new
        {
            adjustments = new[] { new { borrowItemId = lineId, approvedQuantity = 10, note = "Vượt tồn kho" } },
        });

        Assert.True((int)attempt.Status >= 400, $"Excess quantity approval must fail, got {attempt}");
        Assert.Equal("Pending", await BorrowSteps.StatusAsync(leader.Client, requestId));
        var reserved = await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(i => i.BorrowRequestId == requestId && (i.BorrowRequest.Status == "Approved" || i.BorrowRequest.Status == "Ready"))
            .SumAsync(i => i.Quantity));
        Assert.Equal(0, reserved);
    }

    /// <summary>BM04 v1.4 TC-F-08-UA: Initial Lab Accept with an invalid (past) pickupDate is refused (400) and request remains Approved (note: null defaults to today by design; missing pickupDate on reschedule is enforced by ChangePickupDateRequestValidator).</summary>
    [Fact]
    public async Task BM04_F08_UA_initial_lab_accept_invalid_past_pickup_date_is_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));

        var attempt = await Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/lab-accept",
            new { pickupDate = DateTime.UtcNow.AddDays(-2) });

        Assert.Equal(HttpStatusCode.BadRequest, attempt.Status);
        Assert.Equal("Approved", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    /// <summary>BM04 v1.4 TC-F-12-AI: Invalid BORROW_REMINDER_HOUR values via PUT /api/system-settings are refused (400) and stored value is unchanged.</summary>
    [Fact]
    public async Task BM04_F12_AI_invalid_reminder_hour_via_api_is_refused()
    {
        var world = await _factory.WorldAsync();
        var before = await TestDb.ReadAsync(_factory, db => db.SystemSettings
            .Where(s => s.SettingKey == "BORROW_REMINDER_HOUR").Select(s => s.SettingValue).FirstOrDefaultAsync());

        foreach (var bad in new[] { "24", "-1", "abc", "" })
        {
            var resp = await Api.PutAsync(world.Admin, "/api/system-settings/BORROW_REMINDER_HOUR", new { value = bad });
            Assert.Equal(HttpStatusCode.BadRequest, resp.Status);
        }

        var after = await TestDb.ReadAsync(_factory, db => db.SystemSettings
            .Where(s => s.SettingKey == "BORROW_REMINDER_HOUR").Select(s => s.SettingValue).FirstOrDefaultAsync());
        Assert.Equal(before, after);
    }

    /// <summary>BM04 v1.4 TC-F-18-AI: Invalid (negative) or duplicate component counts submitted to audit API are refused (400) with unchanged audit, stock and ledger.</summary>
    [Fact]
    public async Task BM04_F18_AI_invalid_or_duplicate_audit_count_submission_is_refused()
    {
        var world = await _factory.WorldAsync();
        var cab = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 15);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId = cab })), "auditId");

        var negative = await Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = world.ResistorId, countedQuantity = -1 } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        });
        var duplicate = await Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[]
            {
                new { componentId = world.ResistorId, countedQuantity = 10 },
                new { componentId = world.ResistorId, countedQuantity = 12 },
            },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        });

        Assert.Equal(HttpStatusCode.BadRequest, negative.Status);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.Status);
        Assert.Equal("InProgress", Api.Text(await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}")), "status"));
        Assert.Equal(15, await ConsumableAsync(cab, world.ResistorId));
        Assert.Equal(0, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.AuditId == auditId)));
    }

    /// <summary>BM04 v1.4 TC-F-22-UB: Boundary where Lab reservation equals on-hand available stock (net remaining = 0) blocks any further reservation.</summary>
    [Fact]
    public async Task BM04_F22_UB_reservation_equals_available_boundary()
    {
        var world = await _factory.WorldAsync();
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "Biên F22");
        await Api.OkAsync(ReceiveConsumableAsync(world, world.ConsumableCabinetId, comp, 10));

        var cls = await world.CreateClassAsync();
        var (_, proj1) = await cls.SubmittedProjectAsync((comp, 10));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, proj1));

        var reserved = await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(i => i.ComponentId == comp && i.BorrowRequest.RoomId == world.RoomId && (i.BorrowRequest.Status == "Approved" || i.BorrowRequest.Status == "Ready"))
            .SumAsync(i => i.Quantity));
        Assert.Equal(10, reserved);
        Assert.Equal(10, await ConsumableAsync(world.ConsumableCabinetId, comp));

        // Requesting 1 more unit must fail at submission because available - reserved == 0
        var leader2 = await cls.CreateStudentAsync();
        var team2 = await cls.CreateTeamAsync(leader2);
        var proj2 = await cls.CreateProjectAsync(leader2, team2, (comp, 1));
        var overBoundary = await cls.SubmitAsync(leader2, proj2);
        Assert.Equal(HttpStatusCode.BadRequest, overBoundary.Status);
        Assert.Contains("còn 0", overBoundary.Message);
    }

    /// <summary>BM04 v1.4 TC-F-04-AP (ImplDiff - Lab Staff actor): Assigned Lab Staff succeeds; Inventory Manager and cross-Lab Staff denied (403) with unchanged stock and ledger.</summary>
    [Fact]
    public async Task BM04_F04_AP_lab_staff_allowed_unauthorized_denied_stock_and_ledger_unchanged()
    {
        var world = await _factory.WorldAsync();
        var c1 = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var c2 = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var comp = await NewConsumableComponentAsync(world, world.RoomId, "Chuyển F04-AP");
        await Api.OkAsync(ReceiveConsumableAsync(world, c1, comp, 20));

        // Assigned Lab Staff succeeds
        await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/consumable-stocks/move",
            new { componentId = comp, fromCabinetId = c1, toCabinetId = c2, quantity = 4, reason = "Chuyển hợp lệ" }));
        Assert.Equal(16, await ConsumableAsync(c1, comp));
        Assert.Equal(4, await ConsumableAsync(c2, comp));
        var txBefore = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.ComponentId == comp));

        // Inventory Manager denied (403)
        var byInv = await Api.PostAsync(world.Inventory, "/api/consumable-stocks/move",
            new { componentId = comp, fromCabinetId = c1, toCabinetId = c2, quantity = 2, reason = "Trái quyền" });
        Assert.Equal(HttpStatusCode.Forbidden, byInv.Status);
        Assert.Equal(16, await ConsumableAsync(c1, comp));
        Assert.Equal(4, await ConsumableAsync(c2, comp));
        Assert.Equal(txBefore, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.ComponentId == comp)));

        // Cross-Lab Staff denied (403)
        var n = LabWorld.Next();
        var otherUser = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"otherf04{n}", email = $"otherf04{n}@smartlab.test", password = ApiFactory.UserPassword, fullName = $"NV Lab Khác {n}", role = "LabStaff",
        }));
        var otherRoom = Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms", new { roomName = $"Lab Khác F04 {n}" })), "roomId");
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{otherRoom}/staff", new { userId = Api.Id(otherUser, "userId") }));
        var otherStaff = await Api.LoginAsync(_factory, $"otherf04{n}", ApiFactory.UserPassword);

        var byOtherLab = await Api.PostAsync(otherStaff, "/api/consumable-stocks/move",
            new { componentId = comp, fromCabinetId = c1, toCabinetId = c2, quantity = 2, reason = "Khác Lab" });
        Assert.Equal(HttpStatusCode.Forbidden, byOtherLab.Status);
        Assert.Equal(16, await ConsumableAsync(c1, comp));
        Assert.Equal(4, await ConsumableAsync(c2, comp));
        Assert.Equal(txBefore, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.ComponentId == comp)));
    }

    /// <summary>BM04 v1.4 TC-TR-37 (ImplDiff - delete InProgress audit): Unauthorised user denied (403); authorised Lab Staff deletes InProgress audit (404 afterwards) with unchanged stock and ledger.</summary>
    [Fact]
    public async Task BM04_TR37_authorized_cancel_deletes_inprogress_audit_stock_and_ledger_unchanged()
    {
        var world = await _factory.WorldAsync();
        var cab = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 18);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId = cab })), "auditId");
        var txBefore = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.CabinetId == cab));

        var n = LabWorld.Next();
        var otherUser = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"othertr37{n}", email = $"othertr37{n}@smartlab.test", password = ApiFactory.UserPassword, fullName = $"NV Lab Khác {n}", role = "LabStaff",
        }));
        var otherRoom = Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms", new { roomName = $"Lab Khác TR37 {n}" })), "roomId");
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{otherRoom}/staff", new { userId = Api.Id(otherUser, "userId") }));
        var otherStaff = await Api.LoginAsync(_factory, $"othertr37{n}", ApiFactory.UserPassword);

        var byStranger = await Api.SendAsync(otherStaff, HttpMethod.Delete, $"/api/inventory-audits/{auditId}", null);
        Assert.Equal(HttpStatusCode.Forbidden, byStranger.Status);

        await Api.OkAsync(Api.SendAsync(world.LabStaff, HttpMethod.Delete, $"/api/inventory-audits/{auditId}", null));

        var afterGet = await Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}");
        Assert.Equal(HttpStatusCode.NotFound, afterGet.Status);
        Assert.Equal(18, await ConsumableAsync(cab, world.ResistorId));
        Assert.Equal(txBefore, await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.CountAsync(t => t.CabinetId == cab)));
    }
}
