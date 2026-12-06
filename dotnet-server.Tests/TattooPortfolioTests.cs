using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using dotnet_server._Data;
using dotnet_server._HostedServices;
using dotnet_server._Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Xunit;

[Collection("portfolio-postgres")]
public class TattooPortfolioTests : IAsyncLifetime
{
    private readonly PortfolioApp app = new();
    private HttpClient client = null!;
    private const string Email = "owner@example.test";
    private const string Password = "Test-only-password-123!";
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    public TattooPortfolioTests(PostgresFixture fixture) { _ = fixture; }

    public Task InitializeAsync()
    {
        client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        return Task.CompletedTask;
    }

    [Fact]
    public async Task OwnerCanPublishReorderAndRemovePhotos()
    {
        using var anon = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/admin/tattoo-portfolio", new MultipartFormDataContent())).StatusCode);
        await ClearPortfolio();
        await Login();
        var first = await Upload("b.png");
        var second = await Upload("a.png");
        var listed = await client.GetAsync("/api/tattoo-portfolio");
        var listedBody = await listed.Content.ReadAsStringAsync();
        Assert.True(listed.IsSuccessStatusCode, listedBody);
        var list = JsonSerializer.Deserialize<Card[]>(listedBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(new[] { first, second }, list!.Select(x => x.Id));
        Assert.DoesNotContain("image", JsonSerializer.Serialize(list), StringComparison.OrdinalIgnoreCase);

        var image = await client.GetAsync($"/api/tattoo-portfolio/{first}/image");
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/webp", image.Content.Headers.ContentType!.MediaType);
        Assert.Contains("immutable", image.Headers.CacheControl!.ToString());
        await using (var check = new NpgsqlConnection(LocalPostgres.AppConnection))
        {
            await check.OpenAsync();
            await using var type = new NpgsqlCommand("SELECT pg_typeof(\"Image\")::text FROM \"TattooPortfolioImages\" LIMIT 1", check);
            Assert.Equal("bytea", (string)(await type.ExecuteScalarAsync())!);
            Assert.Equal("127.0.0.1", check.Host);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await client.PatchAsJsonAsync($"/api/admin/tattoo-portfolio/{second}", new { caption = "Healed line" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/admin/tattoo-portfolio/reorder", new { ids = new[] { second, first } })).StatusCode);
        list = await client.GetFromJsonAsync<Card[]>("/api/tattoo-portfolio");
        Assert.Equal(second, list![0].Id);
        Assert.Equal("Healed line", list[0].Caption);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/admin/tattoo-portfolio/{first}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/tattoo-portfolio/{first}/image")).StatusCode);
    }

    [Fact]
    public void CaptionCsvToleratesAHeaderAndABareFilename()
    {
        var rows = PortfolioImageProcessor.ReadCaptionCsv("filename,caption\none.jpg,First line\ntwo.jpg\n");
        Assert.Equal(("one.jpg", "First line"), rows[0]);
        Assert.Equal("two.jpg", rows[1].FileName);
        Assert.Null(rows[1].Caption);
    }

    [Fact]
    public async Task SeedLoadsEachPhotoOnceInFilenameOrder()
    {
        using var anon = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/admin/tattoo-portfolio/seed", null)).StatusCode);
        await ClearPortfolio();
        await Login();
        var first = await client.PostAsync("/api/admin/tattoo-portfolio/seed", null);
        var firstBody = await first.Content.ReadAsStringAsync();
        Assert.True(first.IsSuccessStatusCode, firstBody);
        var seeded = JsonSerializer.Deserialize<SeedResponse>(firstBody, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(30, seeded!.Added);
        Assert.Equal(0, seeded.Skipped);

        var list = await client.GetFromJsonAsync<Card[]>("/api/tattoo-portfolio");
        Assert.Equal(30, list!.Length);
        Assert.Equal("woman in a leopard headdress with Aztec detail, forearm sleeve", list[0].Caption);
        Assert.Equal("Fine-line floral mandala, calf", list[29].Caption);
        var bull = list.Single(x => x.Caption == "charging bull, inner arm");
        Assert.Equal(640, bull.Width);
        Assert.Equal(409, bull.Height);
        var rose = list.Single(x => x.Caption == "rose, forearm");
        Assert.Equal(648, rose.Width);
        Assert.Equal(602, rose.Height);
        Assert.Contains("healed", list.Single(x => x.Caption!.Contains("stomach", StringComparison.Ordinal)).Caption, StringComparison.OrdinalIgnoreCase);

        var second = await client.PostAsync("/api/admin/tattoo-portfolio/seed", null);
        var again = JsonSerializer.Deserialize<SeedResponse>(await second.Content.ReadAsStringAsync(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(0, again!.Added);
        Assert.Equal(30, again.Skipped);
        Assert.Equal(30, (await client.GetFromJsonAsync<Card[]>("/api/tattoo-portfolio"))!.Length);
    }

    [Fact]
    public async Task TextFileIsRejected()
    {
        await Login();
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent("hello"u8.ToArray()), "files", "notes.txt");
        var response = await client.PostAsync("/api/admin/tattoo-portfolio", form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    public async Task DisposeAsync() { client.Dispose(); await app.DisposeAsync(); }

    private async Task<Guid> Upload(string name)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(Png), "files", name);
        var response = await client.PostAsync("/api/admin/tattoo-portfolio", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<UploadResponse>();
        return body!.Ids[0];
    }

    private async Task Login()
    {
        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });
        var token = (await response.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task ClearPortfolio()
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.TattooPortfolioImages.ExecuteDeleteAsync();
    }

    private sealed record Card(Guid Id, string? Caption, int SortOrder, int Width, int Height);
    private sealed record UploadResponse(Guid[] Ids);
    private sealed record SeedResponse(int Added, int Skipped);
    private sealed record TokenResponse(string AccessToken);

}

sealed class PortfolioApp : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        LocalPostgres.Guard(LocalPostgres.AppConnection);
        builder.UseEnvironment("Development")
            .UseSetting("JWT:Key", "Only-for-tests-signing-key-never-use-in-production-123456789")
            .UseSetting("JWT:Issuer", "tattoo-api").UseSetting("JWT:Audience", "tattoo-admin")
            .UseSetting("AdminBootstrap:Enabled", "false").UseSetting("Database:ApplyMigrations", "false")
            .UseSetting("Instagram:AccessToken", "");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.RemoveAll<AppDbContext>();
            services.AddDbContext<AppDbContext>(o => o.UseNpgsql(LocalPostgres.AppConnection));
            foreach (var service in services.Where(x => x.ServiceType == typeof(IHostedService) &&
                (x.ImplementationType == typeof(InstagramSyncWorker) || x.ImplementationType == typeof(SquareDepositBackgroundService))).ToArray())
                services.Remove(service);
        });
    }
}

[CollectionDefinition("portfolio-postgres")]
public class PostgresCollection : ICollectionFixture<PostgresFixture> { }

public class PostgresFixture : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await LocalPostgres.RecreateAsync();
        await using var app = new PortfolioApp();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync("Admin"))
            Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        if (await users.FindByEmailAsync("owner@example.test") is null)
        {
            var admin = new IdentityUser { UserName = "owner@example.test", Email = "owner@example.test" };
            Assert.True((await users.CreateAsync(admin, "Test-only-password-123!")).Succeeded);
            Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
        }
    }

    public Task DisposeAsync() => Task.CompletedTask;
}

