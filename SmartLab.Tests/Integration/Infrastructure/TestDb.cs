using Microsoft.Extensions.DependencyInjection;
using SmartLab.DAL.Context;

namespace SmartLab.Tests.Integration.Infrastructure;

/// <summary>Reads the test database directly, to check what an API call really stored (stock, ledger rows).</summary>
public static class TestDb
{
    public static async Task<T> ReadAsync<T>(ApiFactory factory, Func<AppDbContext, Task<T>> query)
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await query(context);
    }
}
