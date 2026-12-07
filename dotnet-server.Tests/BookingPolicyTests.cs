using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using dotnet_server._Data;
using dotnet_server._HostedServices;
using dotnet_server._Integrations;
using dotnet_server._Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Xunit;

public class BookingPolicyTests : IAsyncLifetime
{
    private readonly PolicyApp app = new();
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
    }

    [Fact]
    public async Task ConsultationRequiresBookingPolicyAgreementAndDoesNotStoreIt()
    {
        var missing = await client.PostAsJsonAsync("/api/consultations", new
        {
            name = "Ada Lovelace",
            phoneNumber = "469-436-2911",
            timeline = "Soon (this month)"
        });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("Booking Policy", await missing.Content.ReadAsStringAsync());

        var declined = await client.PostAsJsonAsync("/api/consultations", Lead(false));
        Assert.Equal(HttpStatusCode.BadRequest, declined.StatusCode);

        var accepted = await client.PostAsJsonAsync("/api/consultations", Lead(true));
        var body = await accepted.Content.ReadAsStringAsync();
        Assert.True(accepted.IsSuccessStatusCode, body);
        Assert.DoesNotContain("agreed", body, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(body);
        Assert.Equal("Ada Lovelace", document.RootElement.GetProperty("name").GetString());

        using var scope = app.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Consultations.SingleAsync();
        Assert.Equal("Ada Lovelace", saved.Name);
        Assert.Equal("+14694362911", saved.PhoneNumber);
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await app.DisposeAsync();
    }

    private static object Lead(bool agreed) => new
    {
        name = "Ada Lovelace",
        phoneNumber = "469-436-2911",
        timeline = "Soon (this month)",
        agreedToBookingPolicy = agreed
    };

    private sealed class PolicyApp : WebApplicationFactory<Program>
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            connection.Open();
            builder.UseEnvironment("Development")
                .UseSetting("JWT:Key", "Only-for-tests-signing-key-never-use-in-production-123456789")
                .UseSetting("JWT:Issuer", "tattoo-api").UseSetting("JWT:Audience", "tattoo-admin")
                .UseSetting("AdminBootstrap:Enabled", "false").UseSetting("Database:ApplyMigrations", "false")
                .UseSetting("Instagram:AccessToken", "");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["QuoApi:Enabled"] = "false",
                    ["Square:AccessToken"] = ""
                });
            });
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>(o => o.UseSqlite(connection));
                services.AddSingleton<IQuoLeadMessagingClient, SilentQuo>();
                services.AddSingleton<ISquareCustomerClient, SilentSquare>();
                foreach (var service in services.Where(x => x.ServiceType == typeof(IHostedService) &&
                    (x.ImplementationType == typeof(InstagramSyncWorker) || x.ImplementationType == typeof(SquareDepositBackgroundService))).ToArray())
                    services.Remove(service);
            });
        }

        private sealed class SilentQuo : IQuoLeadMessagingClient
        {
            public Task NotifyNewLeadAsync(Consultation consultation, CancellationToken cancellationToken) => Task.CompletedTask;
            public Task<QuoMessageDispatchResult> SendNewLeadAsync(Consultation consultation, CancellationToken cancellationToken)
                => Task.FromResult(new QuoMessageDispatchResult(false, null, null, null, "", null));
        }

        private sealed class SilentSquare : ISquareCustomerClient
        {
            public Task CreateCustomerFromConsultationAsync(Consultation consultation, CancellationToken cancellationToken) => Task.CompletedTask;
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await connection.DisposeAsync();
        }
    }
}
