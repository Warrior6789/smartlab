using Microsoft.Playwright;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Ui;

/// <summary>Steps every system test uses on the web app.</summary>
public static class Web
{
    /// <summary>Signs in through the login page and waits until the app has left it.</summary>
    public static async Task LoginAsync(IPage page, string identifier, string? password = null)
    {
        if (page.Url.StartsWith("http"))
            await page.EvaluateAsync("() => localStorage.clear()");
        await page.GotoAsync("/login");
        await page.GetByPlaceholder("Nhập email hoặc tên đăng nhập").FillAsync(identifier);
        await page.GetByPlaceholder("Nhập mật khẩu").FillAsync(password ?? ApiFactory.UserPassword);
        await page.Locator("button[type=submit]").ClickAsync();
        await page.WaitForURLAsync(url => !url.Contains("/login"));
    }

    public static Task LoginAdminAsync(IPage page) => LoginAsync(page, ApiFactory.AdminEmail, ApiFactory.AdminPassword);

    /// <summary>Picks an option of a select field (MUI TextField select) by its label.</summary>
    public static async Task SelectAsync(ILocator scope, string label, string option)
    {
        await scope.GetByLabel(label).First.ClickAsync();
        await scope.Page.GetByRole(AriaRole.Option, new() { Name = option }).First.ClickAsync();
    }

    public static Task SelectAsync(IPage page, string label, string option) => SelectAsync(page.Locator("body"), label, option);

    /// <summary>Clicks the last button of a confirmation dialog when the web app shows one within 2.5 seconds.</summary>
    public static async Task ConfirmIfAskedAsync(IPage page)
    {
        var dialog = page.GetByRole(AriaRole.Dialog);
        try
        {
            await dialog.WaitForAsync(new() { Timeout = 2500 });
        }
        catch (TimeoutException)
        {
            return;
        }

        await dialog.GetByRole(AriaRole.Button).Last.ClickAsync();
    }

    /// <summary>Screenshot and accessibility tree of the page, for a failed test.</summary>
    public static async Task SaveFailureAsync(IPage page, string name)
    {
        try
        {
            var dir = Environment.GetEnvironmentVariable("UI_ARTIFACTS") ?? Path.Combine(Path.GetTempPath(), "smartlab-ui");
            Directory.CreateDirectory(dir);
            await page.ScreenshotAsync(new() { Path = Path.Combine(dir, name + ".png"), FullPage = true });
            await File.WriteAllTextAsync(Path.Combine(dir, name + ".txt"),
                page.Url + Environment.NewLine + await page.Locator("body").AriaSnapshotAsync());
        }
        catch (PlaywrightException)
        {
        }
    }
}
