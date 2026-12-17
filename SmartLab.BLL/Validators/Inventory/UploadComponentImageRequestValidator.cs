using FluentValidation;
using SmartLab.BLL.Common;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Inventory;

namespace SmartLab.BLL.Validators.Inventory;

/// <summary>One image: JPG/PNG/WEBP/HEIC, not empty, at most 5 MB. All file errors are reported under "file".</summary>
public class UploadComponentImageRequestValidator : AbstractValidator<UploadComponentImageRequest>
{
    public const long MaxFileBytes = 5 * 1024 * 1024;

    public UploadComponentImageRequestValidator()
    {
        RuleFor(x => x.File)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Chưa chọn file ảnh")
            .Must(f => f.Length > 0).WithMessage("File ảnh rỗng")
            .Must(f => f.Length <= MaxFileBytes).WithMessage("Ảnh tối đa 5 MB")
            .Must(f => ImageFiles.HasAllowedExtension(f.FileName) && ImageFiles.HasAllowedContentType(f))
            .WithMessage($"Chỉ nhận ảnh {ImageFiles.AllowedLabel}")
            .Must(ImageFiles.HasMatchingSignature).WithMessage($"Nội dung file không phải ảnh {ImageFiles.AllowedLabel} hợp lệ");

        RuleFor(x => x.ImageType)
            .Must(t => ComponentImageTypes.All.Contains(t))
            .WithMessage($"Loại ảnh phải là một trong: {string.Join(", ", ComponentImageTypes.All)}");
    }
}
