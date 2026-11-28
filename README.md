# Tattoo Artist Landing Page (Angular + ASP.NET Core)

## What this project now includes

The Angular UI lives in `angular-client/`.

- Angular frontend with Tailwind landing page, public consultation form, discounted tattoo ideas section, and admin pages.
- ASP.NET Core Web API with:
  - ASP.NET Core Identity + EF Core + PostgreSQL.
  - Admin-only JWT login.
  - Public consultation submission endpoint.
  - Public tattoo deals endpoints.
  - Admin consultations/tattoo-deals management endpoints.
  - Opt-in first-admin bootstrap using environment variables (development or production).

## Folder structure (backend)

- `_Controllers`
- `_Services`
- `_Models`
- `_Data`
- `_Dtos`

## Local development

### 1) Run PostgreSQL

Run PostgreSQL locally (or use Render PostgreSQL for integration testing).

### 2) Backend setup (ASP.NET Core)

From `dotnet-server` (all connection/auth values come from environment variables):

```bash
export ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=tattoo_landing;Username=postgres;Password=postgres"
export JWT__Key="<long-random-string-min-32-chars>"
export JWT__Issuer="dotnet-server"
export JWT__Audience="tattoo-frontend"
export JWT__AccessTokenMinutes="120"
export FRONTEND_ORIGIN="http://localhost:4200"
export ADMIN_EMAIL="admin@example.com"
export ADMIN_PASSWORD="<your-unique-12+-character-admin-password>"
export AdminBootstrap__Enabled="true"

dotnet ef database update
dotnet run
```

If you are using a Render/Postgres URL format (`postgresql://...`), export it directly and the app will normalize it:

```bash
export ConnectionStrings__DefaultConnection="postgresql://user:password@host:5432/database"
```

### 3) Frontend setup (Angular)

From `angular-client`:

```bash
npm install
npm start
```

Default dev API base URL is configured in `src/environments/environment.ts`.

## Admin login

See [Admin Identity setup](docs/admin-authentication.md) to create the Identity tables and first admin account. Real credentials belong in backend environment settings.

## Environment variables

### Quo contact and message flow

After a consultation is saved, the Quo integration searches the contact list (including all pages)
for the submitted full name and phone number. Name matching ignores case and extra whitespace;
phone matching uses the normalized US number. A matching contact is reused. Otherwise, a contact
is created with the submitted name and phone before the existing lead message is sent to that number.
Contacts with only a matching name or only a matching number are not treated as the same person.

The existing `QuoApi` configuration must enable the integration and supply `BaseUrl`, `ApiKey`,
and `From`. The API key needs contact read/create and message permissions. Contact requests use
the same API version prefix as `SmsPath`. A failed contact lookup or creation prevents messaging;
it does not undo the saved consultation. A later form submission sends another message to the
existing contact. Lookup/create is serialized within one server process; separate server instances
can still race to create a contact.

Run the mocked integration tests without contacting Quo:

```bash
dotnet test dotnet-server.Tests/dotnet-server.Tests.csproj --artifacts-path /tmp/tattoo-test-artifacts
```

No connection string is committed to appsettings files.

### Backend required (production)

- `ConnectionStrings__DefaultConnection` (Render PostgreSQL connection string)
- `JWT__Key`
- `JWT__Issuer`
- `JWT__Audience`
- `JWT__AccessTokenMinutes`
- `FRONTEND_ORIGIN` (Vercel frontend origin)

### Backend first-admin bootstrap (explicit opt-in)

- `ADMIN_EMAIL`
- `ADMIN_PASSWORD`

> Set `AdminBootstrap__Enabled=true` to create a new admin from these variables. Set `Database__ApplyMigrations=true` to apply pending migrations at startup. Disable bootstrap and remove the bootstrap password after creation. See [Admin Identity setup](docs/admin-authentication.md) for the complete deployment steps.

### Frontend (Vercel)

- `API_BASE_URL` for your production backend URL.

