using FluentValidation;

using SmartLab.BLL.Common;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.IssueReports;

namespace SmartLab.BLL.Validators.IssueReports;

public class CreateIssueReportRequestValidator : AbstractValidator<CreateIssueReportRequest>
{
    private const long MaxImageBytes = 5 * 1024 * 1024;

    public CreateIssueReportRequestValidator()
    {
        RuleLevelCascadeMode = CascadeMode.Stop;

        RuleFor(x => x.ComponentItemId)
            .Must((request, componentItemId) => componentItemId.HasValue || !string.IsNullOrWhiteSpace(request.ItemCode))
            .WithMessage("Phải cung cấp ComponentItemId hoặc ItemCode");

        RuleFor(x => x.ComponentItemId)
            .NotEqual(Guid.Empty)
            .When(x => x.ComponentItemId.HasValue)
            .WithMessage("ComponentItemId không hợp lệ");

        RuleFor(x => x.ItemCode)
            .Must(itemCode => string.IsNullOrWhiteSpace(itemCode) || itemCode.Trim().Length <= 60)
            .WithMessage("ItemCode không được vượt quá 60 ký tự");

        RuleFor(x => x.IssueType)
            .NotEmpty().WithMessage("Loại sự cố là bắt buộc")
            .Must(issueType => IssueTypes.Normalize(issueType) is not null)
            .WithMessage("Loại sự cố phải là Damaged, Burnt hoặc Lost");

        RuleFor(x => x.Description)
            .Must(description => !string.IsNullOrWhiteSpace(description))
            .WithMessage("Mô tả sự cố là bắt buộc")
            .Must(description => description.Trim().Length <= 1000)
            .WithMessage("Mô tả sự cố không được vượt quá 1000 ký tự");

        RuleFor(x => x.Image)
            .NotNull()
            .When(x => IssueTypes.Normalize(x.IssueType) is IssueTypes.Damaged or IssueTypes.Burnt)
            .WithMessage("Phải chụp ảnh thiết bị hư hỏng hoặc cháy");

        RuleFor(x => x.Replace)
            .Equal(false)
            .When(x => IssueTypes.Normalize(x.IssueType) == IssueTypes.Lost)
            .WithMessage("Thiết bị bị mất thì không đổi thiết bị khác");

        When(x => x.Image is not null, () =>
        {
            RuleFor(x => x.Image)
                .Must(image => image!.Length > 0)
                .WithMessage("Ảnh minh chứng không được rỗng")
                .Must(image => image!.Length <= MaxImageBytes)
                .WithMessage("Ảnh minh chứng không được vượt quá 5 MB")
                .Must(image => ImageFiles.HasAllowedExtension(image!.FileName))
                .WithMessage($"Ảnh minh chứng phải có định dạng {ImageFiles.AllowedLabel}")
                .Must(image => ImageFiles.HasAllowedContentType(image!))
                .WithMessage("Định dạng tệp ảnh minh chứng không hợp lệ")
                .Must(image => ImageFiles.HasMatchingSignature(image!))
                .WithMessage("Nội dung ảnh minh chứng không khớp định dạng tệp");
        });
    }
}
