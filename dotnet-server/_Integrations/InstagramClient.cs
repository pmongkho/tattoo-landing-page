using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using dotnet_server._Models;
using Microsoft.Extensions.Options;

namespace dotnet_server._Integrations;

public class InstagramOptions
{
    public const string CurrentApiVersion = "v27.0";

    public string AccessToken { get; set; } = "";
    public string ApiVersion { get; set; } = CurrentApiVersion;
    public int SyncMinutes { get; set; } = 30;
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

public class InstagramClient(HttpClient http, IOptions<InstagramOptions> options)
{
    public Task<IReadOnlyList<InstagramMedia>> FetchAsync(CancellationToken ct) =>
        FetchAsync(options.Value.AccessToken, ct);

    public async Task<IReadOnlyList<InstagramMedia>> FetchAsync(string? accessToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            throw new InvalidOperationException("Instagram is not configured.");
        var version = options.Value.ApiVersion?.Trim() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^v\d+\.\d+$"))
            throw new InvalidOperationException("Invalid Instagram API version.");
        var facebook = options.Value.UsesFacebookLogin();
        var userId = options.Value.UserId?.Trim() ?? "";
        if (facebook && !System.Text.RegularExpressions.Regex.IsMatch(userId, @"^\d{5,32}$"))
            throw new InvalidOperationException("Instagram__UserId must be the numeric Instagram Business account id.");
        const string fields = "id,caption,media_type,media_product_type,media_url,thumbnail_url,permalink,timestamp,children{id,media_type,media_url,thumbnail_url}";
        var result = new List<InstagramMedia>();
        string? after = null;
        // Bounded pagination: synchronize up to 500 recent posts. Never follow a remote next URL.
        for (var page = 0; page < 5; page++)
        {
            // Facebook Login reads /{ig-user-id}/media on graph.facebook.com. Page tokens are not discovered via me/accounts.
            var path = facebook
                ? $"https://graph.facebook.com/{version}/{userId}/media?fields={fields}&limit=100"
                : $"{version}/me/media?fields={fields}&limit=100";
            if (after is not null) path += "&after=" + Uri.EscapeDataString(after);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            // Bearer header keeps the token out of the URL, logs, and Referer.
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await http.SendAsync(request, ct);
            // Do not log Meta response bodies or request URLs: they can contain credentials.
            if (!response.IsSuccessStatusCode)
                throw await InstagramGraphException.FromResponseAsync(response, ct);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            foreach (var post in json.RootElement.GetProperty("data").EnumerateArray())
            {
                var caption = Text(post, "caption");
                var permalink = Text(post, "permalink");
                var published = DateTimeOffset.Parse(Text(post, "timestamp"), System.Globalization.CultureInfo.InvariantCulture);
                if (Text(post, "media_type") == "CAROUSEL_ALBUM" && post.TryGetProperty("children", out var children))
                    foreach (var child in children.GetProperty("data").EnumerateArray())
                        Add(child, caption, permalink, published);
                else Add(post, caption, permalink, published, Text(post, "media_product_type") == "REELS");
            }
            after = null;
            if (json.RootElement.TryGetProperty("paging", out var paging) && paging.TryGetProperty("next", out _) &&
                paging.TryGetProperty("cursors", out var cursors) && cursors.TryGetProperty("after", out var cursor))
                after = cursor.GetString();
            if (string.IsNullOrEmpty(after)) break;
        }
        return result;

        void Add(JsonElement media, string caption, string permalink, DateTimeOffset published, bool isReel = false)
        {
            var url = Text(media, "media_url");
            var id = Text(media, "id");
            if (string.IsNullOrEmpty(id) || !IsHttps(url)) return;
            var thumbnail = Text(media, "thumbnail_url");
            result.Add(new InstagramMedia { Id = id, MediaUrl = url,
                ThumbnailUrl = IsHttps(thumbnail) ? thumbnail : null,
                IsReel = isReel, MediaType = Text(media, "media_type"), Caption = caption,
                Permalink = IsHttps(permalink) ? permalink : "", PublishedAt = published });
        }
    }
    // Long-lived tokens last about 60 days. Meta requires the token in the query string for this call.
    // Callers must not log the request URI. Redirects are disabled on this client so the token is not forwarded.
    public async Task<(string AccessToken, int ExpiresIn)> RefreshAsync(string accessToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(accessToken))
            throw new InvalidOperationException("Instagram is not configured.");
        try
        {
            var path = "refresh_access_token?grant_type=ig_refresh_token&access_token=" + Uri.EscapeDataString(accessToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                throw await InstagramGraphException.FromResponseAsync(response, ct);
            using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var token = json.RootElement.TryGetProperty("access_token", out var tokenProperty) ? tokenProperty.GetString() : null;
            var expires = json.RootElement.TryGetProperty("expires_in", out var expiresProperty) && expiresProperty.TryGetInt32(out var seconds) ? seconds : 0;
            if (string.IsNullOrWhiteSpace(token) || expires <= 0)
                throw new HttpRequestException("Instagram token refresh returned an incomplete response.");
            return (token, expires);
        }
        catch (OperationCanceledException) { throw; }
        catch (HttpRequestException) { throw; }
        catch (InvalidOperationException) { throw; }
        catch
        {
            throw new HttpRequestException("Instagram token refresh could not be completed.");
        }
    }

    private static string Text(JsonElement value, string key) => value.TryGetProperty(key, out var property) ? property.GetString() ?? "" : "";
    private static bool IsHttps(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https";
}
