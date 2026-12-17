using SmartLab.BLL.Common;

namespace SmartLab.Tests.Common;

public class VietnamDaysTests
{
    [Fact]
    public void Day_bounds_in_utc()
    {
        var day = new DateTime(2026, 12, 3);

        Assert.Equal(new DateTime(2026, 12, 2, 17, 0, 0, DateTimeKind.Utc), VietnamDays.StartUtc(day));
        Assert.Equal(new DateTime(2026, 12, 3, 17, 0, 0, DateTimeKind.Utc), VietnamDays.EndExclusiveUtc(day));
    }

    [Fact]
    public void Extreme_years_are_clamped()
    {
        Assert.Equal(new DateTime(2000, 1, 1), VietnamDays.Clamp(new DateTime(1990, 5, 5)));
        Assert.Equal(new DateTime(2100, 12, 31), VietnamDays.Clamp(DateTime.MaxValue));
    }
}
