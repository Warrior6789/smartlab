using SmartLab.BLL.DTOs.ClassSetupDTO;
using SmartLab.BLL.Validators.ClassSetup;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.ClassSetup;

public class CreateClassRequestValidatorTests
{
    private static CreateClassRequest Valid(int? maxStudents) => new()
    {
        ClassCode = "SE1801",
        CourseId = Guid.NewGuid(),
        SemesterId = Guid.NewGuid(),
        MaxStudents = maxStudents,
    };

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(30)]
    [InlineData(200)]
    public void Accepts_class_size(int? maxStudents)
    {
        ValidationAssert.IsValid(new CreateClassRequestValidator().Validate(Valid(maxStudents)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(201)]
    public void Rejects_class_size_out_of_range(int maxStudents)
    {
        var result = new CreateClassRequestValidator().Validate(Valid(maxStudents));

        ValidationAssert.HasMessage(result, "Sĩ số phải từ 1 đến 200.");
    }

    [Fact]
    public void Requires_course_and_semester()
    {
        var request = Valid(30);
        request.CourseId = Guid.Empty;
        request.SemesterId = Guid.Empty;

        var result = new CreateClassRequestValidator().Validate(request);

        Assert.Contains(result.Errors, e => e.PropertyName == "CourseId");
        Assert.Contains(result.Errors, e => e.PropertyName == "SemesterId");
    }
}
