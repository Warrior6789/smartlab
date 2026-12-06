using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.External.Security;
using SmartLab.BLL.Validators.Identity;

namespace SmartLab.Tests.Common;

/// <summary>Passwords emailed to new accounts must pass the same rules a user has to follow.</summary>
public class PasswordGeneratorTests
{
    [Fact]
    public void Generated_password_follows_the_password_rules()
    {
        var validator = new ResetPasswordRequestValidator();
        for (var i = 0; i < 200; i++)
        {
            var password = PasswordGenerator.Generate();
            var request = new ResetPasswordRequest { Email = "sv01@fpt.edu.vn", Code = "123456", NewPassword = password };

            Assert.Equal(PasswordGenerator.Length, password.Length);
            Assert.True(validator.Validate(request).IsValid, password);
        }
    }

    [Fact]
    public void Passwords_differ()
    {
        Assert.NotEqual(PasswordGenerator.Generate(), PasswordGenerator.Generate());
    }
}
