using FluentValidation;
using Microsoft.AspNetCore.Http;
using SmartLab.BLL.DTOs.Academic;

namespace SmartLab.BLL.Validators.Academic;

public class UploadProjectReportRequestValidator : AbstractValidator<UploadProjectReportRequest>
{
    public const long MaxFileBytes = 10 * 1024 * 1024;

    public UploadProjectReportRequestValidator()
    {
        RuleFor(x => x.File)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Chưa chọn tệp báo cáo")
            .Must(f => f.Length > 0).WithMessage("Tệp báo cáo rỗng")
            .Must(f => f.Length <= MaxFileBytes).WithMessage("Báo cáo tối đa 10 MB")
            .Must(f => Path.GetExtension(f.FileName).ToLowerInvariant() == ".pdf")
            .WithMessage("Báo cáo phải là tệp PDF")
            .Must(HasPdfSignature).WithMessage("Tệp không phải PDF hợp lệ");
    }

    /// <summary>Every PDF starts with "%PDF-"; catches renamed files before they reach the storage service.</summary>
    private static bool HasPdfSignature(IFormFile file)
    {
        var signature = "%PDF-"u8.ToArray();
        var header = new byte[signature.Length];

        using var stream = file.OpenReadStream();
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);

        return read == header.Length && header.SequenceEqual(signature);
    }
}
