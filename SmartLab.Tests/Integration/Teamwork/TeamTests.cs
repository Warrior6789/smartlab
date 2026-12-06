using System.Net;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Integration.Teamwork;

/// <summary>MF2: teams, invitations and the lecturer's team settings.</summary>
[Collection(ApiCollection.Name)]
public class TeamTests
{
    private readonly ApiFactory _factory;

    public TeamTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Invited_classmate_joins_after_accepting()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var friend = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);

        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = friend.StudentProfileId }));
        var invitations = await Api.OkAsync(Api.GetAsync(friend.Client, "/api/team-invitations/me"));
        var invitation = invitations.EnumerateArray().Single();
        Assert.Equal(teamId, Api.Id(invitation, "teamId"));
        await Api.OkAsync(Api.PutAsync(friend.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Accepted" }));

        var team = await Api.OkAsync(Api.GetAsync(leader.Client, $"/api/teams/{teamId}"));
        Assert.Contains(friend.StudentCode, team.ToString());
    }

    [Fact]
    public async Task Student_cannot_open_a_second_team_in_the_class()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        await cls.CreateTeamAsync(leader);

        var second = await Api.PostAsync(leader.Client, $"/api/classes/{cls.ClassId}/teams", new { teamName = "Nhóm thứ hai" });

        Assert.Equal(HttpStatusCode.Conflict, second.Status);
    }

    [Fact]
    public async Task No_team_before_the_lecturer_sets_the_team_size()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await Api.OkAsync(Api.PostAsync(cls.Lecturer, $"/api/classes/{cls.ClassId}/team-formation/close", new { }));
        var student = await cls.CreateStudentAsync();

        var result = await Api.PostAsync(student.Client, $"/api/classes/{cls.ClassId}/teams", new { teamName = "Nhóm muộn" });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
    }

    [Fact]
    public async Task Team_deadline_after_the_semester_end_is_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var afterEnd = world.SemesterEnd.AddDays(5).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var result = await Api.PutAsync(cls.Lecturer, $"/api/classes/{cls.ClassId}/team-formation/settings",
            new { minTeamSize = 1, maxTeamSize = 4, deadline = afterEnd });

        Assert.True((int)result.Status is 400 or 409, result.ToString());
    }

    [Fact]
    public async Task Team_needs_the_minimum_members_for_a_project()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await Api.OkAsync(Api.PutAsync(cls.Lecturer, $"/api/classes/{cls.ClassId}/team-formation/settings",
            new { minTeamSize = 2, maxTeamSize = 4, deadline = DateTime.UtcNow.AddDays(20) }));
        var leader = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);

        var result = await Api.PostAsync(leader.Client, $"/api/teams/{teamId}/project", new
        {
            title = "Đề tài một người",
            description = "Thử",
            components = Array.Empty<object>(),
            selfSuppliedItems = Array.Empty<object>(),
        });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
        Assert.Contains("tối thiểu 2", result.Message);
    }
}
