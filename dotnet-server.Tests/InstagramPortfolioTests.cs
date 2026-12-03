using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using dotnet_server._Data;
using dotnet_server._HostedServices;
using dotnet_server._Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Xunit;

public class InstagramPortfolioTests : IAsyncLifetime
{
    private readonly PortfolioApp app = new("configured-token");
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        client = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.InstagramMedia.AddRange(
            new InstagramMedia
            {
                Id = "photo", MediaUrl = "https://cdn.example/photo.jpg", MediaType = "IMAGE", Caption = "Line work",
                Permalink = "https://www.instagram.com/p/photo/", PublishedAt = DateTimeOffset.Parse("2026-10-01T00:00:00Z"),
                SyncedAt = DateTimeOffset.UtcNow, Visible = true
            },
            new InstagramMedia
            {
                Id = "reel", MediaUrl = "https://cdn.example/reel.mp4", ThumbnailUrl = "https://cdn.example/reel.jpg",
                MediaType = "VIDEO", IsReel = true, Caption = new string('a', 180),
                Permalink = "https://www.instagram.com/reel/abc/", PublishedAt = DateTimeOffset.Parse("2026-10-03T00:00:00Z"),
                SyncedAt = DateTimeOffset.UtcNow, Visible = true
            },
            new InstagramMedia
            {
                Id = "slide", MediaUrl = "https://cdn.example/slide.jpg", MediaType = "IMAGE", Caption = "Carousel piece",
                Permalink = "https://www.instagram.com/p/album/", PublishedAt = DateTimeOffset.Parse("2026-10-02T00:00:00Z"),
                SyncedAt = DateTimeOffset.UtcNow, Visible = true
            },
            new InstagramMedia
            {
                Id = "hidden", MediaUrl = "https://cdn.example/hidden.jpg", MediaType = "IMAGE", Caption = "Hidden",
                Permalink = "https://www.instagram.com/p/hidden/", PublishedAt = DateTimeOffset.Parse("2026-10-04T00:00:00Z"),
                SyncedAt = DateTimeOffset.UtcNow, Visible = false
            });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task PublicGalleryUsesCoverImagesAndOmitsTheToken()
    {
        var response = await client.GetAsync("/api/portfolio");
        var failureBody = response.IsSuccessStatusCode ? "" : await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {failureBody}");
        Assert.Contains("max-age=60", response.Headers.CacheControl!.ToString());
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("configured-token", body);
        Assert.DoesNotContain("reel.mp4", body);
        var portfolio = JsonSerializer.Deserialize<PortfolioResponse>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(portfolio);
        Assert.True(portfolio.Enabled);
        Assert.Equal(new[] { "reel", "slide", "photo" }, portfolio.Items.Select(x => x.Id));
        Assert.Equal("https://cdn.example/reel.jpg", portfolio.Items[0].ImageUrl);
        Assert.True(portfolio.Items[0].IsReel);
        Assert.Equal(140, portfolio.Items[0].Title.Length);
        Assert.Equal("https://www.instagram.com/p/album/", portfolio.Items[1].Permalink);
        Assert.Equal("IMAGE", portfolio.Items[1].MediaType);
    }

    [Fact]
    public async Task MissingTokenDisablesGalleryEvenWhenCachedRowsExist()
    {
        await using var unconfigured = new PortfolioApp("");
        using var http = unconfigured.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using (var scope = unconfigured.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.InstagramMedia.Add(new InstagramMedia
            {
                Id = "cached", MediaUrl = "https://cdn.example/cached.jpg", MediaType = "IMAGE",
                PublishedAt = DateTimeOffset.UtcNow, SyncedAt = DateTimeOffset.UtcNow, Visible = true
            });
            await db.SaveChangesAsync();
        }

        var portfolio = await http.GetFromJsonAsync<PortfolioResponse>("/api/portfolio");
        Assert.NotNull(portfolio);
        Assert.False(portfolio.Enabled);
        Assert.Empty(portfolio.Items);
    }

    [Fact]
    public async Task DatabaseErrorReturnsEmptyGalleryInsteadOfFailing()
    {
        await using var broken = new PortfolioApp("configured-token");
        using var http = broken.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using (var scope = broken.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"InstagramMedia\" DROP COLUMN \"IsReel\"");
        }

        var response = await http.GetAsync("/api/portfolio");
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        Assert.DoesNotContain("IsReel", body);
        var portfolio = JsonSerializer.Deserialize<PortfolioResponse>(body, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(portfolio);
        Assert.False(portfolio.Enabled);
        Assert.Empty(portfolio.Items);
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await app.DisposeAsync();
    }

    private sealed record PortfolioResponse(bool Enabled, PortfolioCard[] Items);
    private sealed record PortfolioCard(string Id, string? ImageUrl, string MediaType, bool IsReel, string Title, string Permalink);

    private sealed class PortfolioApp(string token) : WebApplicationFactory<Program>
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            connection.Open();
            builder.UseEnvironment("Development")
                .UseSetting("JWT:Key", "Only-for-tests-signing-key-never-use-in-production-123456789")
                .UseSetting("JWT:Issuer", "tattoo-api").UseSetting("JWT:Audience", "tattoo-admin")
                .UseSetting("AdminBootstrap:Enabled", "false").UseSetting("Database:ApplyMigrations", "false")
                .UseSetting("Instagram:AccessToken", token);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.RemoveAll<AppDbContext>();
                services.AddDbContext<AppDbContext>(o => o.UseSqlite(connection));
                foreach (var service in services.Where(x => x.ServiceType == typeof(IHostedService) &&
                    (x.ImplementationType == typeof(InstagramSyncWorker) || x.ImplementationType == typeof(SquareDepositBackgroundService))).ToArray())
                    services.Remove(service);
            });
        }
        public override async ValueTask DisposeAsync() { await base.DisposeAsync(); await connection.DisposeAsync(); }
    }
}
