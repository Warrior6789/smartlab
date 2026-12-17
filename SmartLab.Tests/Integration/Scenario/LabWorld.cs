using System.Text.Json;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Integration.Scenario;

/// <summary>
/// Data every test needs, built once through the API like the admin and the inventory manager would: a lab with a
/// staff member and cabinets, a consumable and a reusable component in stock, a running semester and a course of that lab.
/// </summary>
public class LabWorld
{
    public const int ResistorStock = 1000;
    public const int ArduinoStock = 6;

    private static int _sequence;

    private LabWorld(ApiFactory factory)
    {
        Factory = factory;
    }

    public ApiFactory Factory { get; }
    public HttpClient Admin { get; private set; } = null!;
    public HttpClient LabStaff { get; private set; } = null!;
    public HttpClient Inventory { get; private set; } = null!;
    public Guid RoomId { get; private set; }
    public Guid ConsumableCabinetId { get; private set; }
    public Guid ReusableCabinetId { get; private set; }
    public Guid ResistorId { get; private set; }
    public Guid ArduinoId { get; private set; }
    public Guid SemesterId { get; private set; }
    public DateOnly SemesterEnd { get; private set; }
    public Guid CourseId { get; private set; }

    /// <summary>Unique number for codes and usernames, so tests never collide in the shared database.</summary>
    public static int Next() => Interlocked.Increment(ref _sequence);

    public static async Task<LabWorld> BuildAsync(ApiFactory factory)
    {
        var world = new LabWorld(factory);
        world.Admin = await Api.LoginAsync(factory, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        var labStaffId = await world.CreateUserAsync(new { username = "labstaff01", role = "LabStaff" });
        world.LabStaff = await Api.LoginAsync(factory, "labstaff01", ApiFactory.UserPassword);
        await world.CreateUserAsync(new { username = "kho01", role = "InventoryManager" });
        world.Inventory = await Api.LoginAsync(factory, "kho01", ApiFactory.UserPassword);

        var room = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/lab-rooms", new { roomName = "Phòng IoT 1" }));
        world.RoomId = Api.Id(room, "roomId");
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/lab-rooms/{world.RoomId}/staff", new { userId = labStaffId }));

        world.ConsumableCabinetId = await world.CreateCabinetAsync("Tủ tiêu hao", "CONSUMABLE");
        world.ReusableCabinetId = await world.CreateCabinetAsync("Tủ tái sử dụng", "REUSABLE");

        var category = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/categories", new { categoryName = "Linh kiện cơ bản" }));
        var categoryId = Api.Id(category, "categoryId");
        world.ResistorId = await world.CreateComponentAsync(categoryId, "Điện trở 220 Ohm", "CONSUMABLE");
        world.ArduinoId = await world.CreateComponentAsync(categoryId, "Arduino Uno R3", "REUSABLE");

        await Api.OkAsync(Api.PostAsync(world.Inventory, "/api/stock-receipts", new
        {
            supplierName = "Công ty Linh kiện Test",
            invoiceNumber = "HD-SEED-001",
            invoiceDate = DateTime.UtcNow.Date,
            items = new object[]
            {
                new { componentId = world.ResistorId, cabinetId = world.ConsumableCabinetId, quantity = ResistorStock, unitPrice = 500m },
                new { componentId = world.ArduinoId, cabinetId = world.ReusableCabinetId, quantity = ArduinoStock, unitPrice = 250000m },
            },
        }));

        var today = VietnamToday();
        world.SemesterEnd = today.AddDays(120);
        var semester = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/semesters",
            new { semesterCode = "TEST26", startDate = today, endDate = world.SemesterEnd }));
        world.SemesterId = Api.Id(semester, "semesterId");

