using SmartLab.BLL.Common;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Common;

public class ImageFilesTests
{
    [Theory]
    [InlineData("a.jpg", true)]
    [InlineData("a.JPEG", true)]
    [InlineData("a.png", true)]
    [InlineData("a.webp", true)]
    [InlineData("a.heic", true)]
    [InlineData("a.heif", true)]
    [InlineData("a.gif", false)]
    [InlineData("a.pdf", false)]
    [InlineData("a", false)]
    public void Allowed_extensions(string fileName, bool expected)
    {
        Assert.Equal(expected, ImageFiles.HasAllowedExtension(fileName));
    }

    [Fact]
    public void Signature_matches_each_type()
    {
        Assert.True(ImageFiles.HasMatchingSignature(TestFiles.Create("a.jpg", "image/jpeg", TestFiles.Jpeg())));
        Assert.True(ImageFiles.HasMatchingSignature(TestFiles.Create("a.png", "image/png", TestFiles.Png())));
        Assert.True(ImageFiles.HasMatchingSignature(TestFiles.Create("a.webp", "image/webp", TestFiles.Webp())));
        Assert.True(ImageFiles.HasMatchingSignature(TestFiles.Create("a.heic", "", TestFiles.Heic())));
    }

    [Fact]
    public void Renamed_file_fails_the_signature()
    {
        Assert.False(ImageFiles.HasMatchingSignature(TestFiles.Create("a.png", "image/png", TestFiles.Jpeg())));
        Assert.False(ImageFiles.HasMatchingSignature(TestFiles.Create("a.jpg", "image/jpeg", TestFiles.Pdf())));
        Assert.False(ImageFiles.HasMatchingSignature(TestFiles.Create("a.heic", "", TestFiles.Jpeg())));
    }

    [Fact]
    public void Heic_without_type_is_told_to_the_ai_as_heic()
    {
        Assert.Equal("image/heic", ImageFiles.MimeType(TestFiles.Create("a.HEIC", "application/octet-stream", TestFiles.Heic())));
        Assert.Equal("image/heif", ImageFiles.MimeType(TestFiles.Create("a.heif", "", TestFiles.Heic())));
        Assert.Equal("image/png", ImageFiles.MimeType(TestFiles.Create("a.png", "image/png", TestFiles.Png())));
    }
}
