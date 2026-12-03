using System.Text.Json;
using dotnet_server._Data;
using dotnet_server._Integrations;
using dotnet_server._Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace dotnet_server._Services;

public class InstagramTokenService(
    AppDbContext db,
    InstagramClient instagram,
    IOptions<InstagramOptions> options,
    ILogger<InstagramTokenService> logger,
    TimeProvider time)
{
    public const int RefreshWithinDays = 10;

    // Returns the token to use for Graph calls. Refreshes a long-lived token when it is due and
    // stores the replacement in PostgreSQL. A failed refresh keeps the previous token.
    public async Task<string?> PrepareAsync(CancellationToken ct)
    {
        var configured = options.Value.AccessToken?.Trim() ?? "";
        if (configured.Length == 0) return null;

        // A Page token from Instagram API with Facebook Login does not expire.
        // Never exchange it at graph.instagram.com and never replace the environment value.
        if (options.Value.UsesFacebookLogin())
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(options.Value.UserId?.Trim() ?? "", @"^\d{5,32}$"))
                throw new InvalidOperationException("Instagram__UserId must be the numeric Instagram Business account id.");
            return configured;
        }

        var now = time.GetUtcNow();
        var row = await db.InstagramCredentials.FindAsync([InstagramCredential.SingletonId], ct);
        if (row is null || row.SeedToken != configured)
        {
            if (row is null)
            {
                row = new InstagramCredential { Id = InstagramCredential.SingletonId };
                db.InstagramCredentials.Add(row);
            }
            row.SeedToken = configured;
            row.AccessToken = configured;
            row.ExpiresAt = null;
            row.LastAttemptAt = null;
            row.UpdatedAt = now;
        }

        if (!IsDue(row, now)) return row.AccessToken;

        row.LastAttemptAt = now;
        try
        {
            var refreshed = await instagram.RefreshAsync(row.AccessToken, ct);
            row.AccessToken = refreshed.AccessToken;
            row.ExpiresAt = now.AddSeconds(refreshed.ExpiresIn);
            row.UpdatedAt = now;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or JsonException)
        {
            // Do not include the exception: HttpClient messages can contain the request URI and token.
            logger.LogWarning("Instagram token refresh failed. The current token and saved gallery were kept.");
        }

        await db.SaveChangesAsync(ct);
        return row.AccessToken;
    }

    private static bool IsDue(InstagramCredential row, DateTimeOffset now)
    {
        if (row.LastAttemptAt is null) return true;
        if (row.ExpiresAt is { } expires && expires > now.AddDays(RefreshWithinDays)) return false;
        if (row.ExpiresAt is not null) return row.LastAttemptAt <= now.AddHours(-6);
        return row.LastAttemptAt <= now.AddHours(-24);
    }
}
