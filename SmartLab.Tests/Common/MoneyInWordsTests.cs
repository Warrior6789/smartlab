using SmartLab.BLL.Common;

namespace SmartLab.Tests.Common;

public class MoneyInWordsTests
{
    [Fact]
    public void Writes_amount_in_vietnamese()
    {
        Assert.Equal("Năm triệu không trăm năm mươi nghìn đồng", MoneyInWords.ToVietnameseDong(5050000));
    }

    [Fact]
    public void Sign_is_ignored()
    {
        Assert.Equal(MoneyInWords.ToVietnameseDong(1250000), MoneyInWords.ToVietnameseDong(-1250000));
    }
}
