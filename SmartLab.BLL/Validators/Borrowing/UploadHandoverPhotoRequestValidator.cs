using FluentValidation;
using SmartLab.BLL.Common;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Borrowing;
using SmartLab.BLL.Validators.Inventory;

namespace SmartLab.BLL.Validators.Borrowing;

/// <summary>One image: JPG/PNG/WEBP/HEIC, not empty, at most 5 MB. All file errors are reported under "file".</summary>
public class UploadHandoverPhotoRequestValidator : AbstractValidator<UploadHandoverPhotoRequest>
{
    public UploadHandoverPhotoRequestValidator()
    {
        RuleFor(x => x.File)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Chưa chọn file ảnh")
            .Must(f => f.Length > 0).WithMessage("File ảnh rỗng")
            .Must(f => f.Length <= UploadComponentImageRequestValidator.MaxFileBytes).WithMessage("Ảnh tối đa 5 MB")
            .Must(f => ImageFiles.HasAllowedExtension(f.FileName) && ImageFiles.HasAllowedContentType(f))
            .WithMessage($"Chỉ nhận ảnh {ImageFiles.AllowedLabel}");

        RuleFor(x => x.PhotoType)
            .Must(t => HandoverPhotoTypes.All.Contains(t))
            .WithMessage($"Loại ảnh phải là một trong: {string.Join(", ", HandoverPhotoTypes.All)}");
    }
}
