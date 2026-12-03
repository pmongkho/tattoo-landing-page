# Instagram gallery setup

The homepage section **The Work** is a swipe gallery of up to 30 visible Instagram posts (pinned posts first, then newest). Photos display as photos. Each image inside a carousel is its own card and links back to the original post. Reels and other videos show Instagram's cover image, a play badge, and a link to the post. The video file is not embedded, because those URLs expire and are large.

The footer links to [@wohu.tattoo](https://instagram.com/wohu.tattoo). The API does not look up a profile by handle. It reads the account selected by the server token.

If the backend token is missing, no visible posts are cached, or `GET /api/portfolio` fails, the page keeps the built-in photos at `angular-client/src/assets/images/portfolio/tattoo-01.jpeg` through `tattoo-10.jpeg`. A saved browser-only portfolio in the media dashboard overrides those files on that browser only. A successful Instagram response replaces either set for everyone.

## Facebook Login (Wo Hu)

Use this mode. Meta would not connect the Wo Hu business portfolio to **Instagram API with Instagram Login** (new-device verification never starts, and that product requires a portfolio connection). **Instagram API with Facebook Login** issues a Page access token that can read the Instagram Business account through `graph.facebook.com`.

The Facebook Page is owned by the business portfolio, so `GET /me/accounts` returns an empty list. The sync does not call `me/accounts`. It calls the Instagram user id directly:

`GET https://graph.facebook.com/v27.0/17841436337009044/media?fields=id,caption,media_type,media_product_type,media_url,thumbnail_url,permalink,timestamp,children{id,media_type,media_url,thumbnail_url}`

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

Migrations do **not** run on startup unless `Database__ApplyMigrations=true`. The committed default is `false`.

The production database `tattoo_landing_page` (`dpg-da3jb7r7uimc73anc3g0-a`) was created with EF migrations, not `EnsureCreated`. `__EFMigrationsHistory` contains only:

- `20260507025210_InitialCreate`
- `20260508014457_SquareIntegration`
- `20261017151902_InstagramGallery`

`InstagramMedia` therefore exists and has no `IsReel` column, which makes `GET /api/portfolio` fail until the later migrations run. These three are pending, and each only adds schema. None of them drops or rebuilds `Consultations`, `BookingDeposits`, `SquareWebhookEvents`, or `InstagramMedia`:

- `20261017202343_InstagramReelClassification` adds `InstagramMedia."IsReel" boolean NOT NULL DEFAULT false`.
- `20261017205539_AdminIdentity` creates the empty `AspNet*` identity tables.
- `20261128154346_InstagramTokenStore` creates empty `InstagramCredentials`. Facebook Login does not use that table, but creating it is harmless.

`20260508090000_AddSquareDepositTracking` is not in the EF chain (it has no migration designer), so `Migrate()` will not run it and will not try to recreate the Square tables.

For this database, set `Database__ApplyMigrations=true` on the Render API for one deploy, confirm the history table lists `20261128154346_InstagramTokenStore`, then set the flag back to `false` or delete it. Do not leave it on.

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
- `GET /api/portfolio` is public and returns at most 30 visible posts. A database error returns HTTP 200 with `enabled: false` and no items, so the homepage keeps the built-in photos. `GET /api/portfolio/reels` still returns at most 10 visible Reels for older clients, or an empty list if that query fails. The homepage uses `/api/portfolio`.
- Management routes and manual sync require an Admin bearer token. A missing token on manual sync returns 503 and does not change the cache. A failed sync returns 502 and leaves the saved gallery in place.
- Allow backend HTTPS access to `graph.facebook.com` in Facebook Login mode, and to `graph.instagram.com` in Instagram Login mode. Browsers load cover images from Instagram's CDN.
- This does not replace the hero video or the avatar. Those stay as they are, including a browser-only avatar override from the media dashboard.
