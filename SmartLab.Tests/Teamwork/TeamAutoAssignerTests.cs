using SmartLab.BLL.Services.Teamwork;

namespace SmartLab.Tests.Teamwork;

/// <summary>Auto split after the team deadline: fill teams to the minimum, then as few teams as possible, merge small teams whole.</summary>
public class TeamAutoAssignerTests
{
    private static List<Guid> Students(int count) => Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();

    private static TeamAutoAssigner.TeamSlot Team(string name, int count, bool canMerge = true)
        => new(Guid.NewGuid(), name, count, canMerge);

    [Fact]
    public void Thirty_students_three_to_five_make_six_full_teams()
    {
        var plan = TeamAutoAssigner.Build(Array.Empty<TeamAutoAssigner.TeamSlot>(), Students(30), 3, 5);

        Assert.Equal(6, plan.NewTeams.Count);
        Assert.All(plan.NewTeams, t => Assert.Equal(5, t.Count));
        Assert.Empty(plan.Unplaced);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void Students_that_do_not_fit_are_left_to_the_lecturer()
    {
        var plan = TeamAutoAssigner.Build(Array.Empty<TeamAutoAssigner.TeamSlot>(), Students(10), 4, 4);

        Assert.Equal(new[] { 4, 4 }, plan.NewTeams.Select(t => t.Count));
        Assert.Equal(2, plan.Unplaced.Count);
        Assert.Contains("Còn 2 sinh viên chưa có nhóm", Assert.Single(plan.Warnings));
    }

    [Fact]
    public void Every_student_is_placed_once()
    {
        var students = Students(23);
        var teams = new[] { Team("Nhóm 1", 2), Team("Nhóm 2", 4) };

        var plan = TeamAutoAssigner.Build(teams, students, 3, 5);

        var placed = plan.ToExistingTeams.Values.SelectMany(s => s)
            .Concat(plan.NewTeams.SelectMany(s => s))
            .Concat(plan.Unplaced)
            .ToList();
        Assert.Equal(students.Count, placed.Count);
        Assert.Equal(students.OrderBy(s => s), placed.OrderBy(s => s));
    }

    [Fact]
    public void Team_below_minimum_is_filled_first()
    {
        var team = Team("Nhóm 1", 2);
        var student = Students(1);

        var plan = TeamAutoAssigner.Build(new[] { team }, student, 3, 4);

        Assert.Equal(student, plan.ToExistingTeams[team.TeamId]);
        Assert.Empty(plan.NewTeams);
    }

    [Fact]
    public void Small_teams_are_merged_whole()
    {
        var first = Team("Nhóm 1", 1);
        var second = Team("Nhóm 2", 1);

        var plan = TeamAutoAssigner.Build(new[] { first, second }, Array.Empty<Guid>(), 2, 4);

        var merge = Assert.Single(plan.Merges);
        Assert.NotEqual(merge.Key, merge.Value);
    }

    [Fact]
    public void Team_with_a_project_is_never_dissolved()
    {
        var withProject = Team("Nhóm có đề tài", 1, canMerge: false);
        var other = Team("Nhóm 2", 1);

        var plan = TeamAutoAssigner.Build(new[] { withProject, other }, Array.Empty<Guid>(), 3, 4);

        Assert.False(plan.Merges.ContainsKey(withProject.TeamId));
        Assert.Contains(plan.Warnings, w => w.Contains("Nhóm có đề tài") && w.Contains("đã có đề tài nên không gộp"));
    }

    [Fact]
    public void No_team_goes_over_the_maximum()
    {
        var teams = new[] { Team("Nhóm 1", 4), Team("Nhóm 2", 3), Team("Nhóm 3", 1) };

        var plan = TeamAutoAssigner.Build(teams, Students(9), 3, 5);

        foreach (var team in teams.Where(t => !plan.Merges.ContainsKey(t.TeamId)))
        {
            var added = plan.ToExistingTeams.GetValueOrDefault(team.TeamId)?.Count ?? 0;
            var mergedIn = teams.Where(t => plan.Merges.GetValueOrDefault(t.TeamId) == team.TeamId).Sum(t => t.Count);
            Assert.True(team.Count + added + mergedIn <= 5, $"{team.TeamName} vượt 5 người");
        }

        Assert.All(plan.NewTeams, t => Assert.InRange(t.Count, 3, 5));
    }
}
