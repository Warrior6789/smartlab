using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.Validators.Identity;

namespace SmartLab.Tests.Identity;

public class ChangePasswordRequestValidatorTests
{
    [Fact]
    public void Accepts_new_password_that_follows_the_rules()
    {
        var request = new ChangePasswordRequest { CurrentPassword = "Cu123456", NewPassword = "Moi123456" };

        var result = new ChangePasswordRequestValidator().Validate(request);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void New_password_must_differ_from_current()
    {
        var request = new ChangePasswordRequest { CurrentPassword = "Matkhau123", NewPassword = "Matkhau123" };

        var result = new ChangePasswordRequestValidator().Validate(request);

        Assert.Equal("Mật khẩu mới phải khác mật khẩu hiện tại", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Requires_current_password()
    {
        var request = new ChangePasswordRequest { CurrentPassword = "", NewPassword = "Matkhau123" };

        var result = new ChangePasswordRequestValidator().Validate(request);

        Assert.Equal("Mật khẩu hiện tại là bắt buộc", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void New_password_needs_a_digit()
    {
        var request = new ChangePasswordRequest { CurrentPassword = "Matkhau123", NewPassword = "Matkhaumoi" };

        var result = new ChangePasswordRequestValidator().Validate(request);

        Assert.Equal("Mật khẩu phải có ít nhất 1 chữ số", Assert.Single(result.Errors).ErrorMessage);
    }
}
