using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.Validators.Identity;

namespace SmartLab.Tests.Identity;

public class UpdateProfileRequestValidatorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0901234567")]
    [InlineData("+84901234567")]
    [InlineData("12345678")]
    public void Accepts_empty_or_valid_phone(string? phone)
    {
        var request = new UpdateProfileRequest { FullName = "Nguyễn Văn A", PhoneNumber = phone };

        var result = new UpdateProfileRequestValidator().Validate(request);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("abc123")]
    [InlineData("1234567")]
    [InlineData("123456789012345")]
    [InlineData("090 123 4567")]
    [InlineData("84+901234567")]
    public void Rejects_invalid_phone(string phone)
    {
        var request = new UpdateProfileRequest { FullName = "Nguyễn Văn A", PhoneNumber = phone };

        var result = new UpdateProfileRequestValidator().Validate(request);

        Assert.Equal("Số điện thoại không hợp lệ", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Phone_at_most_15_characters()
    {
        var request = new UpdateProfileRequest { FullName = "Nguyễn Văn A", PhoneNumber = "1234567890123456" };

        var result = new UpdateProfileRequestValidator().Validate(request);

        Assert.Equal("Số điện thoại tối đa 15 ký tự", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Requires_full_name()
    {
        var request = new UpdateProfileRequest { FullName = "" };

        var result = new UpdateProfileRequestValidator().Validate(request);

        Assert.Equal("Họ tên là bắt buộc", Assert.Single(result.Errors).ErrorMessage);
    }

    [Fact]
    public void Avatar_url_must_be_http()
    {
        var request = new UpdateProfileRequest { FullName = "Nguyễn Văn A", AvatarUrl = "ftp://anh.jpg" };

        var result = new UpdateProfileRequestValidator().Validate(request);

        Assert.Equal("Avatar URL không hợp lệ", Assert.Single(result.Errors).ErrorMessage);
    }
}
