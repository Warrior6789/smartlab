using FluentValidation;
using Microsoft.AspNetCore.Http;
using SmartLab.BLL.Common;
using SmartLab.BLL.DTOs.Inventory;

namespace SmartLab.BLL.Validators.Inventory;

public class UploadInvoiceRequestValidator : AbstractValidator<UploadInvoiceRequest>
{
    public const long MaxFileBytes = 10 * 1024 * 1024;

    public UploadInvoiceRequestValidator()
    {
        RuleFor(x => x.File)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Chưa chọn file hóa đơn")
            .Must(f => f.Length > 0).WithMessage("File hóa đơn rỗng")
            .Must(f => f.Length <= MaxFileBytes).WithMessage("Hóa đơn tối đa 10 MB")
            .Must(HasAllowedType)
            .WithMessage($"Hóa đơn phải là ảnh {ImageFiles.AllowedLabel}, hoặc file PDF")
            .Must(HasMatchingSignature).WithMessage("Nội dung file không khớp định dạng ảnh hoặc PDF");
    }

    /// <summary>A PDF is judged by its extension and first bytes, since some browsers send it as application/octet-stream.</summary>
    private static bool HasAllowedType(IFormFile file)
    {
        if (IsPdf(file))
            return true;

        return ImageFiles.HasAllowedExtension(file.FileName) && ImageFiles.HasAllowedContentType(file);
    }

    private static bool HasMatchingSignature(IFormFile file)
    {
        if (!IsPdf(file))
            return ImageFiles.HasMatchingSignature(file);

        var header = new byte[5];
        using var stream = file.OpenReadStream();
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        return read == header.Length && header.AsSpan().SequenceEqual("%PDF-"u8);
    }

    private static bool IsPdf(IFormFile file)
        => Path.GetExtension(file.FileName).ToLowerInvariant() == ".pdf";
}