## EF migrations

Initial migration files are under `dotnet-server/Migrations`.

Use:

```bash
cd dotnet-server
dotnet ef migrations add <MigrationName>
dotnet ef database update
```

If `dotnet ef database update` fails with `The ConnectionString property has not been initialized`, verify the variable exists in your current shell:

```bash
echo "$ConnectionStrings__DefaultConnection"
```

You can also set `DATABASE_URL` instead; the EF design-time factory supports both `ConnectionStrings__DefaultConnection` and `DATABASE_URL`.

## Security notes

- No real secrets are committed.
- `appsettings.json` keeps an empty placeholder for `DefaultConnection`.
- Public registration endpoint is not exposed.
- Only users already in the `Admin` role can log in successfully.

## Instagram portfolio gallery

The homepage section **The Work** shows recent posts from the connected Instagram account. Photos and images inside carousels are shown directly. Reels and videos use the cover image plus a link to the post on Instagram; the video file is not embedded. The public profile link on the site is [@wohu.tattoo](https://instagram.com/wohu.tattoo). The API reads whichever professional account authorized the token, so that token needs to be for **@wohu.tattoo**. Instagram does not allow loading a public profile by handle alone.

Visitors never call Instagram and never receive the access token. The Render API syncs posts into PostgreSQL and the page reads that cache. If `Instagram__AccessToken` is missing, the cache is empty, or the gallery request fails, the page keeps the built-in photos in `angular-client/src/assets/images/portfolio/tattoo-01.jpeg` through `tattoo-10.jpeg`.

### Account and Meta app

1. The Instagram account must be **Professional** (Business or Creator). Personal accounts cannot use this API. The old Instagram Basic Display API was shut down in December 2024.
2. Create an app at [Meta for Developers](https://developers.facebook.com/apps/) and add **Instagram API with Instagram Login**.
3. Request the `instagram_business_basic` permission. In development mode, add the Instagram account as a tester and accept the invite in the Instagram app.
4. Authorize the account and exchange the short-lived token for a **long-lived** user token (about 60 days). Meta's guide: https://developers.facebook.com/docs/instagram-platform/instagram-api-with-instagram-login/
5. Paste only that long-lived token into the Render API environment. Do the app-secret exchange on your own machine. Do not put the token, the app secret, or a short-lived token in Angular, Vercel, Git, or chat.

### Environment variables

Set these on the **Render API service**, not on Vercel:

| Name | Purpose |
| --- | --- |
| `Instagram__AccessToken` | Long-lived Instagram user token. `INSTAGRAM_ACCESS_TOKEN` is accepted when the first variable is empty. |
| `Instagram__ApiVersion` | Graph API version. Default `v22.0`. |
| `Instagram__SyncMinutes` | How often cached posts are refreshed. Default `30` (minimum 5). |

Vercel only needs the existing frontend API address. It must not receive an Instagram token. Restart the Render API after changing variables.

Apply the `InstagramTokenStore` migration so PostgreSQL can store cached posts and the refreshed token. On Render, set `Database__ApplyMigrations=true` for one deploy, or run `dotnet ef database update --project dotnet-server` against the Render database. Turn the one-time migration switch back off afterward if that is how you normally deploy.

### Token refresh

A long-lived token expires in about 60 days and can be refreshed only while it is still valid. On each sync the API refreshes it when there is no recorded expiry yet (at most once a day) and again when it is within 10 days of expiry (at most every 6 hours). The new token is stored in the Render PostgreSQL table `InstagramCredentials`. The environment variable stays the original seed: paste a new token there and the API switches to it. A failed refresh keeps the previous token and the saved posts. A fully expired token cannot be refreshed; create a new long-lived token and update `Instagram__AccessToken`. Run one API instance so two servers do not refresh the same token at the same time.

Step-by-step setup, admin visibility controls, and limitations: [Instagram gallery setup](docs/instagram-gallery.md).
