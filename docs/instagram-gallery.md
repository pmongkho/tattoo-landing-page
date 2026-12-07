# Instagram gallery setup

The homepage section **The Work** is a grid of up to 30 visible posts that are featured or classified as portraits. Photos display as photos. Each image inside a carousel is its own card and links back to the original post. Reels and videos show Instagram's cover image, a play badge, and a link to the post. The video file is not embedded, because those URLs expire and are large.

The footer links to [@wohu.tattoo](https://instagram.com/wohu.tattoo). The API does not look up a profile by handle. It reads the account selected by the server token.

The homepage grid matches an Instagram profile grid: three columns, hairline gaps, and 3:4 tiles. `GET /api/portfolio` returns 10 posts. Pinned posts come first, in the order set on the Instagram grid admin page. The remaining slots are the most-liked unpinned posts. Posts with the same like count, and posts with no `like_count`, follow newest first. A post with no like count never takes a slot ahead of a post that has one. A pasted Instagram link that Graph does not return can still be pinned with an uploaded cover; that cover is stored as WebP in Postgres and the tile links to the post. `HomepagePins` adds the cover columns. Set `Database__ApplyMigrations=true` for one deploy after this is merged, then turn it off. The curated `/portfolio` page uses the same `.work-grid` and `.work-tile` styles and is a separate gallery. Clearing Visible in `/admin/media` hides a post. Sync reads the Graph `/media` edge newest-first and follows the paging cursor until it ends. Like counts are copied on every sync, about every 30 minutes. A Reel or video that has `thumbnail_url` but no `media_url` is still stored, and the homepage tile uses that thumbnail. A video file is never used as the image. A carousel uses the first child image. Instagram does not provide view counts without `instagram_manage_insights`; the grid shows `like_count` from the media request when that permission is missing, and `views` from `/{media-id}/insights?metric=views` when the token allows it. Instagram Graph API v27 does not expose pinned posts or a portrait label. Classification reads the caption and `alt_text` for words such as portrait, face, realism, or “image of a person.” The feature checkbox and the portrait override are kept across syncs. The profile photo is downloaded during sync and served from `GET /api/portfolio/avatar`, because `profile_picture_url` expires.

`PortraitGridAndAvatar` adds `IsPortrait`, `PortraitOverride`, and `InstagramProfiles`. `InstagramMediaCounts` adds nullable `LikeCount` and `ViewCount`. Neither drops existing rows. Set `Database__ApplyMigrations=true` for one Render deploy after the counts migration is merged, then turn it off.

If the backend token is missing or `GET /api/portfolio` fails, the page keeps the built-in photos at `angular-client/src/assets/images/portfolio/tattoo-01.jpeg` through `tattoo-10.jpeg`. When Instagram is connected, the grid shows only the filtered posts, even if that list is empty. A saved browser-only portfolio in the media dashboard overrides the built-in photos on that browser until a connected response arrives.

## Facebook Login (Wo Hu)

Use this mode. Meta would not connect the Wo Hu business portfolio to **Instagram API with Instagram Login** (new-device verification never starts, and that product requires a portfolio connection). **Instagram API with Facebook Login** issues a Page access token that can read the Instagram Business account through `graph.facebook.com`.

The Facebook Page is owned by the business portfolio, so `GET /me/accounts` returns an empty list. The sync does not call `me/accounts`. It calls the Instagram user id directly:

`GET https://graph.facebook.com/v27.0/17841436337009044/media?fields=id,caption,alt_text,like_count,media_type,media_product_type,media_url,thumbnail_url,permalink,timestamp,children{id,media_type,media_url,thumbnail_url}`

The token is sent as a Bearer header, not in the URL.

Known account ids:

| What | Value | Environment variable |
| --- | --- | --- |
| Instagram Business account (@wohu.tattoo) | `17841436337009044` | `Instagram__UserId` |
| Facebook Page id (wohu.tattoo) | `698375506694543` | none |

The Page token's debugger expiry is **Never**. Scopes: `pages_show_list`, `instagram_basic`, `pages_read_engagement`, `public_profile`. Official reference: https://developers.facebook.com/docs/instagram-platform/instagram-graph-api/reference/ig-user/media

### Render API environment

Set these on the Render API service only. Do not put the token on Vercel, in Angular, or in Git. Restart the API after saving.

| Name | Value |
| --- | --- |
| `Instagram__Provider` | `facebook` |
| `Instagram__UserId` | `17841436337009044` |
| `Instagram__AccessToken` | The Page access token. `INSTAGRAM_ACCESS_TOKEN` is used only when this variable is empty. |
| `Instagram__ApiVersion` | `v27.0` |
| `Instagram__SyncMinutes` | `30` (optional; minimum 5, maximum 1440) |

A blank `Instagram__Provider` with `Instagram__UserId` set also selects Facebook Login. `Instagram__Provider=instagram` forces Instagram Login even if a user id is present.

Facebook Login does not call `https://graph.instagram.com/refresh_access_token` and does not write the token into `InstagramCredentials`. The environment value stays the token that is sent to Graph. When Meta rejects it (HTTP 401 or 403, or Graph error 190, 102, 463, or 467), the log names the HTTP status, the Graph error code, and the Instagram user id. The saved posts stay. The homepage keeps showing those posts, or the 10 built-in photos when the cache is empty. Create a new Page token and update `Instagram__AccessToken`.

## Instagram Login

This mode remains available for an app that can use **Instagram API with Instagram Login** and the `instagram_business_basic` permission. It calls `https://graph.instagram.com/v27.0/me/media` with a long-lived Instagram user token.

Leave `Instagram__Provider` empty and leave `Instagram__UserId` empty, or set `Instagram__Provider=instagram`. Set `Instagram__AccessToken` to the long-lived user token. Guide: https://developers.facebook.com/docs/instagram-platform/instagram-api-with-instagram-login/

Long-lived Instagram user tokens expire in about 60 days. This mode refreshes them with `GET https://graph.instagram.com/refresh_access_token?grant_type=ig_refresh_token` while they are still valid. The token is in that query string for that one call. The API does not log the URL, does not follow redirects, and does not return the token to the browser. The replacement is stored in `InstagramCredentials`. The environment variable remains the seed: change it and the API switches to the new token.

Refresh runs inside sync:

- The first time a seed token is seen, the API tries to refresh it and records the expiry.
- While expiry is unknown, it tries again at most once a day.
- Once expiry is known, it waits until the token is within 10 days of expiry, then tries at most every 6 hours.
- A failed refresh keeps the previous token and the saved posts.
- A fully expired token cannot be refreshed. Generate a new long-lived token and update `Instagram__AccessToken`.

Keep a single API instance so two servers do not refresh the same token at once. This refresh path is skipped entirely in Facebook Login mode.

## Database

Cached posts live in `InstagramMedia`. `InstagramCredentials` stores a refreshed Instagram Login token only. Public and admin JSON never include either secret.

Migrations do **not** run on startup unless `Database__ApplyMigrations=true`. The committed default is `false`. Facebook Login does not read or write `InstagramCredentials`, so the `InstagramTokenStore` migration is not required for the Wo Hu Facebook setup. The cache still needs the earlier `InstagramMedia` table. If that table is already on the Render database, do not turn on automatic migrations for this change.

To apply pending migrations yourself:

```bash
dotnet ef database update --project dotnet-server
```

On Render, `Database__ApplyMigrations=true` for one deploy does the same thing. Turn it off again afterward if that is your usual process.

## Choose what is visible

1. Log in at `/admin/login`.
2. Open `/admin/media`.
3. Click **Sync Instagram now**. New posts default to visible.
4. Clear **Visible** to hide a post, then click **Save post**. Saving keeps any pin or order already stored for that post.
5. Refresh the landing page. The change is in PostgreSQL and applies to every visitor.

Sync keeps visibility, pins, and order. It refreshes captions and media URLs. The background worker syncs at startup and then on `Instagram__SyncMinutes`. Manual sync is available to an Admin.

## Caching

Visitors call `GET /api/portfolio` on the Render API. That endpoint reads PostgreSQL. It does not call Meta. The response may be cached by the browser for 60 seconds. The worker calls Graph at the sync interval.

Instagram CDN links inside the cache still expire. The next successful sync replaces them. If a cover image fails to load, that card shows the studio logo until the next sync.

## Reliability and limitations

- Sync reads up to 500 recent parent posts. Keep the gallery inside that window. Posts that fall out of the window are not deleted automatically; hide them in the dashboard.
- `GET /api/portfolio` is public and returns at most 30 visible posts. `GET /api/portfolio/reels` still returns at most 10 visible Reels for older clients. The homepage uses `/api/portfolio`.
- Management routes and manual sync require an Admin bearer token. A missing token on manual sync returns 503 and does not change the cache. A failed sync returns 502 and leaves the saved gallery in place.
- Allow backend HTTPS access to `graph.facebook.com` in Facebook Login mode, and to `graph.instagram.com` in Instagram Login mode. Browsers load cover images from Instagram's CDN.
- This does not replace the hero video or the avatar. Those stay as they are, including a browser-only avatar override from the media dashboard.
