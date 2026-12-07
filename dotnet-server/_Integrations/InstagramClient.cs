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
        const string fields = "id,caption,alt_text,like_count,media_type,media_product_type,media_url,thumbnail_url,permalink,timestamp,children{id,media_type,media_url,thumbnail_url}";
        var result = new List<InstagramMedia>();
        string? after = null;
        // Walk the media edge until it ends. Never follow a remote next URL.
        // The cap only stops a cursor that never clears.
        for (var page = 0; page < 50 && result.Count < 5000; page++)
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
                var altText = Text(post, "alt_text");
                var permalink = Text(post, "permalink");
                var likes = Int(post, "like_count");
                var published = DateTimeOffset.Parse(Text(post, "timestamp"), System.Globalization.CultureInfo.InvariantCulture);
                if (Text(post, "media_type") == "CAROUSEL_ALBUM" && post.TryGetProperty("children", out var children))
                    AddCarousel(post, children, caption, altText, permalink, published, likes);
                else Add(post, caption, altText, permalink, published, likes, Text(post, "media_product_type") == "REELS");
            }
            after = null;
            if (json.RootElement.TryGetProperty("paging", out var paging) && paging.TryGetProperty("next", out _) &&
                paging.TryGetProperty("cursors", out var cursors) && cursors.TryGetProperty("after", out var cursor))
                after = cursor.GetString();
            if (string.IsNullOrEmpty(after)) break;
        }
        return result;

        void AddCarousel(JsonElement post, JsonElement children, string caption, string altText, string permalink, DateTimeOffset published, int? likes)
        {
            var id = Text(post, "id");
            string? cover = null;
            string? thumb = null;
            foreach (var child in children.GetProperty("data").EnumerateArray())
            {
                var mediaUrl = Text(child, "media_url");
                var thumbUrl = Text(child, "thumbnail_url");
                if (IsHttps(thumbUrl)) thumb ??= thumbUrl;
                if (Text(child, "media_type") != "VIDEO" && IsHttps(mediaUrl)) { cover = mediaUrl; break; }
                if (cover is null && IsHttps(mediaUrl)) cover = mediaUrl;
            }
            cover ??= thumb;
            if (string.IsNullOrEmpty(id) || cover is null || !IsHttps(cover)) return;
            result.Add(new InstagramMedia { Id = id, MediaUrl = cover, ThumbnailUrl = cover == thumb ? thumb : null,
                MediaType = "CAROUSEL_ALBUM", IsPortrait = PortraitClassifier.IsPortrait(caption, altText),
                LikeCount = likes, Caption = caption, Permalink = IsHttps(permalink) ? permalink : "", PublishedAt = published });
        }

        void Add(JsonElement media, string caption, string altText, string permalink, DateTimeOffset published, int? likes, bool isReel = false)
        {
            var id = Text(media, "id");
            if (string.IsNullOrEmpty(id)) return;
            var type = Text(media, "media_type");
            var video = type == "VIDEO" || isReel;
            var mediaUrl = IsHttps(Text(media, "media_url")) ? Text(media, "media_url") : null;
            var thumbnail = IsHttps(Text(media, "thumbnail_url")) ? Text(media, "thumbnail_url") : null;
            // Reels, especially boosted ones, often omit media_url and only send thumbnail_url.
            if (video)
            {
                if (thumbnail is null && mediaUrl is null) return;
            }
            else if (mediaUrl is null)
                return;
            var childAlt = Text(media, "alt_text");
            result.Add(new InstagramMedia { Id = id, MediaUrl = mediaUrl ?? thumbnail!,
                ThumbnailUrl = thumbnail,
                IsReel = isReel, IsPortrait = PortraitClassifier.IsPortrait(caption, string.IsNullOrEmpty(childAlt) ? altText : childAlt),
                LikeCount = likes, MediaType = string.IsNullOrEmpty(type) ? "VIDEO" : type, Caption = caption,
                Permalink = IsHttps(permalink) ? permalink : "", PublishedAt = published });
        }
    }

    // Views require instagram_manage_insights. A denial is reported once so sync can keep like counts.
    public async Task<(bool Denied, int? Value)> TryGetViewsAsync(string accessToken, string mediaId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(accessToken) || !System.Text.RegularExpressions.Regex.IsMatch(mediaId, @"^\d{5,32}$"))
            return (false, null);
        var version = options.Value.ApiVersion?.Trim() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^v\d+\.\d+$")) return (false, null);
        var path = options.Value.UsesFacebookLogin()
            ? $"https://graph.facebook.com/{version}/{mediaId}/insights?metric=views"
            : $"{version}/{mediaId}/insights?metric=views";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var error = await InstagramGraphException.FromResponseAsync(response, ct);
            var denied = error.TokenRejected || error.StatusCode is HttpStatusCode.BadRequest || error.GraphCode is 10 or 100 or 200;
            return (denied, null);
        }
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (!json.RootElement.TryGetProperty("data", out var data)) return (false, null);
        foreach (var metric in data.EnumerateArray())
        {
            if (metric.TryGetProperty("total_value", out var total) && total.TryGetProperty("value", out var totalValue) && totalValue.TryGetInt32(out var totalCount))
                return (false, totalCount);
            if (metric.TryGetProperty("values", out var values))
                foreach (var value in values.EnumerateArray())
                    if (value.TryGetProperty("value", out var count) && count.TryGetInt32(out var views))
                        return (false, views);
        }
        return (false, null);
    }

    public async Task<(byte[] Bytes, string ContentType)?> FetchProfilePictureAsync(string? accessToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(accessToken)) return null;
        var version = options.Value.ApiVersion?.Trim() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^v\d+\.\d+$")) return null;
        var facebook = options.Value.UsesFacebookLogin();
        var userId = options.Value.UserId?.Trim() ?? "";
        var path = facebook
            ? $"https://graph.facebook.com/{version}/{userId}?fields=profile_picture_url"
            : $"{version}/me?fields=profile_picture_url";
        if (facebook && !System.Text.RegularExpressions.Regex.IsMatch(userId, @"^\d{5,32}$")) return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var pictureUrl = Text(json.RootElement, "profile_picture_url");
        if (!IsHttps(pictureUrl)) return null;
        return await DownloadImageAsync(pictureUrl, ct, 0);
    }

    public async Task<(byte[] Bytes, string ContentType)?> TryDownloadOembedThumbnailAsync(string? accessToken, string permalink, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(accessToken) || !IsHttps(permalink)) return null;
        var version = options.Value.ApiVersion?.Trim() ?? "";
        if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^v\d+\.\d+$")) return null;
        var path = $"https://graph.facebook.com/{version}/instagram_oembed?url={Uri.EscapeDataString(permalink)}&omitscript=true";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var thumbnail = Text(json.RootElement, "thumbnail_url");
        if (!IsHttps(thumbnail)) return null;
        return await DownloadImageAsync(thumbnail, ct, 0);
    }

    private async Task<(byte[] Bytes, string ContentType)?> DownloadImageAsync(string url, CancellationToken ct, int hops)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (hops < 1 && (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location)
        {
            var next = location.IsAbsoluteUri ? location : new Uri(new Uri(url), location);
            if (IsHttps(next.AbsoluteUri)) return await DownloadImageAsync(next.AbsoluteUri, ct, hops + 1);
        }
        if (!response.IsSuccessStatusCode) return null;
        var type = response.Content.Headers.ContentType?.MediaType ?? "";
        if (type is not ("image/jpeg" or "image/png" or "image/webp")) type = "image/jpeg";
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > 2_000_000) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.Length == 0 ? null : (buffer.ToArray(), type);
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
    private static int? Int(JsonElement value, string key) =>
        value.TryGetProperty(key, out var property) && property.TryGetInt32(out var number) ? number : null;
    private static bool IsHttps(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == "https";
}
