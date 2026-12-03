using System.Net;
using System.Text;
using dotnet_server._Data;
using dotnet_server._Integrations;
using dotnet_server._Models;
using dotnet_server._Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

public class InstagramTokenServiceTests
{
    [Fact]
    public async Task RefreshStoresTheNewTokenAndSkipsAnotherCallWhileItIsFresh()
    {
        await using var db = await FreshDb();
        var handler = new QueueHandler("""{"access_token":"refreshed-token","expires_in":5183944}""");
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
        var service = Service(db.Context, "seed-token", handler, time);

        Assert.Equal("refreshed-token", await service.PrepareAsync(default));
        Assert.Equal("refreshed-token", await service.PrepareAsync(default));
        Assert.Single(handler.Paths);

        var row = await db.Context.InstagramCredentials.SingleAsync();
        Assert.Equal("seed-token", row.SeedToken);
        Assert.Equal("refreshed-token", row.AccessToken);
        Assert.Equal(time.Utc.AddSeconds(5183944), row.ExpiresAt);
    }

    [Fact]
    public async Task FailedRefreshKeepsTheSeedAndRetriesAfterADay()
    {
        await using var db = await FreshDb();
        const string secret = "seed-token-value";
        var handler = new QueueHandler(secret) { Status = HttpStatusCode.BadRequest };
        var time = new ManualTimeProvider(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero));
        var service = Service(db.Context, secret, handler, time);

        Assert.Equal(secret, await service.PrepareAsync(default));
        Assert.Equal(secret, await service.PrepareAsync(default));
        Assert.Single(handler.Paths);

        time.Utc = time.Utc.AddHours(25);
        Assert.Equal(secret, await service.PrepareAsync(default));
        Assert.Equal(2, handler.Paths.Count);
        Assert.All(handler.Paths, path => Assert.Contains("access_token=", path));
        Assert.Equal(secret, (await db.Context.InstagramCredentials.SingleAsync()).AccessToken);
    }

    [Fact]
    public async Task ReplacingTheEnvironmentTokenUsesTheNewSeed()
    {
        await using var db = await FreshDb();
        var handler = new QueueHandler(
            """{"access_token":"from-first-seed","expires_in":5000000}""",
            """{"access_token":"from-second-seed","expires_in":5000000}""");
        var time = new ManualTimeProvider(DateTimeOffset.Parse("2026-11-01T00:00:00Z"));
        Assert.Equal("from-first-seed", await Service(db.Context, "first-seed", handler, time).PrepareAsync(default));
        Assert.Equal("from-second-seed", await Service(db.Context, "second-seed", handler, time).PrepareAsync(default));

        var row = await db.Context.InstagramCredentials.SingleAsync();
        Assert.Equal("second-seed", row.SeedToken);
        Assert.Equal("from-second-seed", row.AccessToken);
    }

    [Fact]
    public async Task FacebookPageTokenIsUsedAsIssuedAndIsNotStored()
    {
        await using var db = await FreshDb();
        db.Context.InstagramCredentials.Add(new InstagramCredential
        {
            Id = InstagramCredential.SingletonId,
            SeedToken = "old-instagram-token",
            AccessToken = "refreshed-instagram-token",
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.Context.SaveChangesAsync();
        var handler = new QueueHandler("""{"access_token":"should-not-be-used","expires_in":100}""");
        var service = new InstagramTokenService(
            db.Context,
            new InstagramClient(new HttpClient(handler), Options.Create(new InstagramOptions())),
            Options.Create(new InstagramOptions
            {
                AccessToken = "page-token",
                Provider = "facebook",
                UserId = "17841436337009044"
            }),
            NullLogger<InstagramTokenService>.Instance,
            new ManualTimeProvider(DateTimeOffset.Parse("2026-12-03T00:00:00Z")));

        Assert.Equal("page-token", await service.PrepareAsync(default));
        Assert.Empty(handler.Paths);
        var row = await db.Context.InstagramCredentials.SingleAsync();
        Assert.Equal("refreshed-instagram-token", row.AccessToken);
        Assert.Equal("old-instagram-token", row.SeedToken);
    }

    [Fact]
    public async Task MissingTokenMakesNoRequestAndIgnoresAStoredToken()
    {
        await using var db = await FreshDb();
        db.Context.InstagramCredentials.Add(new InstagramCredential
        {
            Id = InstagramCredential.SingletonId,
            SeedToken = "old",
            AccessToken = "stored-token",
            UpdatedAt = DateTimeOffset.UtcNow
        });
        await db.Context.SaveChangesAsync();
        var handler = new QueueHandler();

        Assert.Null(await Service(db.Context, "", handler, new ManualTimeProvider(DateTimeOffset.UtcNow)).PrepareAsync(default));
        Assert.Empty(handler.Paths);
        Assert.Equal("stored-token", (await db.Context.InstagramCredentials.SingleAsync()).AccessToken);
    }

    private static InstagramTokenService Service(AppDbContext db, string token, QueueHandler handler, TimeProvider time) => new(
        db,
        new InstagramClient(new HttpClient(handler) { BaseAddress = new Uri("https://graph.instagram.com/") },
            Options.Create(new InstagramOptions { AccessToken = token })),
        Options.Create(new InstagramOptions { AccessToken = token }),
        NullLogger<InstagramTokenService>.Instance,
        time);

    private static async Task<DbHandle> FreshDb()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        return new DbHandle(connection, db);
    }

    private sealed class DbHandle(SqliteConnection connection, AppDbContext context) : IAsyncDisposable
    {
        public AppDbContext Context { get; } = context;
        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            await connection.DisposeAsync();
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset utc) : TimeProvider
    {
        public DateTimeOffset Utc { get; set; } = utc;
        public override DateTimeOffset GetUtcNow() => Utc;
    }

    private sealed class QueueHandler(params string[] replies) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Paths.Add(request.RequestUri!.PathAndQuery);
            var body = replies.Length == 0 ? "" : replies[Math.Min(Paths.Count - 1, replies.Length - 1)];
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
