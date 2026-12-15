using FluentValidation;
using SmartLab.BLL.Constants;
using SmartLab.BLL.DTOs.Inventory;

namespace SmartLab.BLL.Validators.Inventory;

public class StartInventoryAuditRequestValidator : AbstractValidator<StartInventoryAuditRequest>
{
    public const int NoteMaxLength = 1000;

    public StartInventoryAuditRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => (x.RoomId.HasValue && x.RoomId.Value != Guid.Empty) || (x.CabinetId.HasValue && x.CabinetId.Value != Guid.Empty))
            .WithMessage("Vui lòng chọn phòng lab hoặc tủ để kiểm kê");

        RuleFor(x => x.TrackingType)
            .Must(t => string.IsNullOrWhiteSpace(t) || ComponentTrackingTypes.Normalize(t) != null)
            .WithMessage("Nhóm thiết bị kiểm kê không hợp lệ");

        RuleFor(x => x.Note)
            .MaximumLength(NoteMaxLength).WithMessage($"Ghi chú tối đa {NoteMaxLength} ký tự");
    }
}
