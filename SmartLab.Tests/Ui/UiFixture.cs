using Microsoft.Playwright;
using SmartLab.Tests.Integration.Scenario;

namespace SmartLab.Tests.Ui;

/// <summary>API on a real port, the web app and one browser, shared by every system test.</summary>
public sealed class UiFixture : IAsyncLifetime
{
    private readonly WebApp _web = new();
    private IPlaywright? _playwright;
    private LabWorld? _world;

    public UiFactory Factory { get; } = new();
    public IBrowser Browser { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(WebApp.WebDir))
            return;

        await Factory.InitializeAsync();
        _ = Factory.Server; // builds and starts both hosts
        await _web.StartAsync();
        _playwright = await Playwright.CreateAsync();
        var channel = Environment.GetEnvironmentVariable("PLAYWRIGHT_CHANNEL");
        Browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = Environment.GetEnvironmentVariable("HEADED") != "1",
            Channel = string.IsNullOrWhiteSpace(channel) ? null : channel,
            // SLOWMO=<ms>: pause before every browser action, to follow a headed run (demo); off by default.
            SlowMo = float.TryParse(Environment.GetEnvironmentVariable("SLOWMO"), out var slowMo) ? slowMo : null,
        });
    }

    public async Task<LabWorld> WorldAsync() => _world ??= await Factory.WorldAsync();

    /// <summary>A fresh browser context (no session) with a page on the web app.</summary>
    public async Task<IPage> NewPageAsync()
    {
        var context = await Browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = WebApp.BaseUrl,
            Locale = "vi-VN",
            TimezoneId = "Asia/Ho_Chi_Minh",
            ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
        });
        context.SetDefaultTimeout(15000);
        return await context.NewPageAsync();
    }

    public async Task DisposeAsync()
    {
        if (Browser != null)
            await Browser.CloseAsync();
        _playwright?.Dispose();
        await _web.DisposeAsync();
        await Factory.StopKestrelAsync();
        await Factory.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public class UiCollection : ICollectionFixture<UiFixture>
{
    public const string Name = "Web app";
}
