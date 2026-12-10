using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using dotnet_server._Models;
using dotnet_server._Services;
using Microsoft.Extensions.Options;

namespace dotnet_server._Integrations;

public class InstagramOptions
{
    public const string CurrentApiVersion = "v27.0";

    public string AccessToken { get; set; } = "";
    public string ApiVersion { get; set; } = CurrentApiVersion;
    public int SyncMinutes { get; set; } = 30;
    // Off by default so a homepage that shows the curated portfolio does not call Graph.
    public bool SyncEnabled { get; set; }
    // "facebook" uses Instagram API with Facebook Login on graph.facebook.com.
    // "instagram" uses Instagram API with Instagram Login on graph.instagram.com.
    // Empty selects facebook when UserId is set, and instagram otherwise.
    public string Provider { get; set; } = "";
    public string UserId { get; set; } = "";

    public bool UsesFacebookLogin()
    {
        var provider = Provider?.Trim() ?? "";
        if (provider.Equals("facebook", StringComparison.OrdinalIgnoreCase)) return true;
        if (provider.Equals("instagram", StringComparison.OrdinalIgnoreCase)) return false;
        if (provider.Length == 0) return !string.IsNullOrWhiteSpace(UserId);
        throw new InvalidOperationException("Instagram__Provider must be facebook or instagram.");
    }
}

public sealed class InstagramGraphException : HttpRequestException
{
    public InstagramGraphException(int statusCode, int? graphCode)
        : base($"Instagram returned HTTP {statusCode}.", null, (HttpStatusCode)statusCode)
    {
        GraphCode = graphCode;
    }

    public int? GraphCode { get; }
    // 190 is the Graph OAuth error for an invalid or expired token. 102, 463, and 467 are session failures.
    public bool TokenRejected => StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || GraphCode is 102 or 190 or 463 or 467;

    public static async Task<InstagramGraphException> FromResponseAsync(HttpResponseMessage response, CancellationToken ct)
    {
        int? code = null;
        try
        {
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (json.RootElement.TryGetProperty("error", out var error) &&
                error.TryGetProperty("code", out var codeProperty) &&
                codeProperty.TryGetInt32(out var parsed))
                code = parsed;
        }
        catch (OperationCanceledException) { throw; }
        catch { /* The body can echo the token. Keep only the numeric Graph code. */ }
        return new InstagramGraphException((int)response.StatusCode, code);
    }
}