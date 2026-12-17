using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using SmartLab.Tests.Integration.Infrastructure;

namespace SmartLab.Tests.Ui;

/// <summary>
/// The API of <see cref="ApiFactory"/> (same fakes, same PostgreSQL container) also listening on a real port, so the web
/// app in a browser can call it. The in-memory host stays available for seeding data through the API.
/// </summary>
public class UiFactory : ApiFactory
{
    public const string ApiUrl = "http://127.0.0.1:5199";

    private IHost? _kestrelHost;

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Build the in-memory host first, then the same builder again with Kestrel; the Kestrel host must start first
        // (minimal hosting, see dotnet/aspnetcore#33846), and starting them one after the other keeps the admin seeder
        // of the two hosts from racing.
        var testHost = builder.Build();
        builder.ConfigureWebHost(web => web.UseKestrel().UseUrls(ApiUrl));
        _kestrelHost = builder.Build();
        _kestrelHost.Start();
        testHost.Start();
        return testHost;
    }

    public async Task StopKestrelAsync()
    {
        if (_kestrelHost == null)
            return;
        await _kestrelHost.StopAsync();
        _kestrelHost.Dispose();
        _kestrelHost = null;
    }
}
