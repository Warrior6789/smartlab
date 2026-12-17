using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.Validators.Identity;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Identity;

public class LoginRequestValidatorTests
{
    [Fact]
    public void Requires_identifier_and_password()
    {
        var result = new LoginRequestValidator().Validate(new LoginRequest());

        ValidationAssert.HasMessage(result, "Email hoặc username là bắt buộc");
        ValidationAssert.HasMessage(result, "Mật khẩu là bắt buộc");
    }

    [Theory]
    [InlineData("sv01@fpt.edu.vn")]
    [InlineData("sv01")]
    public void Accepts_email_or_username(string identifier)
    {
        var result = new LoginRequestValidator().Validate(new LoginRequest { Identifier = identifier, Password = "x" });

        ValidationAssert.IsValid(result);
    }
}
