using FluentValidation;
using SmartLab.BLL.DTOs.Inventory;

namespace SmartLab.BLL.Validators.Inventory;

public class CreateStockDisposalRequestValidator : AbstractValidator<CreateStockDisposalRequest>
{
    public CreateStockDisposalRequestValidator()
    {
        RuleFor(x => x.RoomId).NotEmpty().WithMessage("Vui lòng chọn phòng lab");
        RuleFor(x => x.Reason)
            .NotEmpty().WithMessage("Lý do xuất hủy không được để trống")
            .MaximumLength(500).WithMessage("Lý do tối đa 500 ký tự");
        RuleFor(x => x.Items)
            .NotEmpty().WithMessage("Phiếu xuất hủy phải có ít nhất một dòng linh kiện");
        RuleForEach(x => x.Items).ChildRules(item =>
        {
            item.RuleFor(i => i.ComponentId).NotEmpty().WithMessage("Thiếu linh kiện");
            item.RuleFor(i => i.CabinetId).NotEmpty().WithMessage("Thiếu tủ lưu trữ");
            item.RuleFor(i => i.Quantity).GreaterThan(0).WithMessage("Số lượng xuất hủy phải lớn hơn 0");
        });
    }
}
