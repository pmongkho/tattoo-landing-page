using dotnet_server._Data;
using dotnet_server._Integrations;
using dotnet_server._Models;
using dotnet_server._Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace dotnet_server._Controllers;

[ApiController]
[Route("api/portfolio")]
public class InstagramController(AppDbContext db, IOptions<InstagramOptions> options, InstagramSyncService sync,
    HomepagePinService pins, ILogger<InstagramController> logger) : ControllerBase
{
    public const int PublicGalleryLimit = 10;

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        // Short browser cache. Instagram itself is only called by the background sync, not by visitors.
        if (string.IsNullOrWhiteSpace(options.Value.AccessToken))
            return EmptyGallery();

        try
        {
            // Pinned posts stay first, in the owner's order. The other slots are the most liked.
            // Hidden posts are excluded. Portrait flags are not used for this grid.
            var rows = await db.InstagramMedia.AsNoTracking().Where(x => x.Visible).ToListAsync(ct);
            var tiles = rows
                .GroupBy(x => string.IsNullOrWhiteSpace(x.Permalink) ? x.Id : x.Permalink)
                .Select(ToTile)
                .ToList();
            var pinned = tiles.Where(x => x.Pinned).OrderBy(x => x.DisplayOrder).ThenBy(x => x.Id);
            var liked = tiles.Where(x => !x.Pinned)
                .OrderByDescending(x => x.LikeCount.HasValue)
                .ThenByDescending(x => x.LikeCount ?? 0)
                .ThenByDescending(x => x.PublishedAt).ThenBy(x => x.Id);
            var items = pinned.Concat(liked).Take(PublicGalleryLimit)
                .Select(x => new
                {
                    x.Id,
                    imageUrl = x.CoverImage is { Length: > 0 }
                        ? $"/api/portfolio/media/{Uri.EscapeDataString(x.Id)}/cover"
                        : DisplayImage(x.MediaType, x.MediaUrl, x.ThumbnailUrl),
                    x.MediaType,
                    x.IsReel,
                    title = Title(x.Caption),
                    x.Caption,
                    x.Permalink,
                    x.Pinned,
                    x.LikeCount,
                    x.ViewCount
                });
            Response.Headers.CacheControl = "public, max-age=60";
            return Ok(new { enabled = true, items });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Portfolio gallery could not be read. Returning an empty gallery so the site can show the built-in photos.");
            return EmptyGallery();
        }
    }

    private static InstagramMedia ToTile(IGrouping<string, InstagramMedia> group)
    {
        var pinned = group.Any(x => x.Pinned);
        var cover = group.OrderByDescending(x => x.MediaType == "CAROUSEL_ALBUM")
            .ThenBy(x => x.PublishedAt).ThenBy(x => x.Id).First();
        var carousel = group.Count() > 1 || cover.MediaType == "CAROUSEL_ALBUM";
        return new InstagramMedia
        {
            Id = cover.Id,
            MediaUrl = cover.MediaUrl,
            ThumbnailUrl = cover.ThumbnailUrl,
            MediaType = carousel ? "CAROUSEL_ALBUM" : cover.MediaType,
            IsReel = !carousel && group.Any(x => x.IsReel || x.MediaType == "VIDEO"),
            Caption = group.OrderByDescending(x => x.Caption.Length).First().Caption,
            Permalink = cover.Permalink,
            Pinned = pinned,
            PublishedAt = group.Max(x => x.PublishedAt),
            DisplayOrder = group.Where(x => x.Pinned).Select(x => (int?)x.DisplayOrder).Min() ?? group.Min(x => x.DisplayOrder),
            CoverImage = group.Select(x => x.CoverImage).FirstOrDefault(x => x is { Length: > 0 }),
            LikeCount = MaxCount(group.Select(x => x.LikeCount)),
            ViewCount = MaxCount(group.Select(x => x.ViewCount))
        };
    }

    private static int? MaxCount(IEnumerable<int?> values)
    {
        int? best = null;
        foreach (var value in values)
            if (value is int count && (best is null || count > best)) best = count;
        return best;
    }

    private IActionResult EmptyGallery()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(new { enabled = false, items = Array.Empty<object>() });
    }

    [HttpGet("avatar")]
    public async Task<IActionResult> Avatar(CancellationToken ct)
    {
        var profile = await db.InstagramProfiles.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == InstagramProfile.SingletonId, ct);
        if (profile is null || profile.Image.Length == 0) return NotFound();
        Response.Headers.CacheControl = "public, max-age=3600";
        return File(profile.Image, string.IsNullOrWhiteSpace(profile.ContentType) ? "image/jpeg" : profile.ContentType);
    }

    [HttpGet("reels")]
    public async Task<IActionResult> Reels(CancellationToken ct)
    {
        var items = await db.InstagramMedia.AsNoTracking()
            .Where(x => x.Visible && x.IsReel && x.MediaType == "VIDEO")
            .OrderByDescending(x => x.PublishedAt).ThenBy(x => x.Id).Take(10)
            .Select(x => new { x.Id, imageUrl = x.ThumbnailUrl, x.MediaUrl,
                title = x.Caption == "" ? "Reel by Wo Hu" : x.Caption, x.Permalink })
            .ToListAsync(ct);
        return Ok(items);
    }

    [Authorize(Roles = "Admin")]
    [HttpGet("manage")]
    public async Task<IActionResult> Manage(CancellationToken ct)
    {
        return Ok(new { configured = !string.IsNullOrWhiteSpace(options.Value.AccessToken), items = await db.InstagramMedia.AsNoTracking()
            .OrderByDescending(x => x.Pinned).ThenBy(x => x.DisplayOrder).ThenByDescending(x => x.PublishedAt).ThenBy(x => x.Id).ToListAsync(ct) });
    }

    [Authorize(Roles = "Admin")]
    [HttpPatch("manage/{id}")]
    public async Task<IActionResult> Update(string id, GallerySettings settings, CancellationToken ct)
    {
        var item = await db.InstagramMedia.FindAsync([id], ct);
        if (item is null) return NotFound();
        item.Visible = settings.Visible;
        item.Pinned = settings.Pinned;
        item.DisplayOrder = settings.DisplayOrder;
        item.PortraitOverride = settings.PortraitOverride;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("media/{id}/cover")]
    public async Task<IActionResult> Cover(string id, CancellationToken ct)
    {
        var row = await db.InstagramMedia.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(x => new { x.CoverImage, x.CoverContentType })
            .FirstOrDefaultAsync(ct);
        if (row?.CoverImage is not { Length: > 0 }) return NotFound();
        Response.Headers.CacheControl = "public, max-age=86400";
        return File(row.CoverImage, string.IsNullOrWhiteSpace(row.CoverContentType) ? "image/webp" : row.CoverContentType);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("manage/pin")]
    [RequestSizeLimit(20_000_000)]
    public async Task<IActionResult> Pin([FromForm] string? permalink, [FromForm] IFormFile? cover, CancellationToken ct)
    {
        await using var stream = cover?.OpenReadStream();
        var outcome = await pins.PinAsync(permalink, stream, ct);
        if (outcome.Ok) return Ok(new { id = outcome.Id, created = outcome.Created });
        return Problem(outcome.Error, statusCode: outcome.NeedsCover ? 422 : 400);
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("manage/pins/order")]
    public async Task<IActionResult> OrderPins(PinOrderRequest request, CancellationToken ct)
    {
        if (request.Ids is null || !await pins.ReorderAsync(request.Ids, ct))
            return Problem("Send every pinned post id, once.", statusCode: 400);
        return NoContent();
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("sync")]
    public async Task<IActionResult> Sync(CancellationToken ct)
    {
        if (!options.Value.SyncEnabled)
            return Problem("Instagram sync is off. Set Instagram__SyncEnabled=true to turn it on.", statusCode: 503);
        if (string.IsNullOrWhiteSpace(options.Value.AccessToken))
            return Problem(options.Value.UsesFacebookLogin()
                ? "Set Instagram__AccessToken and Instagram__UserId on the backend, then restart it."
                : "Set Instagram__AccessToken on the backend, then restart it.", statusCode: 503);
        try { return Ok(new { synced = await sync.SyncAsync(ct) }); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { return Problem("Instagram sync failed. Check the server token, permissions, API version and network access. Your saved gallery is unchanged.", statusCode: 502); }
    }

    public record GallerySettings(bool Visible, bool Pinned, int DisplayOrder, bool? PortraitOverride);
    public record PinOrderRequest(string[] Ids);

    // Video files are not used as <img> sources. Cover images and thumbnails are.
    internal static string? DisplayImage(string mediaType, string mediaUrl, string? thumbnailUrl)
    {
        if (mediaType == "VIDEO") return ImageAddress(thumbnailUrl);
        return ImageAddress(thumbnailUrl) ?? ImageAddress(mediaUrl);
    }

    private static string? ImageAddress(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https") return null;
        var path = uri.AbsolutePath;
        if (path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".mov", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".webm", StringComparison.OrdinalIgnoreCase))
            return null;
        return url;
    }

    private static string Title(string caption)
    {
        var text = string.IsNullOrWhiteSpace(caption) ? "Tattoo by Wo Hu" : caption.Trim().Replace("\r", " ").Replace("\n", " ");
        return text.Length <= 140 ? text : text[..137] + "...";
    }
}
