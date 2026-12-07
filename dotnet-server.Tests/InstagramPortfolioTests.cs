using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using dotnet_server._Data;
using dotnet_server._HostedServices;
using dotnet_server._Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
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
                Id = "photo", MediaUrl = "https://cdn.example/photo.jpg", MediaType = "IMAGE", Caption = "Line work", IsPortrait = true, LikeCount = 2241,
                Permalink = "https://www.instagram.com/p/photo/", PublishedAt = DateTimeOffset.Parse("2026-10-01T00:00:00Z"),
                SyncedAt = DateTimeOffset.UtcNow, Visible = true
            },
            new InstagramMedia
            {
                Id = "twin", MediaUrl = "https://cdn.example/twin.jpg", MediaType = "IMAGE", Caption = "Same likes", LikeCount = 2241,
                Permalink = "https://www.instagram.com/p/twin/", PublishedAt = DateTimeOffset.Parse("2026-10-06T00:00:00Z"),
                SyncedAt = DateTimeOffset.UtcNow, Visible = true
            },
            new InstagramMedia
            {
                Id = "reel", MediaUrl = "https://cdn.example/reel.mp4", ThumbnailUrl = "https://cdn.example/reel.jpg",
                MediaType = "VIDEO", IsReel = true, Pinned = true, Caption = new string('a', 180),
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
        Assert.Equal(new[] { "reel", "twin", "photo", "slide" }, portfolio.Items.Select(x => x.Id));
        var reel = portfolio.Items.Single(x => x.Id == "reel");
        Assert.Equal("https://cdn.example/reel.jpg", reel.ImageUrl);
        Assert.True(reel.IsReel);
        Assert.Equal(140, reel.Title.Length);
        var slide = portfolio.Items.Single(x => x.Id == "slide");
        Assert.Equal("https://www.instagram.com/p/album/", slide.Permalink);
        Assert.Equal("IMAGE", slide.MediaType);
        Assert.Equal(2241, portfolio.Items.Single(x => x.Id == "photo").LikeCount);
        Assert.DoesNotContain("hidden", portfolio.Items.Select(x => x.Id));
    }

    [Fact]
    public async Task PublicGalleryKeepsOnlyTheTenMostLiked()
    {
        await using var host = new PortfolioApp("configured-token");
        using var http = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            for (var i = 0; i < 12; i++)
            {
                db.InstagramMedia.Add(new InstagramMedia
                {
                    Id = $"liked-{i:00}", MediaUrl = $"https://cdn.example/liked-{i}.jpg", MediaType = "IMAGE",
                    LikeCount = 100 - i, Permalink = $"https://www.instagram.com/p/liked-{i}/",
                    PublishedAt = DateTimeOffset.Parse("2026-01-01T00:00:00Z").AddDays(i),
                    SyncedAt = DateTimeOffset.UtcNow, Visible = true
                });
            }
            db.InstagramMedia.Add(new InstagramMedia
            {
                Id = "nolikes", MediaUrl = "https://cdn.example/nolikes.jpg", MediaType = "IMAGE",
                Permalink = "https://www.instagram.com/p/nolikes/",
                PublishedAt = DateTimeOffset.Parse("2026-12-01T00:00:00Z"),
                SyncedAt = DateTimeOffset.UtcNow, Visible = true
            });
            await db.SaveChangesAsync();
        }

        var portfolio = await http.GetFromJsonAsync<PortfolioResponse>("/api/portfolio");
        Assert.NotNull(portfolio);
        Assert.Equal(10, portfolio.Items.Length);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => $"liked-{i:00}"), portfolio.Items.Select(x => x.Id));
        Assert.Equal(Enumerable.Range(0, 10).Select(i => (int?)(100 - i)), portfolio.Items.Select(x => x.LikeCount));
        Assert.DoesNotContain(portfolio.Items, x => x.LikeCount is null);
    }

    [Fact]
    public async Task PinnedPostsStayFirstAndAPastedReelCanUseAnUploadedCover()
    {
        await using var host = new PortfolioApp("configured-token");
        using var http = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using (var scope = host.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.InstagramMedia.AddRange(
                new InstagramMedia
                {
                    Id = "popular", MediaUrl = "https://cdn.example/popular.jpg", MediaType = "IMAGE", LikeCount = 900,
                    Permalink = "https://www.instagram.com/p/popular/", PublishedAt = DateTimeOffset.Parse("2026-01-01T00:00:00Z"),
                    SyncedAt = DateTimeOffset.UtcNow, Visible = true
                },
                new InstagramMedia
                {
                    Id = "quiet", MediaUrl = "https://cdn.example/quiet.jpg", MediaType = "IMAGE", LikeCount = 3,
                    Permalink = "https://www.instagram.com/reel/quiet/", PublishedAt = DateTimeOffset.Parse("2026-06-01T00:00:00Z"),
                    SyncedAt = DateTimeOffset.UtcNow, Visible = true, Pinned = true, DisplayOrder = 0
                });
            var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
            Assert.True((await roles.CreateAsync(new IdentityRole("Admin"))).Succeeded);
            var users = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
            var admin = new IdentityUser { UserName = "owner@example.test", Email = "owner@example.test" };
            Assert.True((await users.CreateAsync(admin, "Test-only-password-123!")).Succeeded);
            Assert.True((await users.AddToRoleAsync(admin, "Admin")).Succeeded);
            await db.SaveChangesAsync();
        }

        var before = await http.GetFromJsonAsync<PortfolioResponse>("/api/portfolio");
        Assert.Equal(new[] { "quiet", "popular" }, before!.Items.Select(x => x.Id));

        using var anon = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var denied = new MultipartFormDataContent();
        denied.Add(new StringContent("https://www.instagram.com/reel/boosted/"), "permalink");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsync("/api/portfolio/manage/pin", denied)).StatusCode);

        var login = await http.PostAsJsonAsync("/api/auth/login", new { email = "owner@example.test", password = "Test-only-password-123!" });
        var token = (await login.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken;
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var missing = new MultipartFormDataContent();
        missing.Add(new StringContent("https://www.instagram.com/reel/boosted/"), "permalink");
        var unresolved = await http.PostAsync("/api/portfolio/manage/pin", missing);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unresolved.StatusCode);

        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("https://www.instagram.com/reel/boosted/"), "permalink");
        form.Add(new ByteArrayContent(png), "cover", "cover.png");
        var pinned = await http.PostAsync("/api/portfolio/manage/pin", form);
        Assert.Equal(HttpStatusCode.OK, pinned.StatusCode);

        var after = await http.GetFromJsonAsync<PortfolioResponse>("/api/portfolio");
        Assert.Equal("quiet", after!.Items[0].Id);
        Assert.Equal("https://www.instagram.com/reel/boosted/", after.Items[1].Permalink);
        Assert.Null(after.Items[1].LikeCount);
        Assert.StartsWith("/api/portfolio/media/", after.Items[1].ImageUrl);
        Assert.Equal("popular", after.Items[2].Id);
        var cover = await http.GetAsync(after.Items[1].ImageUrl);
        Assert.Equal("image/webp", cover.Content.Headers.ContentType!.MediaType);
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

    public async Task DisposeAsync()
    {
        client.Dispose();
        await app.DisposeAsync();
    }

    private sealed record TokenResponse(string AccessToken);
    private sealed record PortfolioResponse(bool Enabled, PortfolioCard[] Items);
    private sealed record PortfolioCard(string Id, string? ImageUrl, string MediaType, bool IsReel, string Title, string Permalink, int? LikeCount);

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
