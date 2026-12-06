using SmartLab.BLL.Constants;

namespace SmartLab.Tests.Common;

public class StatusLookupTests
{
    private static readonly string[] All = { "Available", "Borrowed", "Retired" };

    [Theory]
    [InlineData("available", "Available")]
    [InlineData(" BORROWED ", "Borrowed")]
    [InlineData("Retired", "Retired")]
    public void Finds_status_ignoring_case_and_spaces(string text, string expected)
    {
        Assert.Equal(expected, StatusLookup.Find(All, text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("Lost")]
    public void Unknown_or_empty_gives_null(string? text)
    {
        Assert.Null(StatusLookup.Find(All, text));
    }
}
