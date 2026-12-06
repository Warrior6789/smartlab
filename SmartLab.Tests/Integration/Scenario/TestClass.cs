using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Integration.Scenario;

/// <summary>A class with its lecturer; creates students, teams and projects in it.</summary>
public class TestClass
{
    public TestClass(LabWorld world, Guid classId, HttpClient lecturer)
    {
        World = world;
        ClassId = classId;
        Lecturer = lecturer;
    }

    public LabWorld World { get; }
    public Guid ClassId { get; }
    public HttpClient Lecturer { get; }

    public Task<TestStudent> CreateStudentAsync() => World.CreateStudentAsync(ClassId);

    /// <summary>The student opens a team alone (minimum is 1) and becomes its leader.</summary>
    public async Task<Guid> CreateTeamAsync(TestStudent leader)
    {
        var team = await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/classes/{ClassId}/teams",
            new { teamName = $"Nhóm {LabWorld.Next()}" }));
        return Api.Id(team, "teamId");
    }

    /// <summary>Draft project of the team asking for the given components (componentId, quantity).</summary>
    public async Task<Guid> CreateProjectAsync(TestStudent leader, Guid teamId, params (Guid ComponentId, int Quantity)[] components)
    {
        var project = await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/project", new
        {
            title = $"Nhà thông minh {LabWorld.Next()}",
            description = "Đo nhiệt độ và bật quạt tự động",
            components = components.Select(c => new { componentId = c.ComponentId, quantity = c.Quantity }).ToArray(),
            selfSuppliedItems = Array.Empty<object>(),
        }));
        return Api.Id(project, "projectId");
    }

    public Task<ApiResult> SubmitAsync(TestStudent leader, Guid projectId)
        => Api.PostAsync(leader.Client, $"/api/projects/{projectId}/submit", new { });

    /// <summary>Student with a team and a submitted project waiting for the lecturer.</summary>
    public async Task<(TestStudent Leader, Guid ProjectId)> SubmittedProjectAsync(params (Guid ComponentId, int Quantity)[] components)
    {
        var leader = await CreateStudentAsync();
        var teamId = await CreateTeamAsync(leader);
        var projectId = await CreateProjectAsync(leader, teamId, components);
        await Api.OkAsync(SubmitAsync(leader, projectId));
        return (leader, projectId);
    }
}
