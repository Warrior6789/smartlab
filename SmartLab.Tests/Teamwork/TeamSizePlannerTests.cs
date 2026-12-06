using SmartLab.BLL.Services.Teamwork;

namespace SmartLab.Tests.Teamwork;

public class TeamSizePlannerTests
{
    [Fact]
    public void Even_sizes_biggest_first()
    {
        Assert.Equal(new[] { 4, 4, 3, 3, 3 }, TeamSizePlanner.EvenSizes(17, 4));
    }

    [Fact]
    public void Even_sizes_when_it_divides()
    {
        Assert.Equal(new[] { 5, 5, 5, 5, 5, 5 }, TeamSizePlanner.EvenSizes(30, 5));
    }

    [Theory]
    [InlineData(17, 3, 4, true)]
    [InlineData(30, 3, 5, true)]
    [InlineData(10, 4, 4, false)]
    [InlineData(5, 3, 4, false)]
    public void Can_split(int students, int min, int max, bool expected)
    {
        Assert.Equal(expected, TeamSizePlanner.CanSplit(students, min, max));
    }

    [Theory]
    [InlineData(30, 4, 7)]
    [InlineData(30, 3, 10)]
    [InlineData(2, 4, 1)]
    public void Max_teams(int students, int min, int expected)
    {
        Assert.Equal(expected, TeamSizePlanner.MaxTeams(students, min));
    }
}
