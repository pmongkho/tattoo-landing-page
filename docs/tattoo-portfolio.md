# Curated tattoo portfolio

The public page is `/portfolio`. Its photo grid uses the same `.work-grid` and `.work-tile` styles as the homepage Instagram grid. Photos and optional one-line captions are stored in Render Postgres and served by the API, because the Render disk does not keep uploaded files. Captions stay in the admin. The public page does not show them. Book Now uses the same button as the home page and opens the consultation form at `/#form`.

## Admin

Sign in at `/admin/login` with the existing admin account. Open **Curated tattoo portfolio** on the dashboard, or go to `/admin/portfolio`.

From there you can upload several photos, edit a caption, move a photo up or down, and delete it. There is no public registration.

## After deploy

The table is created by the `CuratedTattooPortfolio` migration. Production applies migrations only when `Database__ApplyMigrations=true` for one deploy. Turn that flag off afterward.

## Seed

The starter set lives in `dotnet-server/Seed/portfolio`: 30 JPEG files and `portfolio.json`. After the migration is applied, sign in and seed once:

```bash
API_BASE_URL=https://tattoo-landing-page.onrender.com \
ADMIN_EMAIL=you@example.com \
ADMIN_PASSWORD='your admin password' \
node tools/seed-portfolio.mjs
```

That calls `POST /api/admin/tattoo-portfolio/seed`. Photos are stored in filename order, `01` first, with the caption from `portfolio.json`. A file already stored under that name is skipped, so running it again does not add duplicates. The endpoint does not run by itself on startup.

Photos stay at their real pixel size. The page and the lightbox use `max-width: min(100%, natural width)` and do not enlarge a smaller photo to fill the column.

## Bulk import

Starter images and `picks.csv` can be imported after deploy:

```bash
API_BASE_URL=https://tattoo-landing-page.onrender.com \
ADMIN_EMAIL=you@example.com \
ADMIN_PASSWORD='your admin password' \
node tools/import-portfolio.mjs ./photos ./picks.csv
```

CSV columns are `filename,caption`. A header row is optional. A line may be only a filename. Captions are the text after the first comma and may be empty. Photos are uploaded in CSV order. Without a CSV, every JPEG, PNG, and WebP in the folder is uploaded in filename order.

Each file must be a JPEG, PNG, or WebP of 12 MB or less. The API re-encodes it to a web-sized WebP and drops camera metadata, including location.

Automated checks for this feature use a local Postgres database named `tattoo_portfolio_test` on `127.0.0.1`. They refuse any connection whose host or database name points at Render. Production `tattoo_landing_page` is not used.
