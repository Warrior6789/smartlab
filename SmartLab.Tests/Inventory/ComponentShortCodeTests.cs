using SmartLab.BLL.Services.Inventory;

namespace SmartLab.Tests.Inventory;

public class ComponentShortCodeTests
{
    [Fact]
    public void Initials_then_model()
    {
        Assert.Equal("CBNDDA-DHT22", ComponentShortCode.Generate("Cảm biến nhiệt độ độ ẩm DHT22", null));
    }

    [Fact]
    public void Keeps_known_board_names()
    {
        Assert.Equal("A-UNO-R3", ComponentShortCode.Generate("Arduino Uno R3", null));
    }

    [Fact]
    public void Uses_category_when_name_has_only_a_model()
    {
        Assert.Equal("VDK-ESP32", ComponentShortCode.Generate("ESP32", "Vi điều khiển"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("()[]")]
    public void Empty_name_has_no_code(string name)
    {
        Assert.Null(ComponentShortCode.Generate(name, null));
    }

    [Fact]
    public void Never_longer_than_24()
    {
        var code = ComponentShortCode.Generate("Module cảm biến khoảng cách siêu âm HC-SR04 5V ABCDEFGHIJ1234567890", null);

        Assert.NotNull(code);
        Assert.True(code.Length <= ComponentShortCode.MaxLength);
    }
}
