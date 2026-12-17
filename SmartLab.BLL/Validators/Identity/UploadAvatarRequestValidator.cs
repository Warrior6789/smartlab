using FluentValidation;
using SmartLab.BLL.Common;
using SmartLab.BLL.DTOs.Identity;
using SmartLab.BLL.Validators.Inventory;

namespace SmartLab.BLL.Validators.Identity;

/// <summary>One image: JPG/PNG/WEBP/HEIC, not empty, at most 5 MB. All file errors are reported under "file".</summary>
public class UploadAvatarRequestValidator : AbstractValidator<UploadAvatarRequest>
{
    public UploadAvatarRequestValidator()
    {
        RuleFor(x => x.File)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Chưa chọn file ảnh")
            .Must(f => f.Length > 0).WithMessage("File ảnh rỗng")
            .Must(f => f.Length <= UploadComponentImageRequestValidator.MaxFileBytes).WithMessage("Ảnh tối đa 5 MB")
            .Must(f => ImageFiles.HasAllowedExtension(f.FileName) && ImageFiles.HasAllowedContentType(f))
            .WithMessage($"Chỉ nhận ảnh {ImageFiles.AllowedLabel}");
    }
}
