using FluentValidation;
using SmartLab.BLL.DTOs.Inventory;

namespace SmartLab.BLL.Validators.Inventory;

public class ReviewStockDisposalRequestValidator : AbstractValidator<ReviewStockDisposalRequest>
{
    public ReviewStockDisposalRequestValidator()
    {
        RuleFor(x => x.Note)
            .MaximumLength(500).WithMessage("Ghi chú duyệt tối đa 500 ký tự");
    }
}
