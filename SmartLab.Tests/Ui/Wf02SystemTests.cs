using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;
using static Microsoft.Playwright.Assertions;

namespace SmartLab.Tests.Ui;

/// <summary>WF-02 academic setup, through the web app (main and alternative flow of F-14, F-15, F-16).</summary>
[Collection(UiCollection.Name)]
public class Wf02SystemTests(UiFixture ui) : UiTest(ui)
{
    [UiFact]
    public Task F14_main_admin_creates_a_class_with_its_code_and_size() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var code = $"IOT102_HT{LabWorld.Next():D3}";

        await LoginAdminAsync(page);
        await page.GotoAsync("/class-setup");
        await page.GetByRole(AriaRole.Button, new() { Name = "Tạo lớp mới" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Tạo Lớp Học Phần Mới" });
        await dialog.GetByLabel("Mã Lớp Học Phần").FillAsync(code);
        await dialog.GetByLabel("Sĩ Số Tối Đa").FillAsync("25");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Tạo lớp học" }).ClickAsync();

        await Expect(dialog).ToBeHiddenAsync();
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = code })).ToBeVisibleAsync();
        var cls = await DbAsync(db => db.Classes.Include(c => c.Course).Include(c => c.Semester).SingleAsync(c => c.ClassCode == code));
        Assert.Equal(world.CourseId, cls.CourseId);
        Assert.Equal(world.RoomId, cls.Course.RoomId);
        Assert.Equal(world.SemesterId, cls.SemesterId);
        Assert.True(cls.Semester.IsActive);
        Assert.Equal(25, cls.MaxStudents);
    });

    [UiFact]
    public Task F14_alternative_class_without_a_code_gets_one_from_the_course() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var before = await DbAsync(db => db.Classes.Select(c => c.ClassId).ToListAsync());

        await LoginAdminAsync(page);
        await page.GotoAsync("/class-setup");
        await page.GetByRole(AriaRole.Button, new() { Name = "Tạo lớp mới" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Tạo Lớp Học Phần Mới" });
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Tạo lớp học" }).ClickAsync();

        await Expect(dialog).ToBeHiddenAsync();
        var created = await DbAsync(db => db.Classes.Where(c => !before.Contains(c.ClassId)).ToListAsync());
        var cls = Assert.Single(created);
        Assert.Matches(@"^IOT102_TEST26_\d+$", cls.ClassCode);
        Assert.Equal(world.SemesterId, cls.SemesterId);
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = cls.ClassCode })).ToBeVisibleAsync();
    });

    [UiFact]
    public Task F15_main_admin_assigns_a_new_lecturer_to_the_class() => RunAsync(async page =>
    {
        var (classId, classCode) = await ClassWithoutLecturerAsync();
        var n = LabWorld.Next();
        var email = $"gvmoi{n}@smartlab.test";

        await LoginAdminAsync(page);
        await OpenRosterAsync(page, classCode);
        await page.GetByRole(AriaRole.Button, new() { Name = "Thêm mới" }).Nth(1).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Phân công giảng viên mới" });
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Ví dụ: LEC-004" }).FillAsync($"GVM{n:D4}");
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Ví dụ: TS. Đặng Quang Huy" }).FillAsync($"Giảng viên Mới {n}");
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "huydq@smartlab.edu.vn" }).FillAsync(email);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Lưu lựa chọn" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();

        await Expect(page.GetByText(email).First).ToBeVisibleAsync();
        var lecturerId = await DbAsync(db => db.InstructorProfiles.Where(p => db.Users.Any(u => u.UserId == p.UserId && u.Email == email))
            .Select(p => p.InstructorProfileId).SingleAsync());
        await EventuallyAsync(() => DbAsync(db => db.Classes.Where(c => c.ClassId == classId).Select(c => c.InstructorId).SingleAsync()), (Guid?)lecturerId);
        Assert.True(await DbAsync(db => db.Classes.Include(c => c.Semester).Where(c => c.ClassId == classId).Select(c => c.Semester.IsActive).SingleAsync()));
    });

    [UiFact]
    public Task F15_alternative_admin_replaces_the_lecturer_with_an_existing_one() => RunAsync(async page =>
    {
        var world = await WorldAsync();
        var first = await world.CreateClassAsync();
        var other = await world.CreateClassAsync();
        var otherLecturer = await LecturerUsernameAsync(world, other.ClassId);
        var otherLecturerId = await DbAsync(db => db.InstructorProfiles.Where(p => db.Users.Any(u => u.UserId == p.UserId && u.Username == otherLecturer))
            .Select(p => p.InstructorProfileId).SingleAsync());
        var classCode = await DbAsync(db => db.Classes.Where(c => c.ClassId == first.ClassId).Select(c => c.ClassCode).SingleAsync());

        await LoginAdminAsync(page);
        await OpenRosterAsync(page, classCode);
        await page.GetByLabel("Đổi giảng viên").FillAsync(otherLecturer);
        await page.GetByRole(AriaRole.Option).Filter(new() { HasText = otherLecturer }).First.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { NameRegex = new System.Text.RegularExpressions.Regex("^Xác nhận phân công cho") }).ClickAsync();
        var confirm = page.GetByRole(AriaRole.Dialog, new() { Name = "Xác nhận thay đổi giảng viên phụ trách" });
        await confirm.GetByRole(AriaRole.Button).Last.ClickAsync();
        await Expect(confirm).ToBeHiddenAsync();

        await EventuallyAsync(() => DbAsync(db => db.Classes.Where(c => c.ClassId == first.ClassId).Select(c => c.InstructorId).SingleAsync()), (Guid?)otherLecturerId);
    });

    [UiFact]
    public Task F16_main_admin_imports_the_class_list_from_a_file() => RunAsync(async page =>
    {
        var (classId, classCode) = await ClassWithoutLecturerAsync();
        var a = LabWorld.Next();
        var b = LabWorld.Next();
        var csv = "Mã SV,Họ tên,Email\n" +
                  $"SE{900000 + a},Nguyễn Văn Hệ {a},svnhap{a}@smartlab.test\n" +
                  $"SE{900000 + b},Trần Thị Thống {b},svnhap{b}@smartlab.test\n";

        await LoginAdminAsync(page);
        await OpenRosterAsync(page, classCode);
        await page.Locator("input[type=file]").First.SetInputFilesAsync(new FilePayload
        {
            Name = "danh_sach_lop.csv",
            MimeType = "text/csv",
            Buffer = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray(),
        });
        await page.GetByRole(AriaRole.Button, new() { Name = "Tải lên & Ghi danh" }).ClickAsync();
        await Web.ConfirmIfAskedAsync(page);

        await EventuallyAsync(() => DbAsync(db => db.ClassStudents.CountAsync(s => s.ClassId == classId && s.Status == "Studying")), 2);
        var codes = await DbAsync(db => db.StudentProfiles
            .Where(p => db.ClassStudents.Any(s => s.ClassId == classId && s.Status == "Studying" && s.StudentId == p.StudentProfileId))
            .Select(p => p.StudentCode).ToListAsync());
        Assert.Equal(new[] { $"SE{900000 + a}", $"SE{900000 + b}" }.Order(), codes.Order());
    });

    [UiFact]
    public Task F16_alternative_admin_adds_one_student_by_hand() => RunAsync(async page =>
    {
        var (classId, classCode) = await ClassWithoutLecturerAsync();
        var n = LabWorld.Next();
        var code = $"SE{910000 + n}";

        await LoginAdminAsync(page);
        await OpenRosterAsync(page, classCode);
        await page.GetByRole(AriaRole.Button, new() { Name = "Thêm mới" }).First.ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Thêm sinh viên vào lớp" });
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Ví dụ: SE180123" }).FillAsync(code);
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Ví dụ: Nguyễn Văn An" }).FillAsync($"Lê Văn Tay {n}");
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "annv@fpt.edu.vn" }).FillAsync($"svtay{n}@smartlab.test");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Thêm vào lớp" }).ClickAsync();

        await EventuallyAsync(() => DbAsync(db => db.ClassStudents.CountAsync(s => s.ClassId == classId
            && db.StudentProfiles.Any(p => p.StudentProfileId == s.StudentId && p.StudentCode == code))), 1);
    });

    /// <summary>Roster page with the given class chosen (the class list is the second select of the page).</summary>
    private static async Task OpenRosterAsync(IPage page, string classCode)
    {
        await page.GotoAsync("/class-setup/admin/roster");
        await page.GetByRole(AriaRole.Combobox).Filter(new() { HasText = "Sĩ số" }).ClickAsync();
        await page.GetByRole(AriaRole.Option).Filter(new() { HasText = classCode }).First.ClickAsync();
        await Expect(page.GetByRole(AriaRole.Combobox).Filter(new() { HasText = "Sĩ số" })).ToContainTextAsync(classCode);
    }

    private async Task<(Guid ClassId, string ClassCode)> ClassWithoutLecturerAsync()
    {
        var world = await WorldAsync();
        var cls = await Api.OkAsync(Api.PostAsync(world.Admin, "/api/classes", new
        {
            courseId = world.CourseId,
            semesterId = world.SemesterId,
            maxStudents = 30,
        }));
        return (Api.Id(cls, "classId"), Api.Text(cls, "classCode"));
    }
}
