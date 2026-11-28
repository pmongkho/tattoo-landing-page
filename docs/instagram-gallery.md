# Instagram gallery setup

The homepage section **The Work** is a swipe gallery of up to 30 visible Instagram posts (pinned posts first, then newest). Photos display as photos. Each image inside a carousel is its own card and links back to the original post. Reels and other videos show Instagram's cover image, a play badge, and a link to the post. The video file is not embedded, because those URLs expire and are large.

The footer and the gallery credit link to [@wohu.tattoo](https://instagram.com/wohu.tattoo). The Graph API returns media for the professional account that authorized the token. Create the token for **@wohu.tattoo**. This app does not look up a public profile by handle.

If the backend token is missing, no visible posts are cached, or `GET /api/portfolio` fails, the page keeps the built-in photos at `angular-client/src/assets/images/portfolio/tattoo-01.jpeg` through `tattoo-10.jpeg`. A saved browser-only portfolio in the media dashboard overrides those files on that browser only. A successful Instagram response replaces either set for everyone.

## Account type and Meta app

Use a **Business or Creator** Instagram account. Personal accounts are not supported. The Instagram Basic Display API was shut down in December 2024. This integration uses **Instagram API with Instagram Login** and the `instagram_business_basic` permission.

Official guide: https://developers.facebook.com/docs/instagram-platform/instagram-api-with-instagram-login/

1. In the Instagram app, switch the account to a professional account (Settings → Account type and tools).
2. Open [Meta for Developers](https://developers.facebook.com/apps/) and create an app. Add the Instagram product and choose **API setup with Instagram login**.
3. Add `instagram_business_basic`. While the app is in development, add the Instagram account as an Instagram tester and accept the invite in Instagram (Settings → Apps and websites / Website permissions).
4. Authorize the account. Meta returns a short-lived user token. Exchange it for a long-lived token (about 60 days) with Meta's `ig_exchange_token` request. The app secret is used only for that one-time exchange on your machine.
5. Some Meta dashboards can generate the user token from the Instagram API setup screen. Use the long-lived value, not a one-hour test token.

This server is configured for one account. There is no visitor-facing Instagram login.

## Where to put the token

Put the long-lived token on the **Render API service**. Do not add it to Vercel, Angular environment files, or Git.

| Name | Where | Value |
| --- | --- | --- |
| `Instagram__AccessToken` | Render API | Long-lived Instagram user token. `INSTAGRAM_ACCESS_TOKEN` is used only when this one is empty. |
| `Instagram__ApiVersion` | Render API | `v22.0`, or a newer supported Graph version |
| `Instagram__SyncMinutes` | Render API | `30` (optional; minimum 5, maximum 1440) |
| `API_BASE_URL` | Vercel, only if you override the built-in API URL | Render API origin, such as `https://tattoo-landing-page.onrender.com` |

Empty values in `dotnet-server/appsettings.json` are placeholders. Real credentials belong in the host's environment settings. Restart or redeploy the API after changing them.

For a local shell, enter the token without saving it in history:

```bash
read -rsp 'Instagram access token: ' Instagram__AccessToken; echo
export Instagram__AccessToken
```

The API allows HTTPS calls to `graph.instagram.com`. Browsers load cover images from Instagram's CDN.

## Database

Cached posts live in `InstagramMedia`. The refreshed token lives in `InstagramCredentials` (one row). Neither table is returned with its secret: public and admin JSON never include the access token.

Apply migrations before relying on sync:

```bash
dotnet ef database update --project dotnet-server
```

On Render you can set `Database__ApplyMigrations=true` for one deploy instead, then turn it off again if that is your usual process. See [Admin Identity setup](admin-authentication.md) for the admin login used by the media dashboard.

## Choose what is visible

1. Log in at `/admin/login`.
2. Open `/admin/media`.
3. Click **Sync Instagram now**. New posts default to visible.
4. Clear **Visible** to hide a post, then click **Save post**. Saving keeps any pin or order already stored for that post.
5. Refresh the landing page. The change is in PostgreSQL and applies to every visitor.

Sync keeps visibility, pins, and order. It refreshes captions and media URLs. The background worker syncs at startup and then on `Instagram__SyncMinutes`. Manual sync is available to an Admin.

## Caching

Visitors call `GET /api/portfolio` on the Render API. That endpoint reads PostgreSQL. It does not call Instagram. The response may be cached by the browser for 60 seconds. The worker is what calls Instagram, at the sync interval, so a normal page view does not spend the Graph API rate limit.

Instagram CDN links inside the cache still expire. The next successful sync replaces them. If a cover image fails to load, that card shows the studio logo until the next sync.

## Token refresh

Long-lived tokens expire in about 60 days. Meta only refreshes a token that has not expired yet. This API does that with `GET https://graph.instagram.com/refresh_access_token?grant_type=ig_refresh_token`. The token is required in the query string for that one call. The API does not log that URL, does not follow redirects, and does not return the token to the browser. Media fetches send the token in the `Authorization` header instead of the URL.

Refresh runs inside the sync job:

- The first time a seed token is seen, the API tries to refresh it and records the expiry.
- While expiry is unknown (for example the first refresh failed because the token was under 24 hours old), it tries again at most once a day.
- Once expiry is known, it waits until the token is within 10 days of expiry, then tries at most every 6 hours.
- The new token and expiry are saved in `InstagramCredentials`. Later syncs use that row, not the original environment value.
- If you change `Instagram__AccessToken`, the API treats that as a new seed and switches to it.
- If refresh fails, the previous token and the saved posts stay as they are.
- If the token is already expired, refresh cannot recover it. Generate a new long-lived token and update the Render variable.

Keep a single API instance. Two instances can refresh the same token at once. Do not delete the `InstagramCredentials` row unless you are about to paste a new token. A restored empty database still needs a valid seed in the environment.

## Reliability and limitations

- Sync reads up to 500 recent parent posts. Keep the gallery inside that window. Posts that fall out of the window are not deleted automatically; hide them in the dashboard.
- `GET /api/portfolio` is public and returns at most 30 visible posts. `GET /api/portfolio/reels` still returns at most 10 visible Reels for older clients. The homepage uses `/api/portfolio`.
- Management routes and manual sync require an Admin bearer token. A missing token on manual sync returns 503 and does not change the cache. A failed sync returns 502 and leaves the saved gallery in place.
- This does not replace the hero video or the avatar. Those stay as they are, including a browser-only avatar override from the media dashboard.
