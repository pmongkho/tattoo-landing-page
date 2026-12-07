using System.Text.RegularExpressions;
using dotnet_server._Data;
using dotnet_server._Integrations;
using dotnet_server._Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace dotnet_server._Services;

public partial class HomepagePinService(AppDbContext db, InstagramClient instagram, IOptions<InstagramOptions> options)
{
    public static bool TryNormalize(string? input, out string permalink, out string shortcode)
    {
        permalink = "";
        shortcode = "";
        if (string.IsNullOrWhiteSpace(input)) return false;
        var text = input.Trim();
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return false;
        if (uri.Host is not ("instagram.com" or "www.instagram.com")) return false;
        var match = ShortcodePattern().Match(uri.AbsolutePath);
        if (!match.Success) return false;
        shortcode = match.Groups["code"].Value;
        var kind = match.Groups["kind"].Value.Equals("p", StringComparison.OrdinalIgnoreCase) ? "p" : "reel";
        permalink = $"https://www.instagram.com/{kind}/{shortcode}/";
        return true;
    }

    public async Task<PinOutcome> PinAsync(string? rawPermalink, Stream? cover, CancellationToken ct)
    {
        if (!TryNormalize(rawPermalink, out var permalink, out var shortcode))
            return PinOutcome.Bad("Paste an Instagram post or Reel link.");
        var existing = await db.InstagramMedia.Where(x => x.Permalink.Contains(shortcode)).ToListAsync(ct);
        var match = existing.FirstOrDefault(x => PermalinkMatches(x.Permalink, shortcode));
        if (match is not null)
        {
            if (!match.Pinned) match.DisplayOrder = await NextOrderAsync(ct);
            match.Pinned = true;
            match.Visible = true;
            await db.SaveChangesAsync(ct);
            return PinOutcome.Pinned(match.Id, false);
        }

        PreparedPortfolioImage? prepared = null;
        if (cover is not null)
        {
            try { prepared = await PortfolioImageProcessor.PrepareAsync(cover, ct); }
            catch (InvalidPortfolioImageException ex) { return PinOutcome.Bad(ex.Message); }
        }
        else
        {
            try
            {
                var downloaded = await instagram.TryDownloadOembedThumbnailAsync(options.Value.AccessToken, permalink, ct);
                if (downloaded is { } file)
                    prepared = await PortfolioImageProcessor.PrepareAsync(new MemoryStream(file.Bytes), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (InvalidPortfolioImageException) { prepared = null; }
        }
        if (prepared is null)
            return PinOutcome.CoverRequired();

        var row = new InstagramMedia
        {
            Id = "pin-" + Guid.NewGuid().ToString("N"),
            Permalink = permalink,
            MediaType = "VIDEO",
            IsReel = permalink.Contains("/reel/", StringComparison.Ordinal),
            IsManual = true,
            Visible = true,
            Pinned = true,
            Caption = "",
            MediaUrl = permalink,
            CoverImage = prepared.Value.Bytes,
            CoverContentType = prepared.Value.ContentType,
            DisplayOrder = await NextOrderAsync(ct),
            SyncedAt = DateTimeOffset.UtcNow,
            PublishedAt = DateTimeOffset.UtcNow
        };
        db.InstagramMedia.Add(row);
        await db.SaveChangesAsync(ct);
        return PinOutcome.Pinned(row.Id, true);
    }

    public async Task<bool> ReorderAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        var pins = await db.InstagramMedia.Where(x => x.Pinned).ToListAsync(ct);
        if (ids.Count != pins.Count || ids.Distinct(StringComparer.Ordinal).Count() != pins.Count || pins.Any(x => !ids.Contains(x.Id)))
            return false;
        for (var i = 0; i < ids.Count; i++)
            pins.First(x => x.Id == ids[i]).DisplayOrder = i;
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<int> NextOrderAsync(CancellationToken ct) =>
        (await db.InstagramMedia.Where(x => x.Pinned).MaxAsync(x => (int?)x.DisplayOrder, ct) ?? -1) + 1;

    private static bool PermalinkMatches(string permalink, string shortcode) =>
        permalink.Contains("/" + shortcode + "/", StringComparison.Ordinal) ||
        permalink.EndsWith("/" + shortcode, StringComparison.Ordinal);

    [GeneratedRegex("^/(?<kind>p|reel|reels|tv)/(?<code>[A-Za-z0-9_-]+)/?$", RegexOptions.IgnoreCase)]
    private static partial Regex ShortcodePattern();
}

public readonly record struct PinOutcome(bool Ok, bool NeedsCover, string? Error, string? Id, bool Created)
{
    public static PinOutcome Bad(string error) => new(false, false, error, null, false);
    public static PinOutcome CoverRequired() => new(false, true, "Instagram did not return this post. Upload a cover image.", null, false);
    public static PinOutcome Pinned(string id, bool created) => new(true, false, null, id, created);
}
