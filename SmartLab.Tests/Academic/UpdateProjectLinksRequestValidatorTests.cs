using SmartLab.BLL.DTOs.Academic;
using SmartLab.BLL.Validators.Academic;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Academic;

public class UpdateProjectLinksRequestValidatorTests
{
    [Fact]
    public void All_links_are_optional()
    {
        ValidationAssert.IsValid(new UpdateProjectLinksRequestValidator().Validate(new UpdateProjectLinksRequest()));
    }

    [Fact]
    public void Accepts_web_addresses()
    {
        var request = new UpdateProjectLinksRequest
        {
            GithubUrl = "https://github.com/nhom1/smart-home",
            SlideUrl = "https://docs.google.com/presentation/d/abc",
            DemoVideoUrl = "https://youtu.be/abc",
        };

        ValidationAssert.IsValid(new UpdateProjectLinksRequestValidator().Validate(request));
    }

    [Theory]
    [InlineData("github.com/nhom1")]
    [InlineData("ftp://github.com/nhom1")]
    [InlineData("không phải link")]
    public void Rejects_other_addresses(string url)
    {
        var result = new UpdateProjectLinksRequestValidator().Validate(new UpdateProjectLinksRequest { GithubUrl = url });

        ValidationAssert.HasMessage(result, "Link GitHub phải là địa chỉ http/https");
    }

    [Fact]
    public void Checks_slide_and_video_too()
    {
        var request = new UpdateProjectLinksRequest { SlideUrl = "slide.pptx", DemoVideoUrl = "video.mp4" };

        var result = new UpdateProjectLinksRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Link slide phải là địa chỉ http/https");
        ValidationAssert.HasMessage(result, "Link video demo phải là địa chỉ http/https");
    }
}