        var course = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/courses", new
        {
            courseCode = "IOT102",
            courseName = "Internet of Things",
            credits = 3,
            isActive = true,
            roomId = world.RoomId,
        }));
        world.CourseId = Api.Id(course, "courseId");
        return world;
    }

    public static DateOnly VietnamToday() => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    /// <summary>A class of the course with its own lecturer; teams of 1 to 4 until a deadline next month.</summary>
    public async Task<TestClass> CreateClassAsync()
    {
        var n = Next();
        await Api.OkAsync(Api.PostAsync(Admin, "/api/users", UserBody(new
        {
            username = $"gv{n}",
            role = "Lecturer",
            instructorCode = $"GV{n:D4}",
        })));

        var cls = await Api.OkAsync(Api.PostAsync(Admin, "/api/classes", new
        {
            courseId = CourseId,
            semesterId = SemesterId,
            maxStudents = 30,
        }));
        var classId = Api.Id(cls, "classId");
        await Api.OkAsync(Api.PostAsync(Admin, "/api/classes/assign-instructor", new
        {
            classId,
            instructorCode = $"GV{n:D4}",
            fullName = $"Người dùng gv{n}",
            email = $"gv{n}@smartlab.test",
        }));
        var lecturerClient = await Api.LoginAsync(Factory, $"gv{n}", ApiFactory.UserPassword);

        await Api.OkAsync(Api.PutAsync(lecturerClient, $"/api/classes/{classId}/team-formation/settings", new
        {
            minTeamSize = 1,
            maxTeamSize = 4,
            deadline = DateTime.UtcNow.AddDays(30),
        }));

        return new TestClass(this, classId, lecturerClient);
    }

    /// <summary>Student account enrolled in the class, logged in.</summary>
    public async Task<TestStudent> CreateStudentAsync(Guid classId)
    {
        var n = Next();
        var code = $"SE{n:D6}";
        var user = await Api.OkAsync(Api.PostAsync(Admin, "/api/users", UserBody(new
        {
            username = $"sv{n}",
            role = "Student",
            studentCode = code,
            classId,
        })));
        var students = await Api.OkAsync(Api.GetAsync(Admin, $"/api/classes/{classId}/students?size=100"));
        var profileId = Api.Id(FindByCode(students, code), "studentProfileId");
        var client = await Api.LoginAsync(Factory, $"sv{n}", ApiFactory.UserPassword);
        return new TestStudent(client, Api.Id(user, "userId"), profileId, code);
    }

    private static JsonElement FindByCode(JsonElement page, string studentCode)
    {
        var items = page;
        if (page.ValueKind == JsonValueKind.Object)
            items = Api.Field(page, "items");

        foreach (var item in items.EnumerateArray())
        {
            if (Api.Text(item, "studentCode") == studentCode)
                return item;
        }

        Assert.Fail($"Student {studentCode} is not in {page}");
        return default;
    }

    private async Task<Guid> CreateUserAsync(object fields)
    {
        var user = await Api.OkAsync(Api.PostAsync(Admin, "/api/users", UserBody(fields)));
        return Api.Id(user, "userId");
    }

    /// <summary>Adds email, password and full name to the given user fields.</summary>
    private static Dictionary<string, object?> UserBody(object fields)
    {
        var body = fields.GetType().GetProperties().ToDictionary(p => p.Name, p => p.GetValue(fields));
        var username = (string)body["username"]!;
        body["email"] = $"{username}@smartlab.test";
        body["password"] = ApiFactory.UserPassword;
        body["fullName"] = $"Người dùng {username}";
        return body;
    }

    private async Task<Guid> CreateCabinetAsync(string name, string trackingType)
    {
        var cabinet = await Api.OkAsync(Api.PostAsync(Admin, "/api/cabinets", new { cabinetName = name, roomId = RoomId, trackingType }));
        return Api.Id(cabinet, "cabinetId");
    }

    private async Task<Guid> CreateComponentAsync(Guid categoryId, string name, string trackingType)
    {
        var component = await Api.OkAsync(Api.PostAsync(Admin, "/api/components", new
        {
            categoryId,
            componentName = name,
            trackingType,
            unit = "cái",
            minStock = 0,
            roomIds = new[] { RoomId },
        }));
        return Api.Id(component, "componentId");
    }
}
