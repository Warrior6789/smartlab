using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Commitment;

/// <summary>
/// API tests of the mandatory features of the Review 2 Commitment that the older test classes did not cover:
/// the method name starts with the feature ID used in Report 5.
/// </summary>
[Collection(ApiCollection.Name)]
public class FeatureTests
{
    private readonly ApiFactory _factory;

    public FeatureTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static string Day(DateOnly d) => d.ToString("yyyy-MM-dd");

    /// <summary>A second lab with its own lab staff, for the cross-lab cases.</summary>
    private static async Task<(Guid RoomId, HttpClient Staff)> OtherLabAsync(LabWorld world)
    {
        var n = LabWorld.Next();
        var room = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms", new { roomName = $"Phòng khác {n}" }));
        var roomId = Api.Id(room, "roomId");
        var user = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"labkhac{n}",
            email = $"labkhac{n}@smartlab.test",
            password = ApiFactory.UserPassword,
            fullName = $"Nhân viên lab khác {n}",
            role = "LabStaff",
        }));
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{roomId}/staff", new { userId = Api.Id(user, "userId") }));
        return (roomId, await Api.LoginAsync(world.Factory, $"labkhac{n}", ApiFactory.UserPassword));
    }

    private static async Task<Guid> CategoryAsync(LabWorld world)
        => Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/categories", new { categoryName = $"Bo mạch {LabWorld.Next()}" })), "categoryId");

    private static async Task<Guid> HighValueComponentAsync(LabWorld world)
    {
        var component = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/components", new
        {
            categoryId = await CategoryAsync(world),
            componentName = $"Raspberry Pi 5 bản {LabWorld.Next()}",
            trackingType = "HIGH_VALUE",
            unit = "cái",
            minStock = 0,
            roomIds = new[] { world.RoomId },
        }));
        return Api.Id(component, "componentId");
    }

    // ================================================================ F-02 catalog and tracking types

    [Fact]
    public async Task F02_inventory_manager_creates_a_high_value_component()
    {
        var world = await _factory.WorldAsync();

        var id = await HighValueComponentAsync(world);

        var read = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/components/{id}"));
        Assert.Equal("HIGH_VALUE", Api.Text(read, "trackingType"));
        Assert.False(string.IsNullOrWhiteSpace(Api.Text(read, "componentCode")));
    }

    [Fact]
    public async Task F02_high_value_receipt_creates_one_unit_per_serial()
    {
        var world = await _factory.WorldAsync();
        var componentId = await HighValueComponentAsync(world);
        var cabinetId = await StockSteps.NewCabinetAsync(world, "HIGH_VALUE");
        var n = LabWorld.Next();

        var receipt = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-HV-{n}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[]
            {
                new
                {
                    componentId, cabinetId, quantity = 2, unitPrice = 2500000m,
                    units = new[] { new { serialNumber = $"SN-{n}-A" }, new { serialNumber = $"SN-{n}-B" } },
                },
            },
        }));

        var receiptId = Api.Id(receipt, "receiptId");
        var serials = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => db.StockReceiptItems.Any(r => r.ReceiptItemId == i.ReceiptItemId && r.ReceiptId == receiptId))
            .Select(i => i.SerialNumber).OrderBy(s => s).ToListAsync());
        Assert.Equal(new[] { $"SN-{n}-A", $"SN-{n}-B" }, serials);
    }

    [Fact]
    public async Task F02_high_value_receipt_without_a_serial_for_each_unit_is_refused()
    {
        var world = await _factory.WorldAsync();
        var componentId = await HighValueComponentAsync(world);
        var cabinetId = await StockSteps.NewCabinetAsync(world, "HIGH_VALUE");

        var result = await Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-HV-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId, cabinetId, quantity = 2, unitPrice = 2500000m, units = new[] { new { serialNumber = "SN-ONLY-ONE" } } } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task F02_lab_staff_cannot_create_a_component()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.PostAsync(world.LabStaff, "/api/components", new
        {
            categoryId = await CategoryAsync(world),
            componentName = "Cảm biến không được tạo",
            trackingType = "CONSUMABLE",
            minStock = 0,
            roomIds = new[] { world.RoomId },
        });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    // ================================================================ F-13 labs and Cabinets

    [Fact]
    public async Task F13_lab_staff_cannot_create_a_cabinet()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.PostAsync(world.LabStaff, "/api/cabinets", new { cabinetName = "Tủ trái phép", roomId = world.RoomId, trackingType = "CONSUMABLE" });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    // ================================================================ F-03 receive stock and query location

    [Fact]
    public async Task F03_one_cabinet_holds_several_codes_and_one_code_lies_in_several_cabinets()
    {
        var world = await _factory.WorldAsync();
        var c01 = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var c02 = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var capacitor = Api.Id(await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/components", new
        {
            categoryId = await CategoryAsync(world),
            componentName = $"Tụ điện 100uF {LabWorld.Next()}",
            trackingType = "CONSUMABLE",
            minStock = 0,
            roomIds = new[] { world.RoomId },
        })), "componentId");

        await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-MIX-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new object[]
            {
                new { componentId = world.ResistorId, cabinetId = c01, quantity = 100, unitPrice = 500m },
                new { componentId = capacitor, cabinetId = c01, quantity = 50, unitPrice = 800m },
                new { componentId = world.ResistorId, cabinetId = c02, quantity = 200, unitPrice = 500m },
            },
        }));

        var stock = await TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.CabinetId == c01 || s.CabinetId == c02)
            .Select(s => new { s.CabinetId, s.ComponentId, s.Quantity }).ToListAsync());
        Assert.Contains(stock, s => s.CabinetId == c01 && s.ComponentId == world.ResistorId && s.Quantity == 100);
        Assert.Contains(stock, s => s.CabinetId == c01 && s.ComponentId == capacitor && s.Quantity == 50);
        Assert.Contains(stock, s => s.CabinetId == c02 && s.ComponentId == world.ResistorId && s.Quantity == 200);
    }

    // ================================================================ F-14 semester, course and class

    [Fact]
    public async Task F14_class_stores_the_selected_course_and_semester()
    {
        var world = await _factory.WorldAsync();
        var code = $"IOT102_C{LabWorld.Next()}";

        var cls = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes", new { classCode = code, courseId = world.CourseId, semesterId = world.SemesterId, maxStudents = 30 }));

        var read = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/classes/{Api.Id(cls, "classId")}"));
        Assert.Equal(code, Api.Text(read, "classCode"));
        Assert.Equal(world.CourseId, Api.Id(read, "courseId"));
        Assert.Equal(world.SemesterId, Api.Id(read, "semesterId"));
    }

    [Fact]
    public async Task F14_duplicate_class_code_in_the_same_semester_is_refused()
    {
        var world = await _factory.WorldAsync();
        var code = $"IOT102_D{LabWorld.Next()}";
        await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes", new { classCode = code, courseId = world.CourseId, semesterId = world.SemesterId }));

        var again = await Api.PostAsync(world.Admin, "/api/classes", new { classCode = code, courseId = world.CourseId, semesterId = world.SemesterId });

        Assert.Equal(HttpStatusCode.Conflict, again.Status);
    }

    [Fact]
    public async Task F14_class_without_a_code_gets_one_made_from_the_course()
    {
        var world = await _factory.WorldAsync();

        var cls = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes", new { courseId = world.CourseId, semesterId = world.SemesterId }));

        Assert.StartsWith("IOT102", Api.Text(cls, "classCode"));
    }

    // ================================================================ F-15 assign lecturer

    private static async Task<Guid> NewClassAsync(LabWorld world)
        => Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes", new { courseId = world.CourseId, semesterId = world.SemesterId })), "classId");

    [Fact]
    public async Task F15_assigned_lecturer_is_shown_on_the_class()
    {
        var world = await _factory.WorldAsync();
        var classId = await NewClassAsync(world);
        var n = LabWorld.Next();

        await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes/assign-instructor",
            new { classId, instructorCode = $"GVA{n}", fullName = $"Giảng viên A{n}", email = $"gva{n}@example.test" }));

        var read = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/classes/{classId}"));
        Assert.Equal($"Giảng viên A{n}", Api.Text(read, "instructorName"));
    }

    [Fact]
    public async Task F15_second_lecturer_replaces_the_first_only_when_asked()
    {
        var world = await _factory.WorldAsync();
        var classId = await NewClassAsync(world);
        var n = LabWorld.Next();
        await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes/assign-instructor",
            new { classId, instructorCode = $"GVB{n}", fullName = $"Giảng viên B{n}", email = $"gvb{n}@example.test" }));

        var silent = await Api.PostAsync(world.Admin, "/api/classes/assign-instructor",
            new { classId, instructorCode = $"GVC{n}", fullName = $"Giảng viên C{n}", email = $"gvc{n}@example.test" });
        await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes/assign-instructor",
            new { classId, instructorCode = $"GVC{n}", fullName = $"Giảng viên C{n}", email = $"gvc{n}@example.test", replaceExisting = true }));

        Assert.Equal(HttpStatusCode.Conflict, silent.Status);
        var read = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/classes/{classId}"));
        Assert.Equal($"Giảng viên C{n}", Api.Text(read, "instructorName"));
    }

    [Fact]
    public async Task F15_account_that_is_not_a_lecturer_cannot_be_assigned()
    {
        var world = await _factory.WorldAsync();
        var classId = await NewClassAsync(world);

        var result = await Api.PostAsync(world.Admin, "/api/classes/assign-instructor",
            new { classId, instructorCode = $"GVX{LabWorld.Next()}", fullName = "Nhân viên lab", email = "labstaff01@smartlab.test" });

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task F15_lecturer_cannot_assign_lecturers()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var n = LabWorld.Next();

        var result = await Api.PostAsync(cls.Lecturer, "/api/classes/assign-instructor",
            new { classId = cls.ClassId, instructorCode = $"GVY{n}", fullName = "Giảng viên Y", email = $"gvy{n}@example.test", replaceExisting = true });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    // ================================================================ F-06 register project

    [Fact]
    public async Task F06_member_who_is_not_the_leader_cannot_submit()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var member = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = member.StudentProfileId }));
        await Api.OkAsync(Api.PutAsync(member.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Accepted" }));
        var projectId = await cls.CreateProjectAsync(leader, teamId, (world.ResistorId, 2));

        var result = await Api.PostAsync(member.Client, $"/api/projects/{projectId}/submit", new { });

        Assert.True(result.Status is HttpStatusCode.Forbidden or HttpStatusCode.BadRequest or HttpStatusCode.Conflict, $"Got {result}");
        var status = await TestDb.ReadAsync(_factory, db => db.Projects.Where(p => p.ProjectId == projectId).Select(p => p.Status).SingleAsync());
        Assert.Equal("Draft", status);
    }

    // ================================================================ F-08 accept request and gather stock

    private static async Task<(TestClass Cls, TestStudent Leader, Guid RequestId)> ApprovedAsync(LabWorld world)
    {
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 3));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        return (cls, leader, requestId);
    }

    [Fact]
    public async Task F08_lab_accepts_with_a_pickup_day()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedAsync(world);
        var tomorrow = LabWorld.VietnamToday().AddDays(1);

        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/lab-accept", new { pickupDate = Day(tomorrow) }));

        var detail = await BorrowSteps.DetailAsync(leader.Client, requestId);
        Assert.Equal("Ready", Api.Text(detail, "status"));
        Assert.StartsWith(Day(tomorrow), DateTime.Parse(Api.Text(detail, "borrowDate")).ToUniversalTime().AddHours(7).ToString("yyyy-MM-dd"));
    }

    [Fact]
    public async Task F08_lab_moves_the_pickup_day()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedAsync(world);
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        var later = LabWorld.VietnamToday().AddDays(3);

        await Api.OkAsync(Api.PutAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/pickup-date", new { pickupDate = Day(later) }));

        var detail = await BorrowSteps.DetailAsync(leader.Client, requestId);
        Assert.Equal(Day(later), DateTime.Parse(Api.Text(detail, "borrowDate")).ToUniversalTime().AddHours(7).ToString("yyyy-MM-dd"));
    }

    [Fact]
    public async Task F08_pickup_day_in_the_past_is_refused()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedAsync(world);

        var result = await Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/lab-accept",
            new { pickupDate = Day(LabWorld.VietnamToday().AddDays(-1)) });

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Equal("Approved", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task F08_pickup_day_after_the_due_date_is_refused()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedAsync(world);

        var result = await Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/lab-accept",
            new { pickupDate = Day(world.SemesterEnd.AddDays(1)) });

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Equal("Approved", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task F08_staff_of_another_lab_cannot_accept_the_request()
    {
        var world = await _factory.WorldAsync();
        var (_, leader, requestId) = await ApprovedAsync(world);
        var (_, otherStaff) = await OtherLabAsync(world);

        var result = await BorrowSteps.LabAcceptAsync(otherStaff, requestId);

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
        Assert.Equal("Approved", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    // ================================================================ F-09 issue stock and confirm handover

    private async Task<(TestStudent Leader, Guid RequestId)> ReadyAsync(LabWorld world, int resistors = 3)
    {
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, resistors));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        return (leader, requestId);
    }

    [Fact]
    public async Task F09_handover_takes_the_stock_and_writes_ledger_rows_linked_to_the_request()
    {
        var world = await _factory.WorldAsync();
        var (leader, requestId) = await ReadyAsync(world, 4);
        var before = await TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.ComponentId == world.ResistorId && s.CabinetId == world.ConsumableCabinetId).Select(s => s.Quantity).SingleAsync());
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");

        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));

        var after = await TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.ComponentId == world.ResistorId && s.CabinetId == world.ConsumableCabinetId).Select(s => s.Quantity).SingleAsync());
        var ledger = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.BorrowRequestId == requestId && t.Type == "Borrow").SumAsync(t => t.QuantityChange));
        Assert.Equal(before - 4, after);
        Assert.Equal(-4, ledger);
    }

    [Fact]
    public async Task F09_card_mismatch_with_a_reason_still_hands_over()
    {
        var world = await _factory.WorldAsync();
        var (leader, requestId) = await ReadyAsync(world);
        _factory.CardChecker.StudentCodeOnCard = "SE000000";
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");

        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/borrow-requests/{requestId}/issue",
            new { photoId = Api.Id(photo, "photoId"), units = Array.Empty<object>(), overrideReason = "Thẻ mờ, đã đối chiếu CCCD" }));

        Assert.Equal("Borrowing", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    [Fact]
    public async Task F09_student_cannot_hand_over_components()
    {
        var world = await _factory.WorldAsync();
        var (leader, requestId) = await ReadyAsync(world);

        var result = await Api.PostAsync(leader.Client, $"/api/borrow-requests/{requestId}/issue", new { photoId = Guid.NewGuid(), units = Array.Empty<object>() });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    // ================================================================ F-10 receive return

    [Fact]
    public async Task F10_student_cannot_receive_a_return()
    {
        var world = await _factory.WorldAsync();
        var (leader, requestId) = await ReadyAsync(world);
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));

        var result = await Api.PostAsync(leader.Client, $"/api/borrow-requests/{requestId}/return",
            new { photoId = Guid.NewGuid(), cabinetId = world.ConsumableCabinetId, lines = new[] { new { borrowItemId = Guid.NewGuid(), returnedQuantity = 1 } } });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
        Assert.Equal("Borrowing", await BorrowSteps.StatusAsync(leader.Client, requestId));
    }

    // ================================================================ F-17 start a Cabinet audit

    [Fact]
    public async Task F17_started_audit_lists_the_cabinet_stock()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);

        var audit = await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId }));

        var line = Api.Field(audit, "consumables").EnumerateArray().Single(l => Api.Id(l, "componentId") == world.ResistorId);
        Assert.Equal(10, Api.Field(line, "systemQuantity").GetInt32());
    }

    [Fact]
    public async Task F17_draft_count_is_kept_until_submitted()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId })), "auditId");

        await Api.OkAsync(Api.PutAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/draft",
            new { consumables = new[] { new { componentId = world.ResistorId, countedQuantity = 7 } }, missingItemIds = Array.Empty<Guid>(), extras = Array.Empty<object>() }));

        var audit = await Api.OkAsync(Api.GetAsync(world.LabStaff, $"/api/inventory-audits/{auditId}"));
        Assert.Equal("InProgress", Api.Text(audit, "status"));
        Assert.NotEqual(JsonValueKind.Null, Api.Field(audit, "draft").ValueKind);
    }

    [Fact]
    public async Task F17_empty_cabinet_cannot_be_audited()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");

        var result = await Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId });

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task F17_staff_of_another_lab_cannot_audit_the_cabinet()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);
        var (_, otherStaff) = await OtherLabAsync(world);

        var result = await Api.PostAsync(otherStaff, "/api/inventory-audits", new { cabinetId });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    // ================================================================ F-18 reconcile quantity and location

    private async Task<(Guid CabinetA, Guid CabinetB, Guid Unit)> LostUnitAsync(LabWorld world)
    {
        var cabinetA = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var cabinetB = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var receipt = await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-AU-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new[] { new { componentId = world.ArduinoId, cabinetId = cabinetA, quantity = 1, unitPrice = 1000m } },
        }));
        var receiptId = Api.Id(receipt, "receiptId");
        var unit = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .Where(i => db.StockReceiptItems.Any(r => r.ReceiptItemId == i.ReceiptItemId && r.ReceiptId == receiptId)).Select(i => i.ItemId).SingleAsync());
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId = cabinetA })), "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit",
            new { consumables = Array.Empty<object>(), missingItemIds = new[] { unit }, extras = Array.Empty<object>() }));
        await Api.OkAsync(Api.PostAsync(world.Inventory, $"/api/inventory-audits/{auditId}/approve", new { note = "Không thấy" }));
        return (cabinetA, cabinetB, unit);
    }

    [Fact]
    public async Task F18_unit_found_in_another_cabinet_is_recovered_not_received_again()
    {
        var world = await _factory.WorldAsync();
        var (cabinetA, cabinetB, unit) = await LostUnitAsync(world);
        var unitsBefore = await TestDb.ReadAsync(_factory, db => db.ComponentItems.CountAsync(i => i.ComponentId == world.ArduinoId));

        await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/component-items/move", new
        {
            componentId = world.ArduinoId,
            fromCabinetId = cabinetA,
            fromStatus = "Lost",
            toStatus = "Available",
            toCabinetId = cabinetB,
            itemIds = new[] { unit },
            reason = "Tìm thấy ở tủ B khi kiểm kê",
        }));

        var item = await TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == unit).Select(i => new { i.Status, i.CabinetId }).SingleAsync());
        Assert.Equal("Available", item.Status);
        Assert.Equal(cabinetB, item.CabinetId);
        Assert.Equal(unitsBefore, await TestDb.ReadAsync(_factory, db => db.ComponentItems.CountAsync(i => i.ComponentId == world.ArduinoId)));
    }

    // ================================================================ F-19 complete audit and retain evidence

    [Fact]
    public async Task F19_lost_unit_correction_is_linked_to_the_audit()
    {
        var world = await _factory.WorldAsync();
        var (_, _, unit) = await LostUnitAsync(world);

        var rows = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.ItemId == unit && t.AuditId != null).Select(t => t.Type).ToListAsync());

        Assert.NotEmpty(rows);
    }

    [Fact]
    public async Task F19_submitted_audit_cannot_be_cancelled()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId })), "auditId");
        await Api.OkAsync(Api.PostAsync(world.LabStaff, $"/api/inventory-audits/{auditId}/submit",
            new { consumables = new[] { new { componentId = world.ResistorId, countedQuantity = 9 } }, missingItemIds = Array.Empty<Guid>(), extras = Array.Empty<object>() }));

        var result = await Api.SendAsync(world.LabStaff, HttpMethod.Delete, $"/api/inventory-audits/{auditId}", null);

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
    }

    [Fact]
    public async Task F19_in_progress_audit_can_be_cancelled_without_changing_stock()
    {
        var world = await _factory.WorldAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId })), "auditId");

        await Api.OkAsync(Api.SendAsync(world.LabStaff, HttpMethod.Delete, $"/api/inventory-audits/{auditId}", null));

        var stock = await TestDb.ReadAsync(_factory, db => db.ConsumableStocks
            .Where(s => s.CabinetId == cabinetId && s.ComponentId == world.ResistorId).Select(s => s.Quantity).SingleAsync());
        Assert.Equal(10, stock);
    }

    [Fact]
    public async Task F19_lecturer_cannot_approve_an_audit()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var cabinetId = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", 10);
        var auditId = Api.Id(await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/inventory-audits", new { cabinetId })), "auditId");

        var result = await Api.PostAsync(cls.Lecturer, $"/api/inventory-audits/{auditId}/approve", new { });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    // ================================================================ F-20 / F-21 borrowing statistics

    private async Task<(TestClass Cls, Guid RequestA, Guid RequestB)> TwoHandoversAsync(LabWorld world)
    {
        var cls = await world.CreateClassAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 2; i++)
        {
            var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2), (world.ArduinoId, 1));
            var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
            await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
            await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
            _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
            var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
            await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
            var slipId = await BorrowSteps.ApprovedReturnSlipAsync(world, leader.Client, requestId);
            await Api.OkAsync(BorrowSteps.ReturnAllAsync(world, requestId, slipId));
            ids.Add(requestId);
        }

        return (cls, ids[0], ids[1]);
    }

    private static string Period => $"fromDate={Day(LabWorld.VietnamToday().AddDays(-1))}&toDate={Day(LabWorld.VietnamToday())}";

    private static async Task<JsonElement?> ClassRowAsync(HttpClient client, Guid classId, string? period = null)
    {
        var rows = await Api.OkAsync(Api.GetAsync(client, $"/api/reports/borrowing/by-class?{period ?? Period}&classId={classId}"));
        foreach (var row in rows.EnumerateArray())
            if (Api.Id(row, "classId") == classId)
                return row;
        return null;
    }

    [Fact]
    public async Task F20_each_request_with_a_handover_in_the_period_counts_once()
    {
        var world = await _factory.WorldAsync();
        var (cls, _, _) = await TwoHandoversAsync(world);

        var row = await ClassRowAsync(world.Admin, cls.ClassId);

        Assert.NotNull(row);
        Assert.Equal(2, Api.Field(row!.Value, "requestCount").GetInt32());
        Assert.Equal(6, Api.Field(row.Value, "issuedQuantity").GetInt32());
    }

    [Fact]
    public async Task F20_request_not_handed_over_is_not_counted()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));

        var row = await ClassRowAsync(world.Admin, cls.ClassId);

        Assert.True(row == null || Api.Field(row.Value, "requestCount").GetInt32() == 0);
    }

    [Fact]
    public async Task F20_period_longer_than_366_days_is_refused()
    {
        var world = await _factory.WorldAsync();
        var today = LabWorld.VietnamToday();

        var result = await Api.GetAsync(world.Admin, $"/api/reports/borrowing/summary?fromDate={Day(today.AddDays(-400))}&toDate={Day(today)}");

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task F20_student_cannot_open_borrowing_reports()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var student = await cls.CreateStudentAsync();

        var result = await Api.GetAsync(student.Client, $"/api/reports/borrowing/summary?{Period}");

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    [Fact]
    public async Task F21_rule_two_lines_of_one_request_count_as_one_request()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2), (world.ArduinoId, 1));
        var requestId = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));

        var row = await ClassRowAsync(world.Admin, cls.ClassId);

        Assert.Equal(1, Api.Field(row!.Value, "requestCount").GetInt32());
        Assert.Equal(3, Api.Field(row.Value, "issuedQuantity").GetInt32());
    }

    [Fact]
    public async Task F21_rule_two_requests_of_one_team_count_as_one_team()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        var first = await BorrowSteps.BorrowRequestIdAsync(leader.Client, projectId);
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        _factory.CardChecker.StudentCodeOnCard = leader.StudentCode;
        await HandOverAsync(world, first);
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/supplementary-borrow", new
        {
            reason = "Linh kiện bị cháy khi thử mạch",
            components = new[] { new { componentId = world.ResistorId, quantity = 1 } },
        }));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        var second = await TestDb.ReadAsync(_factory, db => db.BorrowRequests
            .Where(r => r.ProjectId == projectId && r.BorrowRequestId != first).Select(r => r.BorrowRequestId).SingleAsync());
        await HandOverAsync(world, second);

        var row = await ClassRowAsync(world.Admin, cls.ClassId);

        Assert.Equal(2, Api.Field(row!.Value, "requestCount").GetInt32());
        Assert.Equal(1, Api.Field(row.Value, "teamCount").GetInt32());
    }

    private static async Task HandOverAsync(LabWorld world, Guid requestId)
    {
        await Api.OkAsync(BorrowSteps.LabAcceptAsync(world.LabStaff, requestId));
        var photo = await BorrowSteps.UploadPhotoAsync(world.LabStaff, requestId, "Issue");
        await Api.OkAsync(BorrowSteps.IssueAllAsync(world, requestId, Api.Id(photo, "photoId")));
    }

    [Fact]
    public async Task F21_rule_handover_on_the_only_day_of_the_period_is_counted()
    {
        var world = await _factory.WorldAsync();
        var (cls, _, _) = await TwoHandoversAsync(world);
        var today = Day(LabWorld.VietnamToday());

        var row = await ClassRowAsync(world.Admin, cls.ClassId, $"fromDate={today}&toDate={today}");

        Assert.Equal(2, Api.Field(row!.Value, "requestCount").GetInt32());
    }

    [Fact]
    public async Task F21_rule_unknown_class_filter_gives_no_row()
    {
        var world = await _factory.WorldAsync();

        var rows = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/reports/borrowing/by-class?{Period}&classId={Guid.NewGuid()}"));

        Assert.Equal(0, rows.GetArrayLength());
    }

    [Fact]
    public async Task F21_lecturer_sees_the_usage_of_their_own_class()
    {
        var world = await _factory.WorldAsync();
        var (cls, _, _) = await TwoHandoversAsync(world);

        var row = await ClassRowAsync(cls.Lecturer, cls.ClassId);

        Assert.NotNull(row);
        Assert.Equal(2, Api.Field(row!.Value, "requestCount").GetInt32());
        Assert.Equal(2, Api.Field(row.Value, "teamCount").GetInt32());
    }

    [Fact]
    public async Task F21_period_without_handovers_gives_no_usage()
    {
        var world = await _factory.WorldAsync();
        var (cls, _, _) = await TwoHandoversAsync(world);
        var old = $"fromDate={Day(LabWorld.VietnamToday().AddDays(-60))}&toDate={Day(LabWorld.VietnamToday().AddDays(-30))}";

        var row = await ClassRowAsync(world.Admin, cls.ClassId, old);

        Assert.True(row == null || Api.Field(row.Value, "requestCount").GetInt32() == 0);
    }

    [Fact]
    public async Task F21_from_date_after_to_date_is_refused()
    {
        var world = await _factory.WorldAsync();
        var today = LabWorld.VietnamToday();

        var result = await Api.GetAsync(world.Admin, $"/api/reports/borrowing/by-class?fromDate={Day(today)}&toDate={Day(today.AddDays(-1))}");

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task F21_lecturer_does_not_see_another_class()
    {
        var world = await _factory.WorldAsync();
        var (cls, _, _) = await TwoHandoversAsync(world);
        var other = await world.CreateClassAsync();

        var row = await ClassRowAsync(other.Lecturer, cls.ClassId);

        Assert.Null(row);
    }

    // ================================================================ F-22 inventory statistics

    private static async Task<JsonElement> StockRowAsync(HttpClient client, Guid roomId, Guid componentId, string extra = "")
    {
        var page = await Api.OkAsync(Api.GetAsync(client, $"/api/reports/inventory/stock-summary?roomId={roomId}&size=200{extra}"));
        return Api.Field(page, "items").EnumerateArray().Single(r => Api.Id(r, "componentId") == componentId);
    }

    [Fact]
    public async Task F22_stock_report_of_a_lab_matches_the_cabinets()
    {
        var world = await _factory.WorldAsync();
        var (roomId, _) = await OtherLabAsync(world);
        var c1 = Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/cabinets", new { cabinetName = "Tủ R1", roomId, trackingType = "CONSUMABLE" })), "cabinetId");
        var c2 = Api.Id(await Api.OkAsync(Api.PostAsync(world.Admin, "/api/cabinets", new { cabinetName = "Tủ R2", roomId, trackingType = "CONSUMABLE" })), "cabinetId");
        await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/lab-rooms/{roomId}/components", new { componentIds = new[] { world.ResistorId } }));
        await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = $"HD-R-{LabWorld.Next()}",
            invoiceDate = DateTime.UtcNow.Date,
            items = new object[]
            {
                new { componentId = world.ResistorId, cabinetId = c1, quantity = 30, unitPrice = 500m },
                new { componentId = world.ResistorId, cabinetId = c2, quantity = 45, unitPrice = 500m },
            },
        }));

        var row = await StockRowAsync(world.Inventory, roomId, world.ResistorId);

        Assert.Equal(75, Api.Field(row, "available").GetInt32());
    }

    [Fact]
    public async Task F22_out_of_stock_filter_lists_only_components_without_available_stock()
    {
        var world = await _factory.WorldAsync();

        var page = await Api.OkAsync(Api.GetAsync(world.Inventory, $"/api/reports/inventory/stock-summary?roomId={world.RoomId}&status=OutOfStock&size=200"));

        Assert.All(Api.Field(page, "items").EnumerateArray(), r => Assert.Equal(0, Api.Field(r, "available").GetInt32()));
        Assert.DoesNotContain(Api.Field(page, "items").EnumerateArray(), r => Api.Id(r, "componentId") == world.ResistorId);
    }

    [Fact]
    public async Task F22_unknown_tracking_type_filter_is_refused()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.GetAsync(world.Inventory, "/api/reports/inventory/stock-summary?trackingType=BIN");

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task F22_lab_staff_cannot_open_the_inventory_report()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.GetAsync(world.LabStaff, $"/api/reports/inventory/stock-summary?roomId={world.RoomId}");

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }
}
