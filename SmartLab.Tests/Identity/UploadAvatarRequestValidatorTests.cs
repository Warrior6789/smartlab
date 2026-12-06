using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.Validators.Identity;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Identity;

public class UploadAvatarRequestValidatorTests
{
    private static string? FirstError(UploadAvatarRequest request)
        => new UploadAvatarRequestValidator().Validate(request).Errors.FirstOrDefault()?.ErrorMessage;

    [Theory]
    [InlineData("anh.jpg", "image/jpeg")]
    [InlineData("anh.PNG", "image/png")]
    [InlineData("anh.webp", "image/webp")]
    [InlineData("IMG_0001.HEIC", "application/octet-stream")]
    [InlineData("IMG_0001.heic", "")]
    public void Accepts_allowed_images(string fileName, string contentType)
    {
        var request = new UploadAvatarRequest { File = TestFiles.Create(fileName, contentType, TestFiles.Jpeg()) };

        Assert.Null(FirstError(request));
    }

    [Fact]
    public void Requires_a_file()
    {
        Assert.Equal("Chưa chọn file ảnh", FirstError(new UploadAvatarRequest { File = null! }));
    }

    [Fact]
    public void Rejects_empty_file()
    {
        var request = new UploadAvatarRequest { File = TestFiles.Create("anh.jpg", "image/jpeg", Array.Empty<byte>()) };

        Assert.Equal("File ảnh rỗng", FirstError(request));
    }

    [Fact]
    public void Rejects_file_over_5_mb()
    {
        var file = TestFiles.Create("anh.jpg", "image/jpeg", TestFiles.Jpeg(), 5 * 1024 * 1024 + 1);

        Assert.Equal("Ảnh tối đa 5 MB", FirstError(new UploadAvatarRequest { File = file }));
    }

    [Theory]
    [InlineData("anh.gif", "image/gif")]
    [InlineData("anh.jpg", "application/pdf")]
    [InlineData("tai-lieu.pdf", "application/pdf")]
    public void Rejects_other_types(string fileName, string contentType)
    {
        var request = new UploadAvatarRequest { File = TestFiles.Create(fileName, contentType, TestFiles.Jpeg()) };

        Assert.Equal("Chỉ nhận ảnh JPG, PNG, WEBP hoặc HEIC", FirstError(request));
    }
}
