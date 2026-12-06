using System.Net;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Academic;

/// <summary>MF5: an approved project may ask for more, one request at a time, at most 3 times.</summary>
[Collection(ApiCollection.Name)]
public class SupplementaryBorrowTests
{
    private readonly ApiFactory _factory;

    public SupplementaryBorrowTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static Task<ApiResult> AskMoreAsync(TestStudent leader, Guid projectId, Guid componentId)
        => Api.PostAsync(leader.Client, $"/api/projects/{projectId}/supplementary-borrow", new
        {
            reason = "Linh kiện bị cháy khi thử mạch",
            components = new[] { new { componentId, quantity = 1 } },
        });

    private async Task<(TestClass Class, TestStudent Leader, Guid ProjectId, LabWorld World)> ApprovedProjectAsync()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (leader, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 2));
        await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        return (cls, leader, projectId, world);
    }

    [Fact]
    public async Task Draft_project_cannot_ask_for_more()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        var projectId = await cls.CreateProjectAsync(leader, teamId, (world.ResistorId, 1));

        var result = await AskMoreAsync(leader, projectId, world.ResistorId);

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
    }

    [Fact]
    public async Task Only_one_request_waits_at_a_time()
    {
        var (_, leader, projectId, world) = await ApprovedProjectAsync();

        await Api.OkAsync(AskMoreAsync(leader, projectId, world.ResistorId));
        var second = await AskMoreAsync(leader, projectId, world.ResistorId);

        Assert.Equal(HttpStatusCode.Conflict, second.Status);
        Assert.Equal("Nhóm đang có đơn mượn thêm chờ duyệt", second.Message);
    }

    [Fact]
    public async Task Withdrawn_request_frees_the_slot()
    {
        var (_, leader, projectId, world) = await ApprovedProjectAsync();
        await Api.OkAsync(AskMoreAsync(leader, projectId, world.ResistorId));

        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/projects/{projectId}/supplementary-borrow/withdraw", new { }));

        await Api.OkAsync(AskMoreAsync(leader, projectId, world.ResistorId));
    }

    [Fact]
    public async Task Fourth_request_is_refused()
    {
        var (cls, leader, projectId, world) = await ApprovedProjectAsync();
        for (var i = 0; i < 3; i++)
        {
            await Api.OkAsync(AskMoreAsync(leader, projectId, world.ResistorId));
            await Api.OkAsync(BorrowSteps.ApproveAsync(cls.Lecturer, projectId));
        }

        var fourth = await AskMoreAsync(leader, projectId, world.ResistorId);

        Assert.Equal(HttpStatusCode.Conflict, fourth.Status);
        Assert.Contains("3/3", fourth.Message);
    }

    /// <summary>Rejected and cancelled requests do not use up one of the 3 tries.</summary>
    [Fact]
    public async Task Rejected_requests_do_not_count()
    {
        var (cls, leader, projectId, world) = await ApprovedProjectAsync();
        for (var i = 0; i < 3; i++)
        {
            await Api.OkAsync(AskMoreAsync(leader, projectId, world.ResistorId));
            await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/reject", new { reason = $"Lần {i + 1}" }));
        }

        await Api.OkAsync(AskMoreAsync(leader, projectId, world.ResistorId));
    }

    [Fact]
    public async Task Rejecting_the_extra_request_keeps_the_project_approved()
    {
        var (cls, leader, projectId, world) = await ApprovedProjectAsync();
        await Api.OkAsync(AskMoreAsync(leader, projectId, world.ResistorId));

        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/projects/{projectId}/reject", new { reason = "Đủ rồi" }));

        var project = await Api.OkAsync(Api.GetAsync(leader.Client, $"/api/projects/{projectId}"));
        Assert.Equal("Approved", Api.Text(project, "status"));
    }
}
