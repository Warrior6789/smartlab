using SmartLab.BLL.DTOs.Borrowing;
using SmartLab.BLL.Validators.Borrowing;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Borrowing;

public class CreateReturnSlipRequestValidatorTests
{
    [Fact]
    public void Accepts_one_line()
    {
        var request = new CreateReturnSlipRequest { Lines = { new ReturnSlipLineRequest { BorrowItemId = Guid.NewGuid() } } };

        ValidationAssert.IsValid(new CreateReturnSlipRequestValidator().Validate(request));
    }

    [Fact]
    public void Requires_a_line()
    {
        var result = new CreateReturnSlipRequestValidator().Validate(new CreateReturnSlipRequest());

        ValidationAssert.HasMessage(result, "Phải chọn ít nhất 1 món để trả");
    }

    [Fact]
    public void Same_line_twice_is_refused()
    {
        var itemId = Guid.NewGuid();
        var request = new CreateReturnSlipRequest
        {
            Lines = { new ReturnSlipLineRequest { BorrowItemId = itemId }, new ReturnSlipLineRequest { BorrowItemId = itemId } },
        };

        var result = new CreateReturnSlipRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Mỗi món chỉ được xuất hiện 1 lần");
    }

    [Fact]
    public void Negative_quantity_is_refused()
    {
        var request = new CreateReturnSlipRequest
        {
            Lines = { new ReturnSlipLineRequest { BorrowItemId = Guid.NewGuid(), Quantity = -1 } },
        };

        var result = new CreateReturnSlipRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Số lượng trả không được âm");
    }

    [Fact]
    public void Note_at_most_500_characters()
    {
        var request = new CreateReturnSlipRequest
        {
            Note = new string('a', 501),
            Lines = { new ReturnSlipLineRequest { BorrowItemId = Guid.NewGuid() } },
        };

        var result = new CreateReturnSlipRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Ghi chú tối đa 500 ký tự");
    }
}
