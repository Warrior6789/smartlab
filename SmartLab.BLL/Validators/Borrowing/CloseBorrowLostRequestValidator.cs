using FluentValidation;
using SmartLab.BLL.DTOs.Borrowing;

namespace SmartLab.BLL.Validators.Borrowing;

public class CloseBorrowLostRequestValidator : AbstractValidator<CloseBorrowLostRequest>
{
    public CloseBorrowLostRequestValidator()
    {
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Lý do chốt mất không được để trống")
            .MaximumLength(500).WithMessage("Lý do chốt mất không được vượt quá 500 ký tự");
    }
}
