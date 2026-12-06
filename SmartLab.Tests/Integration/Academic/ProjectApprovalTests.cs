using Microsoft.EntityFrameworkCore;
using System.Net;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Academic;

/// <summary>MF3: the lecturer approves (possibly lowering quantities) or rejects a submitted project.</summary>
[Collection(ApiCollection.Name)]
public class ProjectApprovalTests
{
    private readonly ApiFactory _factory;

    public ProjectApprovalTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Submitted_project_waits_for_the_lecturer()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        var project = await Api.OkAsync(Api.GetAsync(student.Client, $"/api/projects/{projectId}"));
        var pending = await Api.OkAsync(Api.GetAsync(cls.Lecturer, "/api/projects/pending-approval?size=100"));

        Assert.Equal("Submitted", Api.Text(project, "status"));
        Assert.Contains(projectId.ToString(), pending.ToString());
    }

    [Fact]
    public async Task Lowering_without_comment_is_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (_, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        var result = await BorrowSteps.ApproveAsync(cls.Lecturer, projectId, null, (world.ResistorId, 2));

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task Approving_nothing_is_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (_, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        var result = await BorrowSteps.ApproveAsync(cls.Lecturer, projectId, "Không cấp", (world.ResistorId, 0));

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Equal("Submitted", Api.Text(await Api.OkAsync(Api.GetAsync(cls.Lecturer, $"/api/projects/{projectId}")), "status"));
    }

    [Fact]
    public async Task Raising_a_quantity_is_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (_, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        var result = await BorrowSteps.ApproveAsync(cls.Lecturer, projectId, "Cho thêm", (world.ResistorId, 9));

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task Zero_drops_one_component_and_keeps_the_others()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4), (world.ArduinoId, 1));

        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId, "Arduino dùng của nhóm", (world.ArduinoId, 0)));

        var requestId = await BorrowSteps.BorrowRequestIdAsync(student.Client, projectId);
        var items = Api.Field(await BorrowSteps.DetailAsync(student.Client, requestId), "items").EnumerateArray().ToList();
        Assert.Single(items);
        Assert.Equal(world.ResistorId, Api.Id(items[0], "componentId"));
    }

    [Fact]
    public async Task Reject_needs_a_reason_and_lets_the_team_resubmit()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (student, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 4));

        var empty = await Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/reject", new { reason = "" });
        Assert.Equal(HttpStatusCode.BadRequest, empty.Status);

        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/reject", new { reason = "Mô tả chưa rõ" }));
        var project = await Api.OkAsync(Api.GetAsync(student.Client, $"/api/projects/{projectId}"));
        Assert.Equal("Rejected", Api.Text(project, "status"));

        await Api.OkAsync(cls.SubmitAsync(student, projectId));
    }

    /// <summary>The lab of the course must hold enough; labs never lend to each other.</summary>
    [Fact]
    public async Task Submit_stops_when_the_lab_has_too_few()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var available = await TestDb.ReadAsync(_factory, db => db.ComponentItems
            .CountAsync(i => i.ComponentId == world.ArduinoId && i.Status == "Available"));
        var leader = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        var projectId = await cls.CreateProjectAsync(leader, teamId, (world.ArduinoId, available + 1));

        var result = await cls.SubmitAsync(leader, projectId);

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
        Assert.Contains("không đủ: Arduino Uno R3", result.Message);
    }

}
