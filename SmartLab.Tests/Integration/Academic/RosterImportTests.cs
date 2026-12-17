using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClosedXML.Excel;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Academic;

/// <summary>F-16: roster import from Excel/CSV, single add, status changes and account activation of imported students.</summary>
[Collection(ApiCollection.Name)]
public class RosterImportTests
{
    private readonly ApiFactory _factory;

    public RosterImportTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private sealed record Row(string Code, string Name, string Email, string Major = "SE", string Cohort = "K18");

    private static Row NewRow()
    {
        var n = LabWorld.Next();
        return new Row($"RS{n:D6}", $"Sinh viên {n}", $"rs{n}@smartlab.test");
    }

    private static MultipartFormDataContent Xlsx(params Row[] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Roster");
        sheet.Cell(1, 1).Value = "MSSV";
        sheet.Cell(1, 2).Value = "Họ tên";
        sheet.Cell(1, 3).Value = "Email";
        sheet.Cell(1, 4).Value = "Ngành";
        sheet.Cell(1, 5).Value = "Khóa";
        for (var i = 0; i < rows.Length; i++)
        {
            sheet.Cell(i + 2, 1).Value = rows[i].Code;
            sheet.Cell(i + 2, 2).Value = rows[i].Name;
            sheet.Cell(i + 2, 3).Value = rows[i].Email;
            sheet.Cell(i + 2, 4).Value = rows[i].Major;
            sheet.Cell(i + 2, 5).Value = rows[i].Cohort;
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return File(stream.ToArray(), "roster.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    private static MultipartFormDataContent File(byte[] bytes, string fileName, string contentType)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { content, "file", fileName } };
    }

    private static Task<ApiResult> ImportAsync(HttpClient client, Guid classId, HttpContent file)
        => Api.PostAsync(client, $"/api/classes/{classId}/roster", file);

    private static async Task<JsonElement> StudentsAsync(LabWorld world, Guid classId)
    {
        var page = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/classes/{classId}/students?size=100"));
        return page.ValueKind == JsonValueKind.Object ? Api.Field(page, "items") : page;
    }

    private static JsonElement? Find(JsonElement students, string code)
    {
        foreach (var s in students.EnumerateArray())
            if (Api.Text(s, "studentCode") == code)
                return s;
        return null;
    }

    private string PasswordSentTo(string email)
    {
        var mail = _factory.Emails.Sent.Last(e => e.To.Equals(email, StringComparison.OrdinalIgnoreCase));
        var match = Regex.Match(mail.HtmlBody, @"Mật khẩu: <b>([^<]+)</b>");
        Assert.True(match.Success, mail.HtmlBody);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    [Fact]
    public async Task Valid_rows_are_enrolled_as_studying_and_get_an_account_email()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var a = NewRow();
        var b = NewRow();

        var result = await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(a, b)));

        Assert.Equal(2, Api.Field(result, "totalRows").GetInt32());
        Assert.Equal(2, Api.Field(result, "createdUsers").GetInt32());
        Assert.Equal(2, Api.Field(result, "enrolledStudents").GetInt32());
        Assert.Equal(0, Api.Field(result, "skippedRows").GetInt32());

        var students = await StudentsAsync(world, cls.ClassId);
        var row = Find(students, a.Code);
        Assert.NotNull(row);
        Assert.Equal("Studying", Api.Text(row!.Value, "status"));
        Assert.Equal("SE", Api.Text(row.Value, "major"));
        Assert.Contains(_factory.Emails.Sent, e => e.To == b.Email);
    }

