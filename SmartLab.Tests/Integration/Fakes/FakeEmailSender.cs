using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SmartLab.BLL.External.Email;

namespace SmartLab.Tests.Integration.Fakes;

public class FakeEmailSender : IEmailSender
{
    public ConcurrentQueue<SentEmail> Sent { get; } = new();

    public Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct = default)
    {
        Sent.Enqueue(new SentEmail(to, subject, htmlBody));
        return Task.CompletedTask;
    }

    /// <summary>The 6-digit code of the latest email to this address, e.g. a password reset code.</summary>
    public string? LastCodeFor(string to)
    {
        var email = Sent.LastOrDefault(e => e.To.Equals(to, StringComparison.OrdinalIgnoreCase));
        if (email == null)
            return null;

        var match = Regex.Match(email.HtmlBody, @"\b\d{6}\b");
        if (!match.Success)
            return null;

        return match.Value;
    }
}
