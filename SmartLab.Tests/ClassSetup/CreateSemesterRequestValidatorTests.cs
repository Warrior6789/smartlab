using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.ClassSetupDTO;
using SmartLab.BLL.Validators.ClassSetup;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.ClassSetup;

public class CreateSemesterRequestValidatorTests
{
    private static readonly DateOnly Start = new(2027, 1, 5);

    [Fact]
    public void Accepts_semester_of_184_days()
    {
        var request = new CreateSemesterRequest { SemesterCode = "SP27", StartDate = Start, EndDate = Start.AddDays(184) };

        ValidationAssert.IsValid(new CreateSemesterRequestValidator().Validate(request));
    }

    [Fact]
    public void Rejects_semester_longer_than_six_months()
    {
        var request = new CreateSemesterRequest { StartDate = Start, EndDate = Start.AddDays(185) };

        var result = new CreateSemesterRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, SemesterRules.TooLongMessage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void End_must_be_after_start(int days)
    {
        var request = new CreateSemesterRequest { StartDate = Start, EndDate = Start.AddDays(days) };

        var result = new CreateSemesterRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Ngày kết thúc phải sau ngày bắt đầu.");
    }

    [Theory]
    [InlineData("HK 1")]
    [InlineData("Kỳ1")]
    [InlineData("SP/27")]
    public void Code_has_plain_letters_digits_and_dashes(string code)
    {
        var request = new CreateSemesterRequest { SemesterCode = code, StartDate = Start, EndDate = Start.AddDays(100) };

        var result = new CreateSemesterRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Mã kỳ học chỉ gồm chữ không dấu, số, gạch dưới và gạch ngang.");
    }

    [Fact]
    public void Code_is_optional()
    {
        var request = new CreateSemesterRequest { StartDate = Start, EndDate = Start.AddDays(100) };

        ValidationAssert.IsValid(new CreateSemesterRequestValidator().Validate(request));
    }
}
