using SmartLab.BLL.DTOs.Borrowing;
using SmartLab.BLL.Validators.Borrowing;

namespace SmartLab.Tests.Borrowing;

public class RejectReturnSlipRequestValidatorTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Requires_reason(string reason)
    {
        var result = new RejectReturnSlipRequestValidator().Validate(new RejectReturnSlipRequest { Reason = reason });

        Assert.Equal("Lý do từ chối là bắt buộc", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Accepts_reason()
    {
        var result = new RejectReturnSlipRequestValidator().Validate(new RejectReturnSlipRequest { Reason = "Lab nghỉ tuần này" });

        Assert.True(result.IsValid);
    }
}
