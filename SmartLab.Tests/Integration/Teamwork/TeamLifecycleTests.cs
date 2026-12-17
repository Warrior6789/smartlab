using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SmartLab.BLL.Interfaces.Teamwork;
using SmartLab.DAL.Context;
using SmartLab.Tests.Integration.Infrastructure;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Integration.Teamwork;

/// <summary>F-05 from the students' side: invitations, leaving, removing, leader hand-over, and the deadline job.</summary>
[Collection(ApiCollection.Name)]
public class TeamLifecycleTests
{
    private readonly ApiFactory _factory;

    public TeamLifecycleTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static Task<ApiResult> InviteAsync(TestStudent leader, Guid teamId, TestStudent student)
        => Api.PostAsync(leader.Client, $"/api/teams/{teamId}/invitations", new { studentProfileId = student.StudentProfileId });

    private static Task<ApiResult> RespondAsync(TestStudent student, Guid teamId, string decision)
        => Api.PutAsync(student.Client, $"/api/team-invitations/{teamId}/response", new { decision });

    private static async Task<(Guid TeamId, TestStudent Leader, TestStudent Member)> PairAsync(TestClass cls)
    {
        var leader = await cls.CreateStudentAsync();
        var member = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        await Api.OkAsync(InviteAsync(leader, teamId, member));
        await Api.OkAsync(RespondAsync(member, teamId, "Accepted"));
        return (teamId, leader, member);
    }

    [Fact]
    public async Task Rejected_invitation_leaves_the_student_without_a_team()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var friend = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        await Api.OkAsync(InviteAsync(leader, teamId, friend));

        await Api.OkAsync(RespondAsync(friend, teamId, "Rejected"));
        var again = await RespondAsync(friend, teamId, "Accepted");
        var myTeam = await Api.GetAsync(friend.Client, $"/api/classes/{cls.ClassId}/team");

