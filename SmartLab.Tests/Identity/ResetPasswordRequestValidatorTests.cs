using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.Validators.Identity;

namespace SmartLab.Tests.Identity;

public class ResetPasswordRequestValidatorTests
{
    private static ResetPasswordRequest Valid() => new()
    {
        Email = "sv01@fpt.edu.vn",
        Code = "123456",
        NewPassword = "Matkhau123",
    };

    [Fact]
    public void Accepts_valid_request()
    {
        var result = new ResetPasswordRequestValidator().Validate(Valid());

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("", "Mật khẩu là bắt buộc")]
    [InlineData("Abc1", "Mật khẩu tối thiểu 8 ký tự")]
    [InlineData("abcdefg1", "Mật khẩu phải có ít nhất 1 chữ hoa")]
    [InlineData("ABCDEFG1", "Mật khẩu phải có ít nhất 1 chữ thường")]
    [InlineData("Abcdefgh", "Mật khẩu phải có ít nhất 1 chữ số")]
    public void Password_rules(string password, string message)
    {
        var request = Valid();
        request.NewPassword = password;

        var result = new ResetPasswordRequestValidator().Validate(request);

        Assert.Equal(message, Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Password_at_most_72_characters()
    {
        var request = Valid();
        request.NewPassword = "Aa1" + new string('x', 70);

        var result = new ResetPasswordRequestValidator().Validate(request);

        Assert.Equal("Mật khẩu tối đa 72 ký tự", Assert.Single(result.Errors).ErrorMessage);
    }

    [Theory]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    [InlineData(" 123456")]
    public void Code_has_six_digits(string code)
    {
        var request = Valid();
        request.Code = code;

        var result = new ResetPasswordRequestValidator().Validate(request);

        Assert.Equal("Mã xác thực gồm 6 chữ số", Assert.Single(result.Errors).ErrorMessage);
    }
}
