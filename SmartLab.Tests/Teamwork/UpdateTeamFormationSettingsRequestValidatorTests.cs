using SmartLab.BLL.DTOs.Teamwork;
using SmartLab.BLL.Validators.Teamwork;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Teamwork;

public class UpdateTeamFormationSettingsRequestValidatorTests
{
    private static UpdateTeamFormationSettingsRequest Valid() => new()
    {
        MinTeamSize = 3,
        MaxTeamSize = 5,
        Deadline = DateTime.UtcNow.AddDays(7),
    };

    [Fact]
    public void Accepts_valid_settings()
    {
        ValidationAssert.IsValid(new UpdateTeamFormationSettingsRequestValidator().Validate(Valid()));
    }

    [Fact]
    public void Requires_deadline()
    {
        var request = Valid();
        request.Deadline = null;

        var result = new UpdateTeamFormationSettingsRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Hạn chót chọn nhóm là bắt buộc");
    }

    [Fact]
    public void Deadline_in_the_future()
    {
        var request = Valid();
        request.Deadline = DateTime.UtcNow.AddMinutes(-1);

        var result = new UpdateTeamFormationSettingsRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Hạn chót chia nhóm phải ở tương lai");
    }

    [Fact]
    public void Max_not_below_min()
    {
        var request = Valid();
        request.MinTeamSize = 5;
        request.MaxTeamSize = 4;

        var result = new UpdateTeamFormationSettingsRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Số thành viên tối đa phải lớn hơn hoặc bằng số tối thiểu");
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(3, 11)]
    public void Sizes_between_1_and_10(int min, int max)
    {
        var request = Valid();
        request.MinTeamSize = min;
        request.MaxTeamSize = max;

        var result = new UpdateTeamFormationSettingsRequestValidator().Validate(request);

        Assert.False(result.IsValid);
    }
}
