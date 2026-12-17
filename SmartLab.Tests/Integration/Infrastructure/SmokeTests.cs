using System.Net;

namespace SmartLab.Tests.Integration.Infrastructure;

[Collection(ApiCollection.Name)]
public class SmokeTests
{
    private readonly ApiFactory _factory;

    public SmokeTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Health_check_reaches_the_test_database()
    {
        var response = await _factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Seeded_admin_can_log_in()
    {
        var client = await Api.LoginAsync(_factory, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

        var me = await Api.OkAsync(Api.GetAsync(client, "/api/auth/me"));

        Assert.Equal(ApiFactory.AdminEmail, Api.Text(me, "email"));
    }

    [Fact]
    public async Task Lab_world_and_a_submitted_project_can_be_built()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();

        var (_, projectId) = await cls.SubmittedProjectAsync((world.ResistorId, 10));

        Assert.NotEqual(Guid.Empty, projectId);
    }
}
