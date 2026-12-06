using SmartLab.BLL.Services.Borrowing;

namespace SmartLab.Tests.Borrowing;

/// <summary>Due dates are stored as the UTC start of a Vietnam day (UTC+7).</summary>
public class VietnamDayTests
{
    private static readonly DateTime StartOf28Oct = new(2026, 10, 27, 17, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Plain_date_is_that_day()
    {
        var result = VietnamDay.StartUtc(new DateTime(2026, 10, 28));

        Assert.Equal(StartOf28Oct, result);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }

    [Fact]
    public void Utc_time_after_17h_is_the_next_vietnam_day()
    {
        var result = VietnamDay.StartUtc(new DateTime(2026, 10, 27, 18, 0, 0, DateTimeKind.Utc));

        Assert.Equal(StartOf28Oct, result);
    }

    [Fact]
    public void Utc_time_before_17h_is_the_same_vietnam_day()
    {
        var result = VietnamDay.StartUtc(new DateTime(2026, 10, 27, 16, 59, 0, DateTimeKind.Utc));

        Assert.Equal(StartOf28Oct.AddDays(-1), result);
    }

    [Fact]
    public void Text_shows_the_vietnam_date()
    {
        Assert.Equal("28/10/2026", VietnamDay.Text(StartOf28Oct));
    }
}
