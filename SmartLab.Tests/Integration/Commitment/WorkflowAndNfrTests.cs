using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Commitment;

/// <summary>
/// End-to-end tests of the main scenario of each workflow (WF-01 to WF-05, through the public API) and the automated
/// measurements of NFR-02, NFR-03 and NFR-04 of the Review 2 Commitment.
/// </summary>
[Collection(ApiCollection.Name)]
public class WorkflowAndNfrTests
{
    private readonly ApiFactory _factory;

    public WorkflowAndNfrTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd");

    private Task<int> ConsumableAsync(Guid cabinetId, Guid componentId)
        => TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.CabinetId == cabinetId && s.ComponentId == componentId).Select(s => s.Quantity).FirstOrDefaultAsync());

    private async Task<Guid> ConsumableComponentAsync(LabWorld world, Guid roomId, string name)
    {
        var category = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/categories", new { categoryName = $"Danh mục {LabWorld.Next()}" }));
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

    /// <summary>Project of a fresh class taken from submission to Borrowing; returns the class, the leader and the request.</summary>
    private async Task<(TestClass Cls, TestStudent Leader, Guid RequestId)> HandedOverAsync(LabWorld world, TestClass? cls = null)
    {
        cls ??= await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
        return (cls, leader, requestId);
    }

    // ================================================================ end-to-end workflows

    /// <summary>DS-01a: set up a lab and two Cabinets, receive mixed stock, move 10 resistors; the lab total stays 300.</summary>
    [Fact]
    public async Task E2E_WF01_lab_setup_receipt_and_move_keep_the_lab_total()
    {
        var world = await _factory.WorldAsync();
        var room = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms", new { roomName = $"Lab A {LabWorld.Next()}" }));
        var roomId = Api.Id(room, "roomId");
        var n = LabWorld.Next();
        var staffUser = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"laba{n}", email = $"laba{n}@smartlab.test", password = ApiFactory.UserPassword, fullName = "Nhân viên lab A", role = "LabStaff",
        }));
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{roomId}/staff", new { userId = Api.Id(staffUser, "userId") }));
        var staff = await Api.LoginAsync(_factory, $"laba{n}", ApiFactory.UserPassword);
        var c01 = Api.Id(await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/cabinets", new { cabinetName = "C01", roomId, trackingType = "CONSUMABLE" })), "cabinetId");
        var c02 = Api.Id(await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/cabinets", new { cabinetName = "C02", roomId, trackingType = "CONSUMABLE" })), "cabinetId");
        var resistor = await ConsumableComponentAsync(world, roomId, "Điện trở 1k");
        var capacitor = await ConsumableComponentAsync(world, roomId, "Tụ 10uF");

        await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-WF01-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new object[]
            {
                new { componentId = resistor, cabinetId = c01, quantity = 100, unitPrice = 500m },
                new { componentId = capacitor, cabinetId = c01, quantity = 50, unitPrice = 800m },
                new { componentId = resistor, cabinetId = c02, quantity = 200, unitPrice = 500m },
            },
        }));
        await Api.OkAsync(Api.PostAsync(staff, "/api/consumable-stocks/move",
            new { componentId = resistor, fromCabinetId = c01, toCabinetId = c02, quantity = 10, reason = "Sắp xếp lại" }));

        Assert.Equal(90, await ConsumableAsync(c01, resistor));
        Assert.Equal(50, await ConsumableAsync(c01, capacitor));
        Assert.Equal(210, await ConsumableAsync(c02, resistor));
        var moves = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.ComponentId == resistor && (t.CabinetId == c01 || t.CabinetId == c02) && t.ReceiptId == null)
            .SumAsync(t => t.QuantityChange));
        Assert.Equal(0, moves);
        Assert.Equal(300, await ConsumableAsync(c01, resistor) + await ConsumableAsync(c02, resistor));
    }

    /// <summary>DS-02a: new semester and course, a class with its lecturer and a roster of two valid students.</summary>
    [Fact]
    public async Task E2E_WF02_class_setup_lecturer_and_roster()
    {
        var world = await _factory.WorldAsync();
        var n = LabWorld.Next();
        var start = LabWorld.VietnamToday().AddDays(300 + n);
        var semester = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/semesters", new { startDate = start, endDate = start.AddDays(100) }));
        var course = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/courses",
            new { courseCode = $"EMB{n}", courseName = "Hệ thống nhúng", credits = 3, isActive = true, roomId = world.RoomId }));
        var cls = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes",
            new { courseId = Api.Id(course, "courseId"), semesterId = Api.Id(semester, "semesterId"), maxStudents = 30 }));
        var classId = Api.Id(cls, "classId");
        await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes/assign-instructor",
            new { classId, instructorCode = $"GVE{n}", fullName = $"Giảng viên E{n}", email = $"gve{n}@example.test" }));

        var csv = "MSSV;Họ tên;Email;Ngành;Khóa\n"
                  + $"WA{n:D6};Sinh viên Một;wa{n}@example.test;SE;K20\n"
                  + $"WB{n:D6};Sinh viên Hai;wb{n}@example.test;SE;K20\n";
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(csv));
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        var import = await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/classes/{classId}/roster",
            new MultipartFormDataContent { { file, "file", "roster.csv" } }));

        Assert.Equal(2, Api.Field(import, "enrolledStudents").GetInt32());
        var read = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/classes/{classId}"));
        Assert.Equal($"Giảng viên E{n}", Api.Text(read, "instructorName"));
        Assert.Equal(Api.Id(semester, "semesterId"), Api.Id(read, "semesterId"));
        var studying = await TestDb.ReadAsync(_factory, db => db.ClassStudents.CountAsync(s => s.ClassId == classId && s.Status == "Studying"));
        Assert.Equal(2, studying);
    }

    /// <summary>DS-03a: team formed by invitation, project approved, lab accepts, handover, return slip, full return.</summary>
    [Fact]
    public async Task E2E_WF03_team_project_borrow_and_return()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var member = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = member.StudentProfileId }));
        await Api.OkAsync(Api.PutAsync(member.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Accepted" }));
        var projectId = await cls.CreateProjectAsync(leader, teamId, (world.ResistorId, 5));
        await Api.OkAsync(cls.SubmitAsync(leader, projectId));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        var before = await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId);

        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
        Assert.Equal(before - 5, await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId));
        var slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, leader.Client, requestId);
        await Api.OkAsync(BorrowSteps.ReturnAllAsync(world, requestId, slipId));

        Assert.Equal("Returned", await BorrowSteps.StatusAsync(leader.Client, requestId));
        Assert.Equal(before, await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId));
        var ledger = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.Where(t => t.BorrowRequestId == requestId).SumAsync(t => t.QuantityChange));
        Assert.Equal(0, ledger);
    }

    /// <summary>DS-04a: system count 10, physical count 8; after approval stock is 8 and the -2 is linked to the audit.</summary>
    [Fact]
    public async Task E2E_WF04_audit_corrects_the_stock_with_evidence()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);

        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId })), "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = world.ResistorId, countedQuantity = 8 } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        }));
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Đã đối chiếu" }));

        Assert.Equal(8, await ConsumableAsync(cabinetId, world.ResistorId));
        var audit = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/inventory-audits/{auditId}"));
        Assert.Equal("Completed", Api.Text(audit, "status"));
        var correction = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.Where(t => t.AuditId == auditId).SumAsync(t => t.QuantityChange));
        Assert.Equal(-2, correction);
    }

    /// <summary>DS-05a: two handovers of one class in the period give two requests in the reports; stock matches the cabinets.</summary>
    [Fact]
    public async Task E2E_WF05_reports_match_the_records()
    {
        var world = await _factory.WorldAsync();
        var (cls, _, _) = await HandedOverAsync(world);
        await HandedOverAsync(world, cls);
        var period = $"fromDate={Day(LabWorld.VietnamToday().AddDays(-1))}&toDate={Day(LabWorld.VietnamToday())}";

        var rows = await Api.OkAsync(Api.GetAsync(cls.Lecturer, $"/api/reports/borrowing/by-class?{period}"));
        var summary = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/reports/borrowing/summary?{period}&classId={cls.ClassId}"));
        var stock = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/reports/inventory/stock-summary?roomId={world.RoomId}&size=200"));

        var row = rows.EnumerateArray().Single(r => Api.Id(r, "classId") == cls.ClassId);
        Assert.Equal(2, Api.Field(row, "requestCount").GetInt32());
        Assert.Equal(4, Api.Field(row, "holdingQuantity").GetInt32());
        Assert.Equal(2, Api.Field(summary, "totalRequests").GetInt32());
        var resistors = Api.Field(stock, "items").EnumerateArray().Single(r => Api.Id(r, "componentId") == world.ResistorId);
        var inCabinets = await TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.ComponentId == world.ResistorId && s.Cabinet.RoomId == world.RoomId).SumAsync(s => s.Quantity));
        Assert.Equal(inCabinets, Api.Field(resistors, "available").GetInt32());
    }

    // ================================================================ NFR-02 stock consistency

    [Fact]
    public async Task NFR02_two_approvals_racing_for_the_last_unit_reserve_it_once()
    {
        var world = await _factory.WorldAsync();
        var category = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/categories", new { categoryName = $"Hiếm {LabWorld.Next()}" }));
        var component = Api.Id(await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/components", new
        {
            categoryId = Api.Id(category, "categoryId"),
            componentName = $"Bo mạch hiếm {LabWorld.Next()}",
            trackingType = "REUSABLE",
            minStock = 0,
            roomIds = new[] { world.RoomId },
        })), "componentId");
        await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-NFR02-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId = component, cabinetId = world.ReusableCabinetId, quantity = 1, unitPrice = 1000m } },
        }));
        var cls = await world.CreateClassAsync();
        var (_, projectA) = await cls.SubmittedProjectAsync((component, 1));
        var (_, projectB) = await cls.SubmittedProjectAsync((component, 1));

        var results = await Task.WhenAll(BorrowSteps.ApproveAsync(cls.Lecturer, projectA), BorrowSteps.ApproveAsync(cls.Lecturer, projectB));

        Assert.Equal(1, results.Count(r => (int)r.Status < 300));
        var reserved = await TestDb.ReadAsync(_factory, db => db.BorrowItems
            .Where(i => i.ComponentId == component && (i.BorrowRequest.Status == "Approved" || i.BorrowRequest.Status == "Ready"))
            .SumAsync(i => i.Quantity));
        Assert.Equal(1, reserved);
    }

    [Fact]
    public async Task NFR02_repeated_handover_does_not_change_stock_twice()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 3));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        var before = await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId);

        var first = await BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId"));
        var second = await BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId"));

        Assert.True((int)first.Status < 300, $"First handover failed: {first}");
        Assert.True((int)second.Status >= 400, $"Second handover must be refused, got {second}");
        Assert.Equal(before - 3, await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId));
        var ledger = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions.Where(t => t.BorrowRequestId == requestId).SumAsync(t => t.QuantityChange));
        Assert.Equal(-3, ledger);
    }

    // ================================================================ NFR-03 access control

    [Fact]
    public async Task NFR03_valid_tokens_cannot_act_outside_their_class_or_lab()
    {
        var world = await _factory.WorldAsync();
        var classA = await world.CreateClassAsync();
        var classB = await world.CreateClassAsync();
        var (studentA, projectA) = await classA.SubmittedProjectAsync((world.ResistorId, 2));
        var studentB = await classB.CreateStudentAsync();
        var requestA = await BorrowSteps.BorrowRequestIdAsync(studentA.Client, projectA);
        var n = LabWorld.Next();
        var otherRoom = Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms", new { roomName = $"Lab B {n}" })), "roomId");
        var otherStaffUser = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"labb{n}", email = $"labb{n}@smartlab.test", password = ApiFactory.UserPassword, fullName = "Nhân viên lab B", role = "LabStaff",
        }));
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{otherRoom}/staff", new { userId = Api.Id(otherStaffUser, "userId") }));
        var otherStaff = await Api.LoginAsync(_factory, $"labb{n}", ApiFactory.UserPassword);
        var resistorsBefore = await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId);

        var attempts = new[]
        {
            await BorrowSteps.ApproveAsync(classB.Lecturer, projectA),
            await Api.GetAsync(classB.Lecturer, $"/api/classes/{classA.ClassId}/students"),
            await Api.GetAsync(studentB.Client, $"/api/borrow-requests/{requestA}"),
            await Api.PostAsync(otherStaff, "/api/consumable-stocks/move",
                new { componentId = world.ResistorId, fromCabinetId = world.ConsumableCabinetId, toCabinetId = world.ReusableCabinetId, quantity = 1 }),
            await Api.PostAsync(otherStaff, "/api/inventory-audits", new { cabinetId = world.ConsumableCabinetId }),
        };

        Assert.All(attempts, a => Assert.True((int)a.Status is 403 or 404, $"Out-of-scope request succeeded or failed oddly: {a}"));
        Assert.Equal("Pending", await BorrowSteps.StatusAsync(studentA.Client, requestA));
        Assert.Equal(resistorsBefore, await ConsumableAsync(world.ConsumableCabinetId, world.ResistorId));
    }

    // ================================================================ NFR-04 traceability

    [Fact]
    public async Task NFR04_every_stock_change_records_type_quantity_actor_time_and_reference()
    {
        var world = await _factory.WorldAsync();
        var started = DateTime.UtcNow.AddSeconds(-5);
        var cabinetA = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 20);
        var cabinetB = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/consumable-stocks/move",
            new { componentId = world.ResistorId, fromCabinetId = cabinetA, toCabinetId = cabinetB, quantity = 5, reason = "Chia tủ" }));
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId = cabinetB })), "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit", new
        {
            consumables = new[] { new { componentId = world.ResistorId, countedQuantity = 4 } },
            missingItemIds = Array.Empty<Guid>(),
            extras = Array.Empty<object>(),
        }));
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Thiếu 1" }));
        var (_, leader, requestId) = await HandedOverAsync(world);
        var slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, leader.Client, requestId);
        await Api.OkAsync(BorrowSteps.ReturnAllAsync(world, requestId, slipId));

        var rows = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.CreatedAt >= started && (t.CabinetId == cabinetA || t.CabinetId == cabinetB || t.BorrowRequestId == requestId))
            .Select(t => new { t.Type, t.QuantityChange, t.CreatedBy, t.CreatedAt, t.ReceiptId, t.BorrowRequestId, t.AuditId, t.Reason })
            .ToListAsync());

        var kinds = rows.Select(r => r.Type).Distinct().ToList();
        Assert.True(kinds.Count >= 4, $"Expected receipt, move, audit and borrow/return rows, got {string.Join(", ", kinds)}");
        Assert.All(rows, r =>
        {
            Assert.False(string.IsNullOrWhiteSpace(r.Type));
            Assert.NotEqual(0, r.QuantityChange);
            Assert.NotEqual(Guid.Empty, r.CreatedBy);
            Assert.True(r.CreatedAt >= started);
            Assert.True(r.ReceiptId != null || r.BorrowRequestId != null || r.AuditId != null || !string.IsNullOrWhiteSpace(r.Reason),
                $"Row {r.Type} has no reference or reason");
        });
    }
}
