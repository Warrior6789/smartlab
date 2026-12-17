using Microsoft.EntityFrameworkCore;
using System.Net;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Academic;

/// <summary>The lecturer's decision is kept on the borrow request itself: who decided, when, and the note.</summary>
[Collection(ApiCollection.Name)]
public class BorrowReviewTests
{
    private readonly ApiFactory _factory;

    public BorrowReviewTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Approving_records_the_lecturer_on_the_request()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId, "Đủ linh kiện"));

        var saved = await ReviewAsync(projectId);
        Assert.Equal("Approved", saved.Status);
        Assert.Equal(saved.LecturerUserId, saved.ReviewedBy);
        Assert.NotNull(saved.ReviewedAt);
        Assert.Equal("Đủ linh kiện", saved.ReviewComment);

        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        var detail = await BorrowSteps.DetailAsync(student.Client, requestId);
        Assert.False(string.IsNullOrEmpty(Api.Text(detail, "reviewedByName")));
        Assert.Equal("Đủ linh kiện", Api.Text(detail, "reviewComment"));
    }

    [Fact]
    public async Task Rejecting_records_the_lecturer_and_keeps_the_reason()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (_, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/reject", new { reason = "Mô tả chưa rõ" }));

        var saved = await ReviewAsync(projectId);
        Assert.Equal("Rejected", saved.Status);
        Assert.Equal(saved.LecturerUserId, saved.ReviewedBy);
        Assert.NotNull(saved.ReviewedAt);
        Assert.Equal("Mô tả chưa rõ", saved.RejectReason);
        Assert.Null(saved.ReviewComment);
    }

    [Fact]
    public async Task Lecturer_of_another_class_cannot_decide()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var other = await world.CreateClassAsync();
        var (_, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        var pending = await Api.OkAsync(Api.GetAsync(other.Lecturer, "/api/projects/pending-approval?size=100"));
        var result = await BorrowSteps.ApproveAsync(other.Lecturer, projectId);

        Assert.DoesNotContain(projectId.ToString(), pending.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
        Assert.Equal("Pending", (await ReviewAsync(projectId)).Status);
    }

    [Fact]
    public async Task Class_with_a_team_keeps_its_lecturer()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var other = await world.CreateClassAsync();
        var (_, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        var classInfo = await TestDb.ReadAsync(_factory, db => db.Classes
            .Where(c => c.ClassId == cls.ClassId)
            .Select(c => new { c.ClassCode, c.CourseId, c.MaxStudents })
            .SingleAsync());
        var newInstructorId = await TestDb.ReadAsync(_factory, db => db.Classes
            .Where(c => c.ClassId == other.ClassId)
            .Select(c => c.InstructorId!.Value)
            .SingleAsync());
        var n = LabWorld.Next();

        var update = await Api.PutAsync(world.Admin, $"/api/classes/{cls.ClassId}", new
        {
            classCode = classInfo.ClassCode,
            courseId = classInfo.CourseId,
            maxStudents = classInfo.MaxStudents,
            instructorId = newInstructorId,
        });
        var assign = await Api.PostAsync(world.Admin, "/api/classes/assign-instructor", new
        {
            classId = cls.ClassId,
            instructorCode = $"GVK{n}",
            fullName = $"Giảng viên K{n}",
            email = $"gvk{n}@example.test",
            replaceExisting = true,
        });

        Assert.Equal(HttpStatusCode.BadRequest, update.Status);
        Assert.Equal(HttpStatusCode.BadRequest, assign.Status);
        Assert.False(await TestDb.ReadAsync(_factory, db => db.Users.AnyAsync(u => u.Email == $"gvk{n}@example.test")));

        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        var saved = await ReviewAsync(projectId);
        Assert.Equal("Approved", saved.Status);
        Assert.Equal(saved.LecturerUserId, saved.ReviewedBy);
    }

    private Task<ReviewRow> ReviewAsync(Guid projectId)
        => TestDb.ReadAsync(_factory, db => db.BorrowRequests
            .Where(r => r.ProjectId == projectId)
            .Select(r => new ReviewRow(
                r.Status, r.ReviewedBy, r.ReviewedAt, r.ReviewComment, r.RejectReason, r.Class!.Instructor!.UserId))
            .SingleAsync());

    private sealed record ReviewRow(
        string Status, Guid? ReviewedBy, DateTime? ReviewedAt, string? ReviewComment, string? RejectReason, Guid LecturerUserId);
}
