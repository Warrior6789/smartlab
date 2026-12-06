using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SmartLab.BLL.External.Ai;
using SmartLab.BLL.External.Email;
using SmartLab.BLL.External.Storage;
using SmartLab.Tests.Integration.Fakes;
using SmartLab.Tests.Integration.Scenario;
using Testcontainers.PostgreSql;

namespace SmartLab.Tests.Integration.Infrastructure;

/// <summary>
/// The real API (controllers, auth, validation, services, EF Core) on a PostgreSQL 16 container. Email, file storage and
/// AI are replaced by fakes; background workers are off so they never change data while a test runs.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@smartlab.test";
    public const string AdminPassword = "AdminTest123";
    public const string UserPassword = "UserTest123";

    private static readonly string[] Workers = { "EmailWorker", "TeamFormationWorker", "BorrowReminderWorker", "BorrowOverdueWorker" };

    private readonly PostgreSqlContainer _database = new PostgreSqlBuilder("postgres:16-alpine")
        .WithDatabase("smartlab_test")
        .Build();

    private readonly SemaphoreSlim _worldLock = new(1, 1);
    private LabWorld? _world;

    public FakeEmailSender Emails { get; } = new();

    public FakeStudentCardChecker CardChecker { get; } = new();

    public string ConnectionString => _database.GetConnectionString();

    public async Task InitializeAsync()
    {
        await _database.StartAsync();
        await TestDatabase.CreateAsync(ConnectionString);
    }

    /// <summary>The shared lab, stock, semester and course, built on first use.</summary>
    public async Task<LabWorld> WorldAsync()
    {
        await _worldLock.WaitAsync();
        try
        {
            if (_world == null)
                _world = await LabWorld.BuildAsync(this);
            return _world;
        }
        finally
        {
            _worldLock.Release();
        }
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestDatabase.EnsureLocal(ConnectionString);
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("Jwt:SecretKey", "integration-test-signing-key-0123456789abcdef");
        builder.UseSetting("SeedAdmin:Email", AdminEmail);
        builder.UseSetting("SeedAdmin:Password", AdminPassword);
        builder.UseSetting("Web:BaseUrl", "http://localhost:5173");

        builder.ConfigureTestServices(services =>
        {
            var workers = services
                .Where(d => d.ServiceType == typeof(IHostedService) && Workers.Contains(d.ImplementationType?.Name))
                .ToList();
            foreach (var worker in workers)
                services.Remove(worker);

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(Emails);
            services.RemoveAll<IFileStorage>();
            services.AddSingleton<IFileStorage, FakeFileStorage>();
            services.RemoveAll<IStudentCardChecker>();
            services.AddSingleton<IStudentCardChecker>(CardChecker);
            services.RemoveAll<IAiComponentAdvisor>();
            services.AddSingleton<IAiComponentAdvisor, FakeAiComponentAdvisor>();
        });
    }
}