        Assert.Equal(HttpStatusCode.Conflict, again.Status);
        Assert.Equal(HttpStatusCode.NotFound, myTeam.Status);
    }

    [Fact]
    public async Task Invalid_invitations_are_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, member) = await PairAsync(cls);
        var other = await world.CreateClassAsync();
        var outsider = await other.CreateStudentAsync();
        var (otherTeam, otherLeader, _) = await PairAsync(cls);
        var free = await cls.CreateStudentAsync();
        await Api.OkAsync(InviteAsync(leader, teamId, free));

        var self = await InviteAsync(leader, teamId, leader);
        var notInClass = await InviteAsync(leader, teamId, outsider);
        var pendingTwice = await InviteAsync(leader, teamId, free);
        var alreadyMember = await InviteAsync(leader, teamId, member);
        var inOtherTeam = await InviteAsync(leader, teamId, otherLeader);
        var byMember = await InviteAsync(member, teamId, free);

        Assert.Equal(HttpStatusCode.BadRequest, self.Status);
        Assert.Equal(HttpStatusCode.BadRequest, notInClass.Status);
        Assert.Equal(HttpStatusCode.Conflict, pendingTwice.Status);
        Assert.Equal(HttpStatusCode.Conflict, alreadyMember.Status);
        Assert.Equal(HttpStatusCode.Conflict, inOtherTeam.Status);
        Assert.Equal(HttpStatusCode.Forbidden, byMember.Status);
        _ = otherTeam;
    }

    [Fact]
    public async Task Competing_invitations_end_with_one_team()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var a = await cls.CreateStudentAsync();
        var b = await cls.CreateStudentAsync();
        var wanted = await cls.CreateStudentAsync();
        var teamA = await cls.CreateTeamAsync(a);
        var teamB = await cls.CreateTeamAsync(b);
        await Api.OkAsync(InviteAsync(a, teamA, wanted));
        await Api.OkAsync(InviteAsync(b, teamB, wanted));

        await Api.OkAsync(RespondAsync(wanted, teamA, "Accepted"));
        var second = await RespondAsync(wanted, teamB, "Accepted");
        var pending = await Api.OkAsync(Api.GetAsync(wanted.Client, "/api/team-invitations/me"));

        Assert.True((int)second.Status is 404 or 409, second.ToString());
        Assert.Equal(0, pending.GetArrayLength());
    }

    [Fact]
    public async Task Leader_withdraws_a_pending_invitation_but_not_a_member()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, member) = await PairAsync(cls);
        var invited = await cls.CreateStudentAsync();
        await Api.OkAsync(InviteAsync(leader, teamId, invited));
        string Url(TestStudent s) => $"/api/teams/{teamId}/invitations/{s.StudentProfileId}";

        await Api.OkAsync(Api.SendAsync(leader.Client, HttpMethod.Delete, Url(invited), null));
        var acceptedOne = await Api.SendAsync(leader.Client, HttpMethod.Delete, Url(member), null);
        var leaderSelf = await Api.SendAsync(leader.Client, HttpMethod.Delete, Url(leader), null);
        var gone = await Api.SendAsync(leader.Client, HttpMethod.Delete, Url(invited), null);

        Assert.Equal(HttpStatusCode.Conflict, acceptedOne.Status);
        Assert.Equal(HttpStatusCode.BadRequest, leaderSelf.Status);
        Assert.Equal(HttpStatusCode.NotFound, gone.Status);
    }

    [Fact]
    public async Task Member_leaves_but_the_leader_must_hand_over_first()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, member) = await PairAsync(cls);

        var leaderLeaves = await Api.PostAsync(leader.Client, $"/api/teams/{teamId}/leave");
        var left = await Api.OkAsync(Api.PostAsync(member.Client, $"/api/teams/{teamId}/leave"));
        var again = await Api.PostAsync(member.Client, $"/api/teams/{teamId}/leave");

        Assert.Equal(HttpStatusCode.BadRequest, leaderLeaves.Status);
        Assert.DoesNotContain(member.StudentCode, left.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, again.Status);
    }

    [Fact]
    public async Task Leader_removes_a_member()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, member) = await PairAsync(cls);

        var removed = await Api.OkAsync(Api.SendAsync(leader.Client, HttpMethod.Delete, $"/api/teams/{teamId}/members/{member.StudentProfileId}", null));
        var self = await Api.SendAsync(leader.Client, HttpMethod.Delete, $"/api/teams/{teamId}/members/{leader.StudentProfileId}", null);
        var missing = await Api.SendAsync(leader.Client, HttpMethod.Delete, $"/api/teams/{teamId}/members/{member.StudentProfileId}", null);

        Assert.DoesNotContain(member.StudentCode, removed.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, self.Status);
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }

    [Fact]
    public async Task Leadership_passes_when_the_member_accepts()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, member) = await PairAsync(cls);

        await Api.OkAsync(Api.PutAsync(leader.Client, $"/api/teams/{teamId}/leader", new { studentProfileId = member.StudentProfileId }));
        var accepted = await Api.OkAsync(Api.PostAsync(member.Client, $"/api/teams/{teamId}/leader/respond", new { decision = "Accepted" }));
        var noOffer = await Api.PostAsync(member.Client, $"/api/teams/{teamId}/leader/respond", new { decision = "Accepted" });

        Assert.Equal(member.StudentProfileId, Api.Id(accepted, "leaderId"));
        Assert.Equal(HttpStatusCode.Conflict, noOffer.Status);
    }

    [Fact]
    public async Task Leadership_offer_can_be_declined()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, member) = await PairAsync(cls);

        await Api.OkAsync(Api.PutAsync(leader.Client, $"/api/teams/{teamId}/leader", new { studentProfileId = member.StudentProfileId }));
        var declined = await Api.OkAsync(Api.PostAsync(member.Client, $"/api/teams/{teamId}/leader/respond", new { decision = "Rejected" }));

        Assert.Equal(leader.StudentProfileId, Api.Id(declined, "leaderId"));
    }

    [Fact]
    public async Task Invalid_leader_transfers_are_refused()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, leader, member) = await PairAsync(cls);
        var stranger = await cls.CreateStudentAsync();
        string Url() => $"/api/teams/{teamId}/leader";

        var toSelf = await Api.PutAsync(leader.Client, Url(), new { studentProfileId = leader.StudentProfileId });
        var toStranger = await Api.PutAsync(leader.Client, Url(), new { studentProfileId = stranger.StudentProfileId });
        var byMember = await Api.PutAsync(member.Client, Url(), new { studentProfileId = member.StudentProfileId });
        var byLecturer = await Api.OkAsync(Api.PutAsync(cls.Lecturer, Url(), new { studentProfileId = member.StudentProfileId }));

        Assert.Equal(HttpStatusCode.BadRequest, toSelf.Status);
        Assert.Equal(HttpStatusCode.BadRequest, toStranger.Status);
        Assert.Equal(HttpStatusCode.Forbidden, byMember.Status);
        Assert.Contains(member.StudentProfileId.ToString(), byLecturer.ToString());
    }

    [Fact]
    public async Task Team_names_are_unique_and_teams_are_private()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (teamId, _, _) = await PairAsync(cls);
        var team = await Api.OkAsync(Api.GetAsync(cls.Lecturer, $"/api/teams/{teamId}"));
        var other = await cls.CreateStudentAsync();

        var sameName = await Api.PostAsync(other.Client, $"/api/classes/{cls.ClassId}/teams", new { teamName = Api.Text(team, "teamName") });
        var peek = await Api.GetAsync(other.Client, $"/api/teams/{teamId}");
        var missing = await Api.GetAsync(other.Client, $"/api/teams/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Conflict, sameName.Status);
        Assert.Equal(HttpStatusCode.Forbidden, peek.Status);
        Assert.Equal(HttpStatusCode.NotFound, missing.Status);
    }

    [Fact]
    public async Task Leader_sees_who_can_still_be_invited()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (_, leader, member) = await PairAsync(cls);
        var free = await cls.CreateStudentAsync();

        var candidates = await Api.OkAsync(Api.GetAsync(leader.Client, $"/api/classes/{cls.ClassId}/team-candidates"));
        var byMember = await Api.GetAsync(member.Client, $"/api/classes/{cls.ClassId}/team-candidates");

        Assert.Contains(free.StudentCode, candidates.ToString());
        Assert.DoesNotContain(member.StudentCode, candidates.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, byMember.Status);
    }

    // ---- Deadline job (TeamFormationWorker is off in tests) ----

    private Task SetDeadlineAsync(Guid classId, DateTime deadline) => TestDb.ReadAsync(_factory, db =>
        db.Classes.Where(c => c.ClassId == classId).ExecuteUpdateAsync(s => s.SetProperty(c => c.TeamFormationDeadline, deadline)));

    private async Task RunDeadlineJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ITeamFormationDeadlineService>().RunAsync();
    }

    private Task<List<string>> TitlesAsync(Guid userId) => TestDb.ReadAsync(_factory, db =>
        db.Notifications.Where(n => n.UserId == userId).Select(n => n.Title).ToListAsync());

    [Fact]
    public async Task Students_without_a_team_are_reminded_once_the_day_before()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var (_, leader, _) = await PairAsync(cls);
        var alone = await cls.CreateStudentAsync();
        await SetDeadlineAsync(cls.ClassId, DateTime.UtcNow.AddHours(12));

        await RunDeadlineJobAsync();
        await RunDeadlineJobAsync();

        Assert.Single(await TitlesAsync(alone.UserId), t => t.Contains("bạn chưa có nhóm"));
        Assert.DoesNotContain(await TitlesAsync(leader.UserId), t => t.Contains("bạn chưa có nhóm"));
    }

    [Fact]
    public async Task After_the_deadline_invitations_close_and_the_lecturer_is_told()
    {
        var world = await _factory.WorldAsync();
        var cls = await world.CreateClassAsync();
        var leader = await cls.CreateStudentAsync();
        var invited = await cls.CreateStudentAsync();
        var teamId = await cls.CreateTeamAsync(leader);
        await Api.OkAsync(InviteAsync(leader, teamId, invited));
        await SetDeadlineAsync(cls.ClassId, DateTime.UtcNow.AddHours(-2));
        var lecturerId = Api.Id(await Api.OkAsync(Api.GetAsync(cls.Lecturer, "/api/auth/me")), "userId");

        await RunDeadlineJobAsync();

        var pending = await Api.OkAsync(Api.GetAsync(invited.Client, "/api/team-invitations/me"));
        Assert.Equal(0, pending.GetArrayLength());
        Assert.Contains(await TitlesAsync(lecturerId), t => t.Contains("hết hạn chọn nhóm"));
    }
}
