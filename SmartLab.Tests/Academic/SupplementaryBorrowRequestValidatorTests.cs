using SmartLab.BLL.DTOs.Academic;
using SmartLab.BLL.Validators.Academic;
using SmartLab.Tests.Support;

namespace SmartLab.Tests.Academic;

public class SupplementaryBorrowRequestValidatorTests
{
    private static SupplementaryBorrowRequest Valid() => new()
    {
        Reason = "Cảm biến bị cháy, cần thêm",
        Components = { new ProjectComponentRequest { ComponentId = Guid.NewGuid(), Quantity = 2 } },
    };

    [Fact]
    public void Accepts_valid_request()
    {
        ValidationAssert.IsValid(new SupplementaryBorrowRequestValidator().Validate(Valid()));
    }

    [Fact]
    public void Requires_reason()
    {
        var request = Valid();
        request.Reason = "";

        var result = new SupplementaryBorrowRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Vui lòng nhập lý do mượn thêm");
    }

    [Fact]
    public void Requires_a_component()
    {
        var request = Valid();
        request.Components.Clear();

        var result = new SupplementaryBorrowRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Cần chọn ít nhất 1 linh kiện");
    }

    [Fact]
    public void Same_component_twice_is_refused()
    {
        var request = Valid();
        request.Components.Add(new ProjectComponentRequest { ComponentId = request.Components[0].ComponentId, Quantity = 1 });

        var result = new SupplementaryBorrowRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Một linh kiện chỉ được xuất hiện 1 lần");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1001)]
    public void Quantity_between_1_and_1000(int quantity)
    {
        var request = Valid();
        request.Components[0].Quantity = quantity;

        var result = new SupplementaryBorrowRequestValidator().Validate(request);

        ValidationAssert.HasMessage(result, "Số lượng phải từ 1 đến 1000");
    }
}
