using FluentValidation;
using SmartLab.BLL.Validators.Identity;

namespace SmartLab.Tests.Common;

/// <summary>An empty or half-filled request must give 400 errors, never crash the validator (a 500 for the user).</summary>
public class AllValidatorsTests
{
    public static IEnumerable<object[]> Validators()
        => typeof(LoginRequestValidator).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(IValidator).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null)
            .OrderBy(t => t.FullName)
            .Select(t => new object[] { t });

    [Fact]
    public void Finds_the_validators()
    {
        Assert.True(Validators().Count() >= 100);
    }

    [Theory]
    [MemberData(nameof(Validators))]
    public void Empty_request_does_not_crash(Type validatorType)
    {
        var validator = (IValidator)Activator.CreateInstance(validatorType)!;
        var requestType = validatorType.BaseType!.GetGenericArguments()[0];
        var request = Activator.CreateInstance(requestType)!;

        var context = new ValidationContext<object>(request);
        var exception = Record.Exception(() => validator.Validate(context));

        Assert.Null(exception);
    }
}
