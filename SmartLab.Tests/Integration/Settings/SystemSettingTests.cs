using System.Net;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Integration.Settings;

[Collection(ApiCollection.Name)]
public class SystemSettingTests
{
    private readonly ApiFactory _factory;

    public SystemSettingTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Admin_saves_a_valid_value()
    {
        var world = await _factory.WorldAsync();

        await Api.OkAsync(Api.PutAsync(world.Admin, "/api/system-settings/SUPPLEMENTARY_BORROW_MAX_TIMES", new { value = "3" }));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("-1")]
    [InlineData("")]
    public async Task Invalid_number_is_refused(string value)
    {
        var world = await _factory.WorldAsync();

        var result = await Api.PutAsync(world.Admin, "/api/system-settings/SUPPLEMENTARY_BORROW_MAX_TIMES", new { value });

        Assert.Equal(HttpStatusCode.BadRequest, result.Status);
    }

    [Fact]
    public async Task Only_admin_changes_settings()
    {
        var world = await _factory.WorldAsync();

        var result = await Api.PutAsync(world.Inventory, "/api/system-settings/SUPPLEMENTARY_BORROW_MAX_TIMES", new { value = "5" });

        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
    }
}