static class LocalPostgres
{
    public const string DatabaseName = "tattoo_portfolio_test";

    public static string AppConnection { get; } = Guard(Environment.GetEnvironmentVariable("PORTFOLIO_TEST_CONNECTION")
        ?? $"Host=127.0.0.1;Port=5432;Database={DatabaseName};Username=postgres");

    public static string Guard(string connection)
    {
        var builder = new NpgsqlConnectionStringBuilder(connection);
        var host = builder.Host ?? "";
        var database = builder.Database ?? "";
        if (host.Contains("render.com", StringComparison.OrdinalIgnoreCase) ||
            host.Contains("dpg-", StringComparison.OrdinalIgnoreCase) ||
            database.Contains("dpg-", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(builder.Database, DatabaseName, StringComparison.Ordinal))
            throw new InvalidOperationException("Portfolio tests only use a local database named tattoo_portfolio_test.");
        return connection;
    }

    public static async Task RecreateAsync()
    {
        var app = new NpgsqlConnectionStringBuilder(AppConnection);
        var admin = new NpgsqlConnectionStringBuilder(AppConnection) { Database = "postgres" };
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync();
        await using (var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)", connection))
            await drop.ExecuteNonQueryAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{DatabaseName}\"", connection);
        await create.ExecuteNonQueryAsync();
        _ = app.Host;
    }
}
