using SmartLab.BLL.DTOs.Academic;
using SmartLab.BLL.Validators.Academic;

namespace SmartLab.Tests.Academic;

public class RejectProjectRequestValidatorTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Requires_reason(string reason)
    {
        var result = new RejectProjectRequestValidator().Validate(new RejectProjectRequest { Reason = reason });

        Assert.Equal("Phải ghi lý do từ chối", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Reason_at_most_255_characters()
    {
        var result = new RejectProjectRequestValidator().Validate(new RejectProjectRequest { Reason = new string('a', 256) });

        Assert.Equal("Lý do tối đa 255 ký tự", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Accepts_reason()
    {
        var result = new RejectProjectRequestValidator().Validate(new RejectProjectRequest { Reason = "Đề tài trùng nhóm 2" });

        Assert.True(result.IsValid);
    }
}
