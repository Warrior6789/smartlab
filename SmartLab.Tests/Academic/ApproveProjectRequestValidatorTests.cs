using SmartLab.BLL.DTOs.Academic;
using SmartLab.BLL.Validators.Academic;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Academic;

/// <summary>Lecturer approval: lowering a quantity needs a comment for the team; 0 drops the component.</summary>
public class ApproveProjectRequestValidatorTests
{
    private static ApproveQuantityAdjustmentRequest Adjust(int? quantity) => new() { ComponentId = Guid.NewGuid(), Quantity = quantity };

    [Fact]
    public void Approve_as_requested_needs_no_comment()
    {
        var result = new ApproveProjectRequestValidator().Validate(new ApproveProjectRequest());

        ValidationAssert.IsValid(result);
    }

    [Fact]
    public void Lowering_without_comment_is_refused()
    {
        var request = new ApproveProjectRequest { Adjustments = { Adjust(2) } };

        var result = new ApproveProjectRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Điều chỉnh số lượng thì phải ghi lý do cho nhóm");
    }

    [Fact]
    public void Lowering_with_comment_is_accepted()
    {
        var request = new ApproveProjectRequest { Comment = "Lab chỉ còn 2 cái", Adjustments = { Adjust(2) } };

        var result = new ApproveProjectRequestValidator().Validate(request);

        ValidationAssert.IsValid(result);
    }

    [Fact]
    public void Zero_drops_the_component()
    {
        var request = new ApproveProjectRequest { Comment = "Không cần linh kiện này", Adjustments = { Adjust(0) } };

        var result = new ApproveProjectRequestValidator().Validate(request);

        ValidationAssert.IsValid(result);
    }

    [Fact]
    public void Negative_quantity_is_refused()
    {
        var request = new ApproveProjectRequest { Comment = "Giảm", Adjustments = { Adjust(-1) } };

        var result = new ApproveProjectRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Số lượng duyệt không được âm");
    }

    [Fact]
    public void Quantity_is_required()
    {
        var request = new ApproveProjectRequest { Comment = "Giảm", Adjustments = { Adjust(null) } };

        var result = new ApproveProjectRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Số lượng duyệt là bắt buộc");
    }

    [Fact]
    public void Same_component_twice_is_refused()
    {
        var componentId = Guid.NewGuid();
        var request = new ApproveProjectRequest
        {
            Comment = "Giảm",
            Adjustments =
            {
                new ApproveQuantityAdjustmentRequest { ComponentId = componentId, Quantity = 1 },
                new ApproveQuantityAdjustmentRequest { ComponentId = componentId, Quantity = 2 },
            },
        };

        var result = new ApproveProjectRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Một linh kiện chỉ được điều chỉnh 1 lần");
    }

    [Fact]
    public void Comment_at_most_255_characters()
    {
        var request = new ApproveProjectRequest { Comment = new string('a', 256) };

        var result = new ApproveProjectRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Nhận xét tối đa 255 ký tự");
    }
}
