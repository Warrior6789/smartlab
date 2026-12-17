using FluentValidation.Results;

namespace SmartLab.Tests.Support;

public static class ValidationAssert
{
    public static void HasMessage(ValidationResult result, string message)
    {
        var messages = result.Errors.Select(e => e.ErrorMessage).ToList();
        Assert.True(messages.Contains(message), $"Expected \"{message}\", got: {string.Join(" | ", messages)}");
    }

    public static void IsValid(ValidationResult result)
    {
        var messages = result.Errors.Select(e => $"{e.PropertyName}: {e.ErrorMessage}");
        Assert.True(result.IsValid, string.Join(" | ", messages));
    }
}
