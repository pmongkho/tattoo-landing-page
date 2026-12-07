// Load the committed starter portfolio after deploy.
// Photos already stored under the same file name are skipped.
//
// API_BASE_URL=https://tattoo-landing-page.onrender.com \
// ADMIN_EMAIL=you@example.com \
// ADMIN_PASSWORD='your password' \
// node tools/seed-portfolio.mjs

const api = (process.env.API_BASE_URL || '').replace(/\/$/, '');
const email = process.env.ADMIN_EMAIL || '';
const password = process.env.ADMIN_PASSWORD || '';

if (!api || !email || !password) {
  console.error('Set API_BASE_URL, ADMIN_EMAIL, and ADMIN_PASSWORD.');
  process.exit(1);
}

const login = await fetch(`${api}/api/auth/login`, {
  method: 'POST',
  headers: { 'content-type': 'application/json' },
  body: JSON.stringify({ email, password })
});
if (!login.ok) {
  console.error(`Login failed (${login.status}).`);
  process.exit(1);
}
const { accessToken } = await login.json();
const seeded = await fetch(`${api}/api/admin/tattoo-portfolio/seed`, {
  method: 'POST',
  headers: { authorization: `Bearer ${accessToken}` }
});
if (!seeded.ok) {
  console.error(`Seed failed (${seeded.status}).`);
  console.error(await seeded.text());
  process.exit(1);
}
const result = await seeded.json();
console.log(`Added ${result.added} photos. Skipped ${result.skipped} already stored.`);
