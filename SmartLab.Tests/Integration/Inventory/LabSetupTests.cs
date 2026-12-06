using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Inventory;

/// <summary>F-13 labs, cabinets and lab staff; F-04 moving stock between cabinets of one lab; F-14 semesters.</summary>
[Collection(ApiCollection.Name)]
public class LabSetupTests
{
    private readonly ApiFactory _factory;

    public LabSetupTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static async Task<Guid> NewRoomAsync(LabWorld world)
    {
        var room = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms", new { roomName = $"Phòng {LabWorld.Next()}" }));
        return Api.Id(room, "roomId");
    }

    private static async Task<Guid> CabinetInAsync(LabWorld world, Guid roomId, string trackingType)
    {
        var cabinet = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/cabinets",
            new { cabinetName = $"Tủ {LabWorld.Next()}", roomId, trackingType }));
        return Api.Id(cabinet, "cabinetId");
    }

    private static async Task<Guid> NewLabStaffAsync(LabWorld world)
    {
        var n = LabWorld.Next();
        var user = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/users", new
        {
            username = $"lab{n}",
            role = "LabStaff",
            email = $"lab{n}@smartlab.test",
            password = ApiFactory.UserPassword,
            fullName = $"Nhân viên lab {n}",
        }));
        return Api.Id(user, "userId");
    }

    private Task<int> StockAsync(Guid componentId, Guid cabinetId) => TestDb.ReadAsync(_factory, db => db.ConsumableStocks
        .Where(s => s.ComponentId == componentId && s.CabinetId == cabinetId)
        .Select(s => s.Quantity)
        .FirstOrDefaultAsync());

    private static Task<ApiResult> MoveResistorsAsync(HttpClient client, LabWorld world, Guid from, Guid to, int quantity)
        => Api.PostAsync(client, "/api/consumable-stocks/move",
            new { componentId = world.ResistorId, fromCabinetId = from, toCabinetId = to, quantity, reason = "Sắp xếp lại tủ" });

    private static Task<ApiResult> UpdateCabinetAsync(LabWorld world, Guid cabinetId, Guid roomId, string status, string? trackingType = null)
        => Api.PutAsync(world.Admin, $"/api/cabinets/{cabinetId}",
            new { cabinetName = "Tủ đã sửa", roomId, location = "Kệ 2", status, trackingType });

    // ---- Labs and cabinets (F-13) ----

    [Fact]
    public async Task Cabinets_get_a_code_of_their_lab_and_are_listed()
    {
        var world = await _factory.WorldAsync();
        var roomId = await NewRoomAsync(world);
        await CabinetInAsync(world, roomId, "CONSUMABLE");
        var second = await CabinetInAsync(world, roomId, "REUSABLE");

        var detail = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/cabinets/{second}"));
        var list = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/cabinets?roomId={roomId}"));
        var rooms = await Api.OkAsync(Api.GetAsync(world.Admin, "/api/lab-rooms"));

        Assert.EndsWith("-T02", Api.Text(detail, "cabinetCode"));
        Assert.Contains(second.ToString(), list.ToString());
        Assert.Contains(roomId.ToString(), rooms.ToString());
    }

    [Fact]
    public async Task Cabinet_needs_an_active_lab()
    {
        var world = await _factory.WorldAsync();
        var roomId = await NewRoomAsync(world);
        await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/lab-rooms/{roomId}", new { roomName = "Phòng đóng", status = "Inactive" }));

        var result = await Api.PostAsync(world.Admin, "/api/cabinets", new { cabinetName = "Tủ X", roomId, trackingType = "CONSUMABLE" });
        var missing = await Api.GetAsync(world.Admin, $"/api/cabinets/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }

    [Fact]
    public async Task Lab_with_active_cabinets_cannot_be_closed()
    {
        var world = await _factory.WorldAsync();
        var roomId = await NewRoomAsync(world);
        var cabinet = await CabinetInAsync(world, roomId, "CONSUMABLE");

        var blocked = await Api.PutAsync(world.Admin, $"/api/lab-rooms/{roomId}", new { roomName = "Phòng A", status = "Inactive" });
        await Api.OkAsync(UpdateCabinetAsync(world, cabinet, roomId, "Inactive"));
        var closed = await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/lab-rooms/{roomId}", new { roomName = "Phòng A", status = "Inactive" }));
        var missing = await Api.PutAsync(world.Admin, $"/api/lab-rooms/{Guid.NewGuid()}", new { roomName = "Phòng A", status = "Active" });

        Assert.Equal(HttpStatusCode.Conflict, blocked.Status);
        Assert.Equal("Inactive", Api.Text(closed, "status"));
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }

    [Fact]
    public async Task Cabinet_holding_stock_cannot_close_change_kind_or_move_to_another_lab()
    {
        var world = await _factory.WorldAsync();
        var cabinet = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", resistors: 5);
        var otherRoom = await NewRoomAsync(world);

        var close = await UpdateCabinetAsync(world, cabinet, world.RoomId, "Inactive");
        var kind = await UpdateCabinetAsync(world, cabinet, world.RoomId, "Active", "REUSABLE");
        var move = await UpdateCabinetAsync(world, cabinet, otherRoom, "Active");

        Assert.Equal(HttpStatusCode.Conflict, close.Status);
        Assert.True((int)kind.Status is 400 or 409, kind.ToString());
        Assert.Equal(HttpStatusCode.Conflict, move.Status);
    }

    [Fact]
    public async Task Empty_cabinet_can_be_renamed_moved_and_closed()
    {
        var world = await _factory.WorldAsync();
        var cabinet = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        var otherRoom = await NewRoomAsync(world);

        var moved = await Api.OkAsync(UpdateCabinetAsync(world, cabinet, otherRoom, "Active", "HIGH_VALUE"));
        var closed = await Api.OkAsync(UpdateCabinetAsync(world, cabinet, otherRoom, "Inactive"));

        Assert.Equal(otherRoom, Api.Id(moved, "roomId"));
        Assert.Equal("HIGH_VALUE", Api.Text(moved, "trackingType"));
        Assert.Equal("Inactive", Api.Text(closed, "status"));
    }

    [Fact]
    public async Task Lab_staff_is_assigned_to_one_lab_only()
    {
        var world = await _factory.WorldAsync();
        var roomA = await NewRoomAsync(world);
        var roomB = await NewRoomAsync(world);
        var staff = await NewLabStaffAsync(world);

        var assigned = await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{roomA}/staff", new { userId = staff }));
        var twice = await Api.PostAsync(world.Admin, $"/api/lab-rooms/{roomA}/staff", new { userId = staff });
        var elsewhere = await Api.PostAsync(world.Admin, $"/api/lab-rooms/{roomB}/staff", new { userId = staff });
        var listed = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/lab-rooms/{roomA}/staff"));

        Assert.Contains(staff.ToString(), assigned.ToString());
        Assert.Equal(HttpStatusCode.Conflict, twice.Status);
        Assert.Equal(HttpStatusCode.Conflict, elsewhere.Status);
        Assert.Equal(1, listed.GetArrayLength());
    }

    [Fact]
    public async Task Only_active_lab_staff_accounts_can_be_assigned()
    {
        var world = await _factory.WorldAsync();
        var roomId = await NewRoomAsync(world);
        var cls = await world.CreateClassAsync();
        var student = await cls.CreateStudentAsync();

        var notStaff = await Api.PostAsync(world.Admin, $"/api/lab-rooms/{roomId}/staff", new { userId = student.UserId });
        var unknownUser = await Api.PostAsync(world.Admin, $"/api/lab-rooms/{roomId}/staff", new { userId = Guid.NewGuid() });
        var unknownRoom = await Api.GetAsync(world.Admin, $"/api/lab-rooms/{Guid.NewGuid()}/staff");

        Assert.Equal(HttpStatusCode.BadRequest, notStaff.Status);
        Assert.Equal(HttpStatusCode.NotFound, unknownUser.Status);
        Assert.Equal(HttpStatusCode.NotFound, unknownRoom.Status);
    }

    [Fact]
    public async Task Staff_is_removed_from_a_lab()
    {
        var world = await _factory.WorldAsync();
        var roomId = await NewRoomAsync(world);
        var staff = await NewLabStaffAsync(world);
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{roomId}/staff", new { userId = staff }));

        var removed = await Api.OkAsync(Api.SendAsync(world.Admin, HttpMethod.Delete, $"/api/lab-rooms/{roomId}/staff/{staff}", null));
        var again = await Api.SendAsync(world.Admin, HttpMethod.Delete, $"/api/lab-rooms/{roomId}/staff/{staff}", null);

        Assert.Equal(0, removed.GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, again.Status);
    }

    [Fact]
    public async Task Lab_component_list_is_read_and_replaced()
    {
        var world = await _factory.WorldAsync();
        var roomId = await NewRoomAsync(world);

        var set = await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/lab-rooms/{roomId}/components",
            new { componentIds = new[] { world.ResistorId, world.ArduinoId } }));
        var read = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/lab-rooms/{roomId}/components"));
        var unknown = await Api.PutAsync(world.Admin, $"/api/lab-rooms/{roomId}/components",
            new { componentIds = new[] { Guid.NewGuid() } });
        var cleared = await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/lab-rooms/{roomId}/components",
            new { componentIds = Array.Empty<Guid>() }));

        Assert.Equal(2, set.GetArrayLength());
        Assert.Contains(world.ArduinoId.ToString(), read.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);
        Assert.Equal(0, cleared.GetArrayLength());
    }

    [Fact]
    public async Task Component_in_stock_cannot_be_removed_from_its_lab()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.PutAsync(world.Admin, $"/api/lab-rooms/{world.RoomId}/components",
            new { componentIds = new[] { world.ArduinoId } });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
    }

    [Fact]
    public async Task Lecturer_cannot_create_a_lab()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();

        var result = await Api.PostAsync(cls.Lecturer, "/api/lab-rooms", new { roomName = "Phòng GV" });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    // ---- Stock movement (F-04) ----

    [Fact]
    public async Task Lab_staff_moves_consumables_between_cabinets_of_the_lab()
    {
        var world = await _factory.WorldAsync();
        var from = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", resistors: 30);
        var to = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");

        var result = await Api.OkAsync(MoveResistorsAsync(world.LabStaff, world, from, to, 12));

        Assert.Equal(2, result.GetArrayLength());
        Assert.Equal(18, await StockAsync(world.ResistorId, from));
        Assert.Equal(12, await StockAsync(world.ResistorId, to));
        var ledger = await TestDb.ReadAsync(_factory, db => db.InventoryTransactions
            .Where(t => t.Type == "Move" && t.ComponentId == world.ResistorId && (t.CabinetId == from || t.CabinetId == to))
            .Select(t => t.QuantityChange)
            .ToListAsync());
        Assert.Equal(new[] { -12, 12 }, ledger.OrderBy(q => q));
    }

    [Fact]
    public async Task Moving_more_than_the_cabinet_holds_changes_nothing()
    {
        var world = await _factory.WorldAsync();
        var from = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", resistors: 5);
        var to = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", resistors: 1);

        var result = await MoveResistorsAsync(world.LabStaff, world, from, to, 6);

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Equal(5, await StockAsync(world.ResistorId, from));
        Assert.Equal(1, await StockAsync(world.ResistorId, to));
    }

    [Fact]
    public async Task Moves_to_another_lab_wrong_cabinet_or_by_the_wrong_role_are_refused()
    {
        var world = await _factory.WorldAsync();
        var from = await StockSteps.NewCabinetAsync(world, "CONSUMABLE", resistors: 5);
        var otherLab = await CabinetInAsync(world, await NewRoomAsync(world), "CONSUMABLE");
        var reusable = await StockSteps.NewCabinetAsync(world, "REUSABLE");
        var closed = await StockSteps.NewCabinetAsync(world, "CONSUMABLE");
        await Api.OkAsync(UpdateCabinetAsync(world, closed, world.RoomId, "Inactive"));

        var crossLab = await MoveResistorsAsync(world.LabStaff, world, from, otherLab, 1);
        var wrongKind = await MoveResistorsAsync(world.LabStaff, world, from, reusable, 1);
        var toClosed = await MoveResistorsAsync(world.LabStaff, world, from, closed, 1);
        var byInventory = await MoveResistorsAsync(world.Inventory, world, from, reusable, 1);
        var unitTracked = await Api.PostAsync(world.LabStaff, "/api/consumable-stocks/move",
            new { componentId = world.ArduinoId, fromCabinetId = world.ReusableCabinetId, toCabinetId = reusable, quantity = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, crossLab.Status);
        Assert.True((int)wrongKind.Status is 400 or 409, wrongKind.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, toClosed.Status);
        Assert.Equal(HttpStatusCode.Forbidden, byInventory.Status);
        Assert.Equal(HttpStatusCode.BadRequest, unitTracked.Status);
        Assert.Equal(5, await StockAsync(world.ResistorId, from));
    }

    [Fact]
    public async Task Lab_staff_moves_a_unit_between_reusable_cabinets()
    {
        var world = await _factory.WorldAsync();
        var itemId = await StockSteps.ReceiveArduinoUnitAsync(_factory, world);
        var to = await StockSteps.NewCabinetAsync(world, "REUSABLE");

        await Api.OkAsync(Api.PostAsync(world.LabStaff, "/api/component-items/move", new
        {
            componentId = world.ArduinoId,
            fromCabinetId = world.ReusableCabinetId,
            fromStatus = "Available",
            itemIds = new[] { itemId },
            toCabinetId = to,
        }));

        var cabinet = await TestDb.ReadAsync(_factory, db => db.ComponentItems.Where(i => i.ItemId == itemId).Select(i => i.CabinetId).SingleAsync());
        Assert.Equal(to, cabinet);
    }

    // ---- Semesters (F-14) ----

    [Fact]
    public async Task Semester_is_created_with_a_generated_code_updated_and_deleted()
    {
        var world = await _factory.WorldAsync();
        var start = LabWorld.VietnamToday().AddYears(3);

        var created = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/semesters", new { startDate = start, endDate = start.AddDays(90) }));
        var id = Api.Id(created, "semesterId");
        var updated = await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/semesters/{id}",
            new { startDate = start, endDate = start.AddDays(100), isActive = true }));
        var read = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/semesters/{id}"));
        var all = await Api.OkAsync(Api.GetAsync(world.Admin, "/api/semesters"));
        var deleted = await Api.SendAsync(world.Admin, HttpMethod.Delete, $"/api/semesters/{id}", null);
        var gone = await Api.GetAsync(world.Admin, $"/api/semesters/{id}");

        Assert.False(string.IsNullOrEmpty(Api.Text(created, "semesterCode")));
        Assert.Equal(start.AddDays(100).ToString("yyyy-MM-dd"), Api.Text(updated, "endDate"));
        Assert.Equal(Api.Text(created, "semesterCode"), Api.Text(read, "semesterCode"));
        Assert.Contains(id.ToString(), all.ToString());
        Assert.Equal(HttpStatusCode.NoContent, deleted.Status);
        Assert.Equal(HttpStatusCode.NotFound, gone.Status);
    }

    [Fact]
    public async Task Same_start_twice_gets_a_suffixed_code()
    {
        var world = await _factory.WorldAsync();
        var start = LabWorld.VietnamToday().AddYears(4);

        var first = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/semesters", new { startDate = start, endDate = start.AddDays(90) }));
        var second = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/semesters", new { startDate = start, endDate = start.AddDays(90) }));

        Assert.Equal(Api.Text(first, "semesterCode") + "_A", Api.Text(second, "semesterCode"));
    }

    [Fact]
    public async Task Invalid_semesters_are_refused()
    {
        var world = await _factory.WorldAsync();
        await world.CreateClassAsync();
        var today = LabWorld.VietnamToday();

        var past = await Api.PostAsync(world.Admin, "/api/semesters", new { startDate = today.AddDays(-30), endDate = today.AddDays(60) });
        var duplicate = await Api.PostAsync(world.Admin, "/api/semesters", new { semesterCode = "TEST26", startDate = today, endDate = today.AddDays(60) });
        var withClasses = await Api.SendAsync(world.Admin, HttpMethod.Delete, $"/api/semesters/{world.SemesterId}", null);
        var otherTerm = await Api.PutAsync(world.Admin, $"/api/semesters/{world.SemesterId}",
            new { startDate = today.AddYears(1), endDate = world.SemesterEnd.AddYears(1), isActive = true });
        var missing = await Api.PutAsync(world.Admin, $"/api/semesters/{Guid.NewGuid()}",
            new { startDate = today, endDate = today.AddDays(60), isActive = true });

        Assert.Equal(HttpStatusCode.BadRequest, past.Status);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.Status);
        Assert.Equal(HttpStatusCode.Conflict, withClasses.Status);
        Assert.Equal(HttpStatusCode.BadRequest, otherTerm.Status);
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }

    [Fact]
    public async Task Semester_with_open_borrow_requests_cannot_be_closed()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await cls.SubmittedProjectAsync((world.ResistorId, 1));
        var semester = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/semesters/{world.SemesterId}"));

        var result = await Api.PutAsync(world.Admin, $"/api/semesters/{world.SemesterId}", new
        {
            startDate = Api.Text(semester, "startDate"),
            endDate = Api.Text(semester, "endDate"),
            isActive = false,
        });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
    }

    // ---- One lab per course (BR-05) ----

    /// <summary>
    /// BR-05 (Report 3): each course is served by exactly one active lab with active lab staff. A course without a lab, with a
    /// lab that has no staff or with a lab that is no longer used is refused, also when the lab of a course is changed.
    /// </summary>
    [Fact]
    public async Task BR05_course_needs_one_active_lab_with_staff()
    {
        var world = await _factory.WorldAsync();
        var unstaffed = await NewRoomAsync(world);
        var closed = await NewRoomAsync(world);
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{closed}/staff", new { userId = await NewLabStaffAsync(world) }));
        await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/lab-rooms/{closed}", new { roomName = $"Phòng đóng {LabWorld.Next()}", status = "Inactive" }));
        var n = LabWorld.Next();
        Task<ApiResult> CreateCourseAsync(string code, Guid? roomId) => Api.PostAsync(world.Admin, "/api/courses",
            new { courseCode = code, courseName = "Môn kiểm tra BR-05", credits = 3, isActive = true, roomId });

        var noLab = await CreateCourseAsync($"BRA{n}", null);
        var noStaff = await CreateCourseAsync($"BRB{n}", unstaffed);
        var inactive = await CreateCourseAsync($"BRC{n}", closed);
        var course = await Api.OkAsync(CreateCourseAsync($"BRD{n}", world.RoomId));
        var courseId = Api.Id(course, "courseId");
        var moveToUnstaffed = await Api.PutAsync(world.Admin, $"/api/courses/{courseId}",
            new { courseName = "Môn kiểm tra BR-05", credits = 3, isActive = true, roomId = unstaffed });

        Assert.Equal(HttpStatusCode.BadRequest, noLab.Status);
        Assert.Equal(HttpStatusCode.BadRequest, noStaff.Status);
        Assert.Equal(HttpStatusCode.BadRequest, inactive.Status);
        Assert.Equal(HttpStatusCode.BadRequest, moveToUnstaffed.Status);
        var codes = new[] { $"BRA{n}", $"BRB{n}", $"BRC{n}", $"BRD{n}" };
        var saved = await TestDb.ReadAsync(_factory, db => db.Courses.Where(c => codes.Contains(c.CourseCode))
            .Select(c => new { c.CourseCode, c.RoomId }).ToListAsync());
        var only = Assert.Single(saved);
        Assert.Equal($"BRD{n}", only.CourseCode);
        Assert.Equal(world.RoomId, only.RoomId);
    }
}