    [Fact]
    public async Task Imported_student_can_log_in_with_the_emailed_password()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var row = NewRow();
        await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(row)));

        var client = await Api.LoginAsync(_factory, row.Code.ToLowerInvariant(), PasswordSentTo(row.Email));
        var me = await Api.OkAsync(Api.GetAsync(client, "/api/auth/me"));

        Assert.Equal(row.Email, Api.Text(me, "email"));
    }

    [Fact]
    public async Task Invalid_and_duplicate_rows_are_reported_without_creating_anything()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var good = NewRow();
        var missingEmail = NewRow() with { Email = "" };
        var badEmail = NewRow() with { Email = "khong-phai-email" };
        var duplicateCode = NewRow() with { Code = good.Code };

        var result = await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(good, missingEmail, badEmail, duplicateCode)));

        Assert.Equal(4, Api.Field(result, "totalRows").GetInt32());
        Assert.Equal(1, Api.Field(result, "enrolledStudents").GetInt32());
        Assert.Equal(3, Api.Field(result, "skippedRows").GetInt32());
        var errors = Api.Field(result, "errors").ToString();
        Assert.Contains("Thiếu mã SV hoặc email", errors);
        Assert.Contains("sai định dạng", errors);
        Assert.Contains("bị lặp trong file", errors);

        var students = await StudentsAsync(world, cls.ClassId);
        Assert.Equal(1, students.GetArrayLength());
    }

    [Fact]
    public async Task Existing_student_is_added_without_a_new_account()
    {
        var world = await _factory.WorldAsync();
        var first = await world.CreateClassAsync();
        var second = await world.CreateClassAsync();
        var row = NewRow();
        await Api.OkAsync(ImportAsync(world.Admin, first.ClassId, Xlsx(row)));
        var mailsBefore = _factory.Emails.Sent.Count(e => e.To == row.Email);

        var result = await Api.OkAsync(ImportAsync(world.Admin, second.ClassId, Xlsx(row)));

        Assert.Equal(0, Api.Field(result, "createdUsers").GetInt32());
        Assert.Equal(1, Api.Field(result, "existingAccounts").GetInt32());
        Assert.Equal(mailsBefore, _factory.Emails.Sent.Count(e => e.To == row.Email));
        Assert.NotNull(Find(await StudentsAsync(world, second.ClassId), row.Code));
    }

    [Fact]
    public async Task Importing_the_same_list_twice_is_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var a = NewRow();
        var b = NewRow();
        await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(a, b)));

        var again = await ImportAsync(world.Admin, cls.ClassId, Xlsx(a, b));

        Assert.Equal(HttpStatusCode.Conflict, again.Status);
        Assert.Equal(2, (await StudentsAsync(world, cls.ClassId)).GetArrayLength());
    }

    [Fact]
    public async Task Code_owned_by_another_email_is_skipped()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var original = NewRow();
        await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(original)));
        var other = await world.CreateClassAsync();
        var clash = NewRow() with { Code = original.Code };

        var result = await Api.OkAsync(ImportAsync(world.Admin, other.ClassId, Xlsx(clash)));

        Assert.Equal(0, Api.Field(result, "enrolledStudents").GetInt32());
        Assert.Contains("đã thuộc tài khoản có email khác", Api.Field(result, "errors").ToString());
    }

    [Fact]
    public async Task Email_of_a_student_with_another_code_is_skipped()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var original = NewRow();
        await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(original)));
        var other = await world.CreateClassAsync();
        var clash = NewRow() with { Email = original.Email };

        var result = await Api.OkAsync(ImportAsync(world.Admin, other.ClassId, Xlsx(clash)));

        Assert.Contains("MSSV khác", Api.Field(result, "errors").ToString());
    }

    [Fact]
    public async Task Email_of_a_staff_account_is_skipped()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var row = NewRow() with { Email = "labstaff01@smartlab.test" };

        var result = await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(row)));

        Assert.Contains("không phải sinh viên", Api.Field(result, "errors").ToString());
    }

    [Fact]
    public async Task Rows_beyond_the_class_size_are_skipped()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var classBody = await Api.OkAsync(Api.GetAsync(world.Admin, $"/api/classes/{cls.ClassId}"));
        await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/classes/{cls.ClassId}", new
        {
            courseId = world.CourseId,
            semesterId = world.SemesterId,
            maxStudents = 2,
            classCode = Api.Text(classBody, "classCode"),
            instructorId = Api.Id(classBody, "instructorId"),
        }));

        var result = await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(NewRow(), NewRow(), NewRow())));

        Assert.Equal(2, Api.Field(result, "enrolledStudents").GetInt32());
        Assert.Contains("Lớp đã đủ 2 sinh viên", Api.Field(result, "errors").ToString());
    }

    [Fact]
    public async Task Csv_with_semicolons_and_quotes_is_read()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var a = NewRow();
        var b = NewRow();
        var csv = "MSSV;Họ tên;Email;Ngành;Khóa\n"
                  + $"{a.Code};\"Nguyễn \"\"Văn\"\" A\";{a.Email};SE;K18\n"
                  + "\n"
                  + $"{b.Code};{b.Name};{b.Email}\n";
        var bytes = Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();

        var result = await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, File(bytes, "roster.csv", "text/csv")));

        Assert.Equal(2, Api.Field(result, "enrolledStudents").GetInt32());
        var students = await StudentsAsync(world, cls.ClassId);
        Assert.Equal("Nguyễn \"Văn\" A", Api.Text(Find(students, a.Code)!.Value, "fullName"));
    }

    [Fact]
    public async Task Broken_excel_file_is_rejected()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();

        var result = await ImportAsync(world.Admin, cls.ClassId,
            File(Encoding.UTF8.GetBytes("not an excel file"), "roster.xlsx", "application/octet-stream"));

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task Only_xlsx_or_csv_files_are_accepted()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();

        var result = await ImportAsync(world.Admin, cls.ClassId,
            File(Encoding.UTF8.GetBytes("MSSV,Email"), "roster.txt", "text/plain"));

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task Import_into_a_missing_class_is_not_found()
    {
        var world = await _factory.WorldAsync();

        var result = await ImportAsync(world.Admin, Guid.NewGuid(), Xlsx(NewRow()));

        Assert.Equal(HttpStatusCode.NotFound, result.Status);
    }

    [Fact]
    public async Task Lecturer_cannot_import_a_roster()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();

        var result = await ImportAsync(cls.Lecturer, cls.ClassId, Xlsx(NewRow()));

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }

    [Fact]
    public async Task Single_add_creates_the_student_and_a_second_add_conflicts()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var row = NewRow();
        var body = new { studentCode = row.Code.ToLowerInvariant(), fullName = row.Name, email = row.Email.ToUpperInvariant() };

        var added = await Api.PostAsync(world.Admin, $"/api/classes/{cls.ClassId}/students", body);
        var again = await Api.PostAsync(world.Admin, $"/api/classes/{cls.ClassId}/students", body);

        Assert.Equal(HttpStatusCode.Created, added.Status);
        Assert.Equal(row.Code, Api.Text(added.Data, "studentCode"));
        Assert.True(Api.Field(added.Data, "activationPending").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, again.Status);
    }

    [Fact]
    public async Task Dropped_student_can_study_again_but_not_while_in_a_team()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var loner = await cls.CreateStudentAsync();
        var leader = await cls.CreateStudentAsync();
        await cls.CreateTeamAsync(leader);
        var url = (Guid id) => $"/api/classes/{cls.ClassId}/students/{id}/status";

        var dropped = await Api.OkAsync(Api.PutAsync(world.Admin, url(loner.StudentProfileId), new { status = "Dropped" }));
        var droppedAgain = await Api.PutAsync(world.Admin, url(loner.StudentProfileId), new { status = "Dropped" });
        var back = await Api.OkAsync(Api.PutAsync(world.Admin, url(loner.StudentProfileId), new { status = "Studying" }));
        var leaderDropped = await Api.PutAsync(world.Admin, url(leader.StudentProfileId), new { status = "Dropped" });
        var unknown = await Api.PutAsync(world.Admin, url(loner.StudentProfileId), new { status = "Graduated" });

        Assert.Equal("Dropped", Api.Text(dropped, "status"));
        Assert.Equal(HttpStatusCode.BadRequest, droppedAgain.Status);
        Assert.Equal("Studying", Api.Text(back, "status"));
        Assert.Equal(HttpStatusCode.Conflict, leaderDropped.Status);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.Status);
    }

    [Fact]
    public async Task Dropping_a_student_rejects_the_pending_invitation()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var invited = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = invited.StudentProfileId }));

        await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/classes/{cls.ClassId}/students/{invited.StudentProfileId}/status",
            new { status = "Dropped" }));

        var invitations = await Api.OkAsync(Api.GetAsync(invited.Client, "/api/team-invitations/me"));
        Assert.Equal(0, invitations.GetArrayLength());
    }

    [Fact]
    public async Task Dropped_student_in_the_file_is_reported_not_re_enrolled()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var row = NewRow();
        await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(row)));
        var profileId = Api.Id(Find(await StudentsAsync(world, cls.ClassId), row.Code)!.Value, "studentProfileId");
        await Api.OkAsync(Api.PutAsync(world.Admin, $"/api/classes/{cls.ClassId}/students/{profileId}/status", new { status = "Dropped" }));

        var result = await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(row, NewRow())));

        Assert.Contains("Dropped", Api.Field(result, "errors").ToString());
    }

    [Fact]
    public async Task Student_without_team_data_can_be_removed_but_a_leader_cannot()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var loner = await cls.CreateStudentAsync();
        var leader = await cls.CreateStudentAsync();
        await cls.CreateTeamAsync(leader);

        var removed = await Api.SendAsync(world.Admin, HttpMethod.Delete, $"/api/classes/{cls.ClassId}/students/{loner.StudentProfileId}", null);
        var leaderRemoved = await Api.SendAsync(world.Admin, HttpMethod.Delete, $"/api/classes/{cls.ClassId}/students/{leader.StudentProfileId}", null);
        var missing = await Api.SendAsync(world.Admin, HttpMethod.Delete, $"/api/classes/{cls.ClassId}/students/{loner.StudentProfileId}", null);

        Assert.Equal(HttpStatusCode.NoContent, removed.Status);
        Assert.Equal(HttpStatusCode.Conflict, leaderRemoved.Status);
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }

    [Fact]
    public async Task Admin_activates_an_imported_student_with_a_temporary_password()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var row = NewRow();
        await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(row)));
        var userId = Api.Id(Find(await StudentsAsync(world, cls.ClassId), row.Code)!.Value, "userId");

        var tooSoon = await Api.PostAsync(world.Admin, $"/api/users/{userId}/resend-activation");
        await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/users/{userId}/activate", new { temporaryPassword = "TamThoi123" }));
        var twice = await Api.PostAsync(world.Admin, $"/api/users/{userId}/activate", new { temporaryPassword = "TamThoi123" });
        var client = await Api.LoginAsync(_factory, row.Code.ToLowerInvariant(), "TamThoi123");
        var me = await Api.OkAsync(Api.GetAsync(client, "/api/auth/me"));

        Assert.Equal(HttpStatusCode.BadRequest, tooSoon.Status);
        Assert.Equal(HttpStatusCode.Conflict, twice.Status);
        Assert.True(Api.Field(me, "mustChangePassword").GetBoolean());
    }

    [Fact]
    public async Task Admin_activates_every_pending_student_of_a_class()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await Api.OkAsync(ImportAsync(world.Admin, cls.ClassId, Xlsx(NewRow(), NewRow(), NewRow())));

        var result = await Api.OkAsync(Api.PostAsync(world.Admin, $"/api/users/activate-class/{cls.ClassId}",
            new { temporaryPassword = "TamThoi123" }));
        var missing = await Api.PostAsync(world.Admin, $"/api/users/activate-class/{Guid.NewGuid()}",
            new { temporaryPassword = "TamThoi123" });

        Assert.Equal(3, Api.Field(result, "activated").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }
}
