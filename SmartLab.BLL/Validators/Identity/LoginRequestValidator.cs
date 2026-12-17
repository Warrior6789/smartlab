using FluentValidation;
using SmartLab.BLL.DTOs.Identity;

namespace SmartLab.BLL.Validators.Identity;

public class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Identifier)
            .NotEmpty().WithMessage("Email hoặc username là bắt buộc")
            .MaximumLength(255).WithMessage("Email hoặc username tối đa 255 ký tự");
        RuleFor(x => x.Password)
            .NotEmpty().WithMessage("Mật khẩu là bắt buộc")
            .MaximumLength(128).WithMessage("Mật khẩu tối đa 128 ký tự");
    }
}
