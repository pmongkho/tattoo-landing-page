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

Run PostgreSQL locally. Do not point this branch at the production Render database.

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

## Curated tattoo portfolio

`/portfolio` is a gallery the owner edits at `/admin/portfolio`. Images are stored in Postgres and served by the API. See [Curated tattoo portfolio](docs/tattoo-portfolio.md) for the admin page and the `filename,caption` bulk import.

## Instagram portfolio gallery

The homepage section **The Work** shows recent posts from [@wohu.tattoo](https://instagram.com/wohu.tattoo). Photos and carousel images display directly. Reels and videos use the cover image plus a link to the post. Visitors read a PostgreSQL cache on the Render API. They never receive the token and never call Meta. If the token is missing, the cache is empty, or the gallery request fails, the page keeps `angular-client/src/assets/images/portfolio/tattoo-01.jpeg` through `tattoo-10.jpeg`.

Wo Hu uses **Instagram API with Facebook Login** (`graph.facebook.com`). The business portfolio cannot be attached with Instagram Login, and that route is not required. The Page is owned by the portfolio, so `me/accounts` is empty and is not used. Sync calls the Instagram Business account id directly.

### Render environment (Facebook Login)

Set these on the **Render API service**, not on Vercel. Restart the API after saving them.

| Name | Value |
| --- | --- |
| `Instagram__Provider` | `facebook` |
| `Instagram__UserId` | `17841436337009044` |
| `Instagram__AccessToken` | The Page access token (debugger expiry: Never). Do not paste it into Git, Vercel, or chat. `INSTAGRAM_ACCESS_TOKEN` is accepted only when this variable is empty. |
| `Instagram__ApiVersion` | `v27.0` |
| `Instagram__SyncMinutes` | `30` (optional) |

The Facebook Page id `698375506694543` is not an environment variable. The scopes on the token are `pages_show_list`, `instagram_basic`, `pages_read_engagement`, and `public_profile`.

`Instagram__Provider=facebook`, or a blank provider with `Instagram__UserId` set, selects this mode. The API then requests `https://graph.facebook.com/v27.0/17841436337009044/media`, including carousel `children{id,media_type,media_url,thumbnail_url}`. A Page token does not expire, so this mode does not call `graph.instagram.com/refresh_access_token` and does not replace the environment token. If Meta rejects the token, the API logs the HTTP status and Graph error code, leaves the saved posts in place, and the homepage keeps those posts or the built-in photos when the cache is empty.

Migrations do not run on startup unless `Database__ApplyMigrations=true`. That switch defaults to false. Facebook Login does not use the `InstagramCredentials` table from the `InstagramTokenStore` migration, so that migration is not required for this setup. Caching still uses the earlier `InstagramMedia` table.

### Instagram Login mode

Leave `Instagram__Provider` unset or set it to `instagram`, and do not set `Instagram__UserId`, to use **Instagram API with Instagram Login** on `graph.instagram.com`. That mode expects a long-lived user token and refreshes it about every 60 days into `InstagramCredentials`. It needs the `InstagramTokenStore` migration. A business portfolio that Meta will not connect cannot use this mode.

Full steps for both modes: [Instagram gallery setup](docs/instagram-gallery.md).
