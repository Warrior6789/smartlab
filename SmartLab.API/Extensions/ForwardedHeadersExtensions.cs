using System.Net;
using Microsoft.AspNetCore.HttpOverrides;
using IPNetwork = Microsoft.AspNetCore.HttpOverrides.IPNetwork;

namespace SmartLab.API.Extensions;

public static class ForwardedHeadersExtensions
{
    /// <summary>
    /// Behind the Railway proxy every request comes from an address in 100.64.0.0/10, so the client IP
    /// (audit log, IP fallback of rate limits) is read from X-Forwarded-For. Only that proxy range is trusted,
    /// so a client cannot fake its address by sending the header itself.
    /// </summary>
    public static IServiceCollection AddSmartLabForwardedHeaders(this IServiceCollection services)
    {
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownNetworks.Clear();
            options.KnownProxies.Clear();
            options.KnownNetworks.Add(new IPNetwork(IPAddress.Parse("100.64.0.0"), 10));
        });

        return services;
    }
}
