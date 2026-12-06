using System.Diagnostics;

namespace SmartLab.Tests.Ui;

/// <summary>
/// The SmartLabKit web app (folder in SMARTLAB_WEB_DIR, dependencies installed) run by the Vite dev server, whose proxy
/// sends /api and /hubs to <see cref="UiFactory.ApiUrl"/>.
/// </summary>
public sealed class WebApp : IAsyncDisposable
{
    public const string WebDirVariable = "SMARTLAB_WEB_DIR";
    public const string BaseUrl = "http://127.0.0.1:5183";

    private Process? _process;

    public static string? WebDir => Environment.GetEnvironmentVariable(WebDirVariable);

    public async Task StartAsync()
    {
        var dir = WebDir ?? throw new InvalidOperationException($"{WebDirVariable} is not set");
        // node runs Vite directly, so killing this one process stops the server.
        var info = new ProcessStartInfo("node", "node_modules/vite/bin/vite.js --port 5183 --strictPort --host 127.0.0.1");
        info.WorkingDirectory = dir;
        info.UseShellExecute = false;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.Environment["API_PROXY_TARGET"] = UiFactory.ApiUrl;
        info.Environment["BROWSER"] = "none";
        _process = Process.Start(info) ?? throw new InvalidOperationException("Vite did not start");
        _process.OutputDataReceived += (_, _) => { };
        _process.ErrorDataReceived += (_, _) => { };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var until = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < until)
        {
            if (_process.HasExited)
                throw new InvalidOperationException($"Vite exited with code {_process.ExitCode}");
            try
            {
                if ((await http.GetAsync(BaseUrl + "/login")).IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            await Task.Delay(500);
        }

        throw new TimeoutException("Vite did not answer within 90 seconds");
    }

    public ValueTask DisposeAsync()
    {
        if (_process is { HasExited: false })
            _process.Kill(entireProcessTree: true);
        _process?.Dispose();
        return ValueTask.CompletedTask;
    }
}
