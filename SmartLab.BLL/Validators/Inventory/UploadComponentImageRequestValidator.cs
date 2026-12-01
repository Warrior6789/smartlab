using FluentValidation;
using Microsoft.AspNetCore.Http;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Inventory;

namespace SmartLab.BLL.Validators.Inventory;

/// <summary>One image: JPG/PNG/WEBP, not empty, at most 5 MB. All file errors are reported under "file".</summary>
public class UploadComponentImageRequestValidator : AbstractValidator<UploadComponentImageRequest>
{
    public const long MaxFileBytes = 5 * 1024 * 1024;

    private static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".webp" };

    public UploadComponentImageRequestValidator()
    {
        RuleFor(x => x.File)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Chưa chọn file ảnh")
            .Must(f => f.Length > 0).WithMessage("File ảnh rỗng")
            .Must(f => f.Length <= MaxFileBytes).WithMessage("Ảnh tối đa 5 MB")
            .Must(f => AllowedExtensions.Contains(Path.GetExtension(f.FileName).ToLowerInvariant())
                       && f.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Chỉ nhận ảnh JPG, PNG hoặc WEBP")
            .Must(HasMatchingSignature).WithMessage("Nội dung file không phải ảnh JPG, PNG hoặc WEBP hợp lệ");

        RuleFor(x => x.ImageType)
            .Must(t => ComponentImageTypes.All.Contains(t))
            .WithMessage($"Loại ảnh phải là một trong: {string.Join(", ", ComponentImageTypes.All)}");
    }

    private static bool HasMatchingSignature(IFormFile file)
    {
        var header = new byte[12];
        using var stream = file.OpenReadStream();
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        var bytes = header.AsSpan(0, read);

        return Path.GetExtension(file.FileName).ToLowerInvariant() switch
        {
            ".png" => bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            ".webp" => read == header.Length && bytes.StartsWith("RIFF"u8) && bytes[8..].SequenceEqual("WEBP"u8),
            _ => bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }),
        };
    }
}
