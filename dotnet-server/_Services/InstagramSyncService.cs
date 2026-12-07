using dotnet_server._Controllers;
using dotnet_server._Data;
using dotnet_server._Integrations;
using dotnet_server._Models;
using Microsoft.EntityFrameworkCore;

namespace dotnet_server._Services;

public class InstagramSyncService(AppDbContext db, InstagramClient instagram, InstagramTokenService tokens,
    ILogger<InstagramSyncService> logger)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public async Task<int> SyncAsync(CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var token = await tokens.PrepareAsync(ct);
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Instagram is not configured.");
            // Fetch the complete batch first so an upstream failure preserves the last successful gallery.
            var incoming = await instagram.FetchAsync(token, ct);
            var existing = await db.InstagramMedia.ToDictionaryAsync(x => x.Id, ct);
            foreach (var item in incoming.DistinctBy(x => x.Id))
            {
                if (!existing.TryGetValue(item.Id, out var saved))
                {
                    saved = item;
                    db.InstagramMedia.Add(saved);
                    existing.Add(item.Id, saved);
                }
                saved.MediaUrl = item.MediaUrl;
                saved.ThumbnailUrl = item.ThumbnailUrl;
                saved.Caption = item.Caption;
                saved.Permalink = item.Permalink;
                saved.MediaType = item.MediaType;
                saved.IsReel = item.IsReel;
                saved.IsPortrait = item.IsPortrait;
                saved.LikeCount = item.LikeCount;
                saved.PublishedAt = item.PublishedAt;
                saved.SyncedAt = DateTimeOffset.UtcNow;
                // Preserve visibility, the feature flag, portrait override, and order across syncs.
            }
            await db.SaveChangesAsync(ct);
            await SaveViewCountsAsync(token, ct);
            await SaveProfilePictureAsync(token, ct);
            return incoming.Count;
        }
        finally { Gate.Release(); }
    }

    private async Task SaveViewCountsAsync(string token, CancellationToken ct)
    {
        var candidates = await db.InstagramMedia.Where(x => x.Visible).ToListAsync(ct);
        var shown = candidates
            .OrderByDescending(x => x.LikeCount.HasValue)
            .ThenByDescending(x => x.LikeCount ?? 0)
            .ThenByDescending(x => x.PublishedAt)
            .Take(InstagramController.PublicGalleryLimit);
        foreach (var item in shown)
        {
            try
            {
                var views = await instagram.TryGetViewsAsync(token, item.Id, ct);
                if (views.Denied)
                {
                    logger.LogWarning("Instagram view counts need the instagram_manage_insights permission. Like counts are shown when Instagram returns them.");
                    return;
                }
                if (views.Value is int count) item.ViewCount = count;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Instagram view counts were not updated.");
                return;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private async Task SaveProfilePictureAsync(string token, CancellationToken ct)
    {
        try
        {
            var picture = await instagram.FetchProfilePictureAsync(token, ct);
            if (picture is null) return;
            var row = await db.InstagramProfiles.FindAsync([InstagramProfile.SingletonId], ct);
            if (row is null)
            {
                row = new InstagramProfile { Id = InstagramProfile.SingletonId };
                db.InstagramProfiles.Add(row);
            }
            row.Image = picture.Value.Bytes;
            row.ContentType = picture.Value.ContentType;
            row.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Instagram profile picture was not updated. The previous picture was kept.");
        }
    }
}
