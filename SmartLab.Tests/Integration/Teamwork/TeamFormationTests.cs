using System.Net;
using System.Text.Json;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Teamwork;

/// <summary>F-05: the lecturer's side of team formation — settings, closing, auto-assign, manual placement, merges and moves.</summary>
[Collection(ApiCollection.Name)]
public class TeamFormationTests
{
    private readonly ApiFactory _factory;

    public TeamFormationTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static string Url(TestClass cls, string path = "") => $"/api/classes/{cls.ClassId}/team-formation{path}";

    private static Task<JsonElement> SettingsAsync(TestClass cls, int min, int max)
        => Api.OkAsync(Api.PutAsync(cls.Lecturer, Url(cls, "/settings"),
            new { minTeamSize = min, maxTeamSize = max, deadline = DateTime.UtcNow.AddDays(20) }));

    private static Task<JsonElement> CloseAsync(TestClass cls) => Api.OkAsync(Api.PostAsync(cls.Lecturer, Url(cls, "/close")));

    private static async Task<(Guid TeamId, TestStudent Leader, TestStudent[] Members)> TeamAsync(TestClass cls, int members)
    {
        var leader = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        var added = new List<TestStudent>();
        for (var i = 0; i < members; i++)
        {
            var friend = await cls.CreateStudentAsync();
            await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = friend.StudentProfileId }));
            await Api.OkAsync(Api.PutAsync(friend.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Accepted" }));
            added.Add(friend);
        }

        return (teamId, leader, added.ToArray());
    }

    private static JsonElement TeamOf(JsonElement formation, Guid teamId)
        => Api.Field(formation, "teams").EnumerateArray().Single(t => Api.Id(t, "teamId") == teamId);

    private static int Accepted(JsonElement formation, Guid teamId) => Api.Field(TeamOf(formation, teamId), "acceptedCount").GetInt32();

    [Fact]
    public async Task Student_sees_the_settings_but_not_the_team_list()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await TeamAsync(cls, 1);
        var student = await cls.CreateStudentAsync();

        var asStudent = await Api.OkAsync(Api.GetAsync(student.Client, Url(cls)));
        var asLecturer = await Api.OkAsync(Api.GetAsync(cls.Lecturer, Url(cls)));

        Assert.Equal(4, Api.Field(asStudent, "maxTeamSize").GetInt32());
        Assert.True(Api.Field(asStudent, "studentsCanChangeTeams").GetBoolean());
        Assert.Equal(0, Api.Field(asStudent, "teams").GetArrayLength());
        Assert.Equal(1, Api.Field(asLecturer, "teams").GetArrayLength());
        Assert.Equal(1, Api.Field(asLecturer, "unassignedCount").GetInt32());
    }

    [Fact]
    public async Task Outsiders_cannot_read_or_change_the_class_formation()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var other = await world.CreateClassAsync();
        var outsider = await other.CreateStudentAsync();

        var read = await Api.GetAsync(outsider.Client, Url(cls));
        var change = await Api.PostAsync(other.Lecturer, Url(cls, "/close"));
        var missing = await Api.GetAsync(cls.Lecturer, $"/api/classes/{Guid.NewGuid()}/team-formation");

        Assert.Equal(HttpStatusCode.Forbidden, read.Status);
        Assert.Equal(HttpStatusCode.Forbidden, change.Status);
        Assert.True((int)missing.Status is 403 or 404, missing.ToString());
    }

    [Fact]
    public async Task Max_size_cannot_drop_below_the_largest_team()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await TeamAsync(cls, 2);

        var result = await Api.PutAsync(cls.Lecturer, Url(cls, "/settings"),
            new { minTeamSize = 1, maxTeamSize = 2, deadline = DateTime.UtcNow.AddDays(20) });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
        Assert.Contains("không được nhỏ hơn 3", result.Message);
    }

    [Fact]
    public async Task Min_size_cannot_exceed_a_team_that_already_has_a_project()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, _) = await TeamAsync(cls, 0);
        await cls.CreateProjectAsync(leader, teamId, (world.ResistorId, 1));

        var result = await Api.PutAsync(cls.Lecturer, Url(cls, "/settings"),
            new { minTeamSize = 2, maxTeamSize = 4, deadline = DateTime.UtcNow.AddDays(20) });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
    }

    [Fact]
    public async Task Closing_cancels_pending_invitations_and_stops_students_from_joining()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var invited = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        await Api.OkAsync(Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = invited.StudentProfileId }));

        var closed = await CloseAsync(cls);
        var accept = await Api.PutAsync(invited.Client, $"/api/team-invitations/{teamId}/response", new { decision = "Accepted" });

        Assert.False(Api.Field(closed, "studentsCanChangeTeams").GetBoolean());
        Assert.Equal(0, Api.Field(TeamOf(closed, teamId), "pendingCount").GetInt32());
        Assert.True((int)accept.Status is 400 or 404 or 409, accept.ToString());
    }

    [Fact]
    public async Task Auto_assign_needs_the_formation_to_be_closed()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await cls.CreateStudentAsync();

        var preview = await Api.GetAsync(cls.Lecturer, Url(cls, "/auto-assign/preview"));
        var (teamId, _, _) = await TeamAsync(cls, 0);
        var loner = await cls.CreateStudentAsync();
        var apply = await Api.PostAsync(cls.Lecturer, Url(cls, "/assignments"),
            new { existingTeams = new[] { new { teamId, studentProfileIds = new[] { loner.StudentProfileId } } } });

        Assert.Equal(HttpStatusCode.Conflict, preview.Status);
        Assert.Equal(HttpStatusCode.Conflict, apply.Status);
    }

    [Fact]
    public async Task Applying_the_auto_assign_preview_places_every_student()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await SettingsAsync(cls, 2, 3);
        await TeamAsync(cls, 1);
        for (var i = 0; i < 5; i++)
            await cls.CreateStudentAsync();
        await CloseAsync(cls);

        var preview = await Api.OkAsync(Api.GetAsync(cls.Lecturer, Url(cls, "/auto-assign/preview")));
        var request = new
        {
            existingTeams = Api.Field(preview, "existingTeams").EnumerateArray().Select(t => new
            {
                teamId = Api.Id(t, "teamId"),
                studentProfileIds = Api.Field(t, "addedStudents").EnumerateArray().Select(s => Api.Id(s, "studentProfileId")).ToArray(),
            }).ToArray(),
            newTeams = Api.Field(preview, "newTeams").EnumerateArray().Select(t => new
            {
                teamName = Api.Text(t, "teamName"),
                leaderStudentProfileId = Api.Id(t, "leaderStudentProfileId"),
                studentProfileIds = Api.Field(t, "students").EnumerateArray().Select(s => Api.Id(s, "studentProfileId")).ToArray(),
            }).ToArray(),
            merges = Api.Field(preview, "merges").EnumerateArray().Select(m => new
            {
                sourceTeamId = Api.Id(m, "sourceTeamId"),
                targetTeamId = Api.Id(m, "targetTeamId"),
            }).ToArray(),
            allowExceedMax = true,
        };
        var result = await Api.OkAsync(Api.PostAsync(cls.Lecturer, Url(cls, "/assignments"), request));
        var again = await Api.OkAsync(Api.GetAsync(cls.Lecturer, Url(cls, "/auto-assign/preview")));

        Assert.Equal(0, Api.Field(result, "unassignedCount").GetInt32());
        Assert.Equal(0, Api.Field(result, "underMinTeamCount").GetInt32());
        Assert.Contains("Cả lớp đã có nhóm đủ người", Api.Field(again, "warnings").ToString());
    }

    [Fact]
    public async Task Lecturer_places_students_in_a_new_team_and_an_existing_team()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, _, _) = await TeamAsync(cls, 0);
        var a = await cls.CreateStudentAsync();
        var b = await cls.CreateStudentAsync();
        var c = await cls.CreateStudentAsync();
        await CloseAsync(cls);

        var result = await Api.OkAsync(Api.PostAsync(cls.Lecturer, Url(cls, "/assignments"), new
        {
            existingTeams = new[] { new { teamId, studentProfileIds = new[] { a.StudentProfileId } } },
            newTeams = new[] { new { teamName = $"Nhóm GV {LabWorld.Next()}", leaderStudentProfileId = b.StudentProfileId, studentProfileIds = new[] { b.StudentProfileId, c.StudentProfileId } } },
        }));

        Assert.Equal(2, Accepted(result, teamId));
        Assert.Equal(2, Api.Field(result, "teamCount").GetInt32());
        Assert.Equal(0, Api.Field(result, "unassignedCount").GetInt32());
        var myTeam = await Api.OkAsync(Api.GetAsync(c.Client, $"/api/classes/{cls.ClassId}/team"));
        Assert.Contains(b.StudentCode, myTeam.ToString());
    }

    [Fact]
    public async Task Invalid_placements_are_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await SettingsAsync(cls, 2, 3);
        var (teamId, leader, members) = await TeamAsync(cls, 2);
        var a = await cls.CreateStudentAsync();
        var b = await cls.CreateStudentAsync();
        await CloseAsync(cls);
        var url = Url(cls, "/assignments");

        var twice = await Api.PostAsync(cls.Lecturer, url, new
        {
            existingTeams = new[] { new { teamId, studentProfileIds = new[] { a.StudentProfileId } } },
            newTeams = new[] { new { teamName = "Nhóm A", leaderStudentProfileId = a.StudentProfileId, studentProfileIds = new[] { a.StudentProfileId, b.StudentProfileId } } },
        });
        var tooSmall = await Api.PostAsync(cls.Lecturer, url, new
        {
            newTeams = new[] { new { teamName = "Nhóm B", leaderStudentProfileId = a.StudentProfileId, studentProfileIds = new[] { a.StudentProfileId } } },
        });
        var alreadyInTeam = await Api.PostAsync(cls.Lecturer, url, new
        {
            newTeams = new[] { new { teamName = "Nhóm C", leaderStudentProfileId = a.StudentProfileId, studentProfileIds = new[] { a.StudentProfileId, members[0].StudentProfileId } } },
        });
        var overMax = await Api.PostAsync(cls.Lecturer, url, new
        {
            existingTeams = new[] { new { teamId, studentProfileIds = new[] { a.StudentProfileId } } },
        });
        var unknownTeam = await Api.PostAsync(cls.Lecturer, url, new
        {
            existingTeams = new[] { new { teamId = Guid.NewGuid(), studentProfileIds = new[] { a.StudentProfileId } } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, twice.Status);
        Assert.Equal(HttpStatusCode.BadRequest, tooSmall.Status);
        Assert.Equal(HttpStatusCode.BadRequest, alreadyInTeam.Status);
        Assert.Equal(HttpStatusCode.Conflict, overMax.Status);
        Assert.Equal(HttpStatusCode.NotFound, unknownTeam.Status);
        _ = leader;
    }

    [Fact]
    public async Task Confirmed_placement_may_exceed_the_maximum()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await SettingsAsync(cls, 1, 2);
        var (teamId, _, _) = await TeamAsync(cls, 1);
        var a = await cls.CreateStudentAsync();
        await CloseAsync(cls);

        var result = await Api.OkAsync(Api.PostAsync(cls.Lecturer, Url(cls, "/assignments"), new
        {
            existingTeams = new[] { new { teamId, studentProfileIds = new[] { a.StudentProfileId } } },
            allowExceedMax = true,
        }));

        Assert.Equal(3, Accepted(result, teamId));
    }

    [Fact]
    public async Task Team_below_the_minimum_is_merged_into_another()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (small, smallLeader, _) = await TeamAsync(cls, 0);
        var (target, _, _) = await TeamAsync(cls, 1);
        await SettingsAsync(cls, 2, 4);
        await CloseAsync(cls);

        var result = await Api.OkAsync(Api.PostAsync(cls.Lecturer, Url(cls, "/assignments"), new
        {
            merges = new[] { new { sourceTeamId = small, targetTeamId = target } },
        }));

        Assert.Equal(1, Api.Field(result, "teamCount").GetInt32());
        Assert.Equal(3, Accepted(result, target));
        var myTeam = await Api.OkAsync(Api.GetAsync(smallLeader.Client, $"/api/classes/{cls.ClassId}/team"));
        Assert.Equal(target, Api.Id(myTeam, "teamId"));
    }

    [Fact]
    public async Task Team_with_a_project_cannot_be_merged()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (small, leader, _) = await TeamAsync(cls, 0);
        await cls.CreateProjectAsync(leader, small, (world.ResistorId, 1));
        var (target, _, _) = await TeamAsync(cls, 1);
        await CloseAsync(cls);

        var result = await Api.PostAsync(cls.Lecturer, Url(cls, "/assignments"), new
        {
            merges = new[] { new { sourceTeamId = small, targetTeamId = target } },
        });

        Assert.Equal(HttpStatusCode.Conflict, result.Status);
    }

    [Fact]
    public async Task Lecturer_moves_a_member_to_another_team()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (from, _, members) = await TeamAsync(cls, 1);
        var (to, _, _) = await TeamAsync(cls, 0);

        var result = await Api.OkAsync(Api.PostAsync(cls.Lecturer, Url(cls, "/moves"),
            new { studentProfileId = members[0].StudentProfileId, targetTeamId = to }));

        Assert.Equal(1, Accepted(result, from));
        Assert.Equal(2, Accepted(result, to));
    }

    [Fact]
    public async Task Moving_a_lone_leader_removes_the_empty_team()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (from, leader, _) = await TeamAsync(cls, 0);
        var (to, _, _) = await TeamAsync(cls, 0);

        var result = await Api.OkAsync(Api.PostAsync(cls.Lecturer, Url(cls, "/moves"),
            new { studentProfileId = leader.StudentProfileId, targetTeamId = to }));

        Assert.Equal(1, Api.Field(result, "teamCount").GetInt32());
        Assert.DoesNotContain(Api.Field(result, "teams").EnumerateArray(), t => Api.Id(t, "teamId") == from);
    }

    [Fact]
    public async Task Invalid_moves_are_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        await SettingsAsync(cls, 1, 2);
        var (from, leader, members) = await TeamAsync(cls, 1);
        var (full, _, _) = await TeamAsync(cls, 1);
        var (open, _, _) = await TeamAsync(cls, 0);
        var loner = await cls.CreateStudentAsync();
        var url = Url(cls, "/moves");

        var leaderWithMembers = await Api.PostAsync(cls.Lecturer, url, new { studentProfileId = leader.StudentProfileId, targetTeamId = open });
        var sameTeam = await Api.PostAsync(cls.Lecturer, url, new { studentProfileId = members[0].StudentProfileId, targetTeamId = from });
        var noTeam = await Api.PostAsync(cls.Lecturer, url, new { studentProfileId = loner.StudentProfileId, targetTeamId = full });
        var unknownTarget = await Api.PostAsync(cls.Lecturer, url, new { studentProfileId = members[0].StudentProfileId, targetTeamId = Guid.NewGuid() });
        var overMax = await Api.PostAsync(cls.Lecturer, url, new { studentProfileId = members[0].StudentProfileId, targetTeamId = full });
        var notInClass = await Api.PostAsync(cls.Lecturer, url, new { studentProfileId = Guid.NewGuid(), targetTeamId = full });

        Assert.Equal(HttpStatusCode.BadRequest, leaderWithMembers.Status);
        Assert.Equal(HttpStatusCode.BadRequest, sameTeam.Status);
        Assert.Equal(HttpStatusCode.BadRequest, noTeam.Status);
        Assert.Equal(HttpStatusCode.NotFound, unknownTarget.Status);
        Assert.Equal(HttpStatusCode.Conflict, overMax.Status);
        Assert.Equal(HttpStatusCode.BadRequest, notInClass.Status);
    }

    [Fact]
    public async Task Lecturer_removes_a_member_but_not_the_leader()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, members) = await TeamAsync(cls, 1);
        var loner = await cls.CreateStudentAsync();
        string Member(Guid id) => Url(cls, $"/members/{id}");

        var removed = await Api.OkAsync(Api.SendAsync(cls.Lecturer, HttpMethod.Delete, Member(members[0].StudentProfileId), null));
        var leaderRemoved = await Api.SendAsync(cls.Lecturer, HttpMethod.Delete, Member(leader.StudentProfileId), null);
        var notInTeam = await Api.SendAsync(cls.Lecturer, HttpMethod.Delete, Member(loner.StudentProfileId), null);

        Assert.Equal(1, Accepted(removed, teamId));
        Assert.Equal(HttpStatusCode.BadRequest, leaderRemoved.Status);
        Assert.Equal(HttpStatusCode.NotFound, notInTeam.Status);
    }

    [Fact]
    public async Task Admin_can_manage_any_class()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();

        var result = await Api.OkAsync(Api.PutAsync(world.Admin, Url(cls, "/settings"),
            new { minTeamSize = 2, maxTeamSize = 5, deadline = DateTime.UtcNow.AddDays(10) }));

        Assert.Equal(5, Api.Field(result, "maxTeamSize").GetInt32());
    }
}
