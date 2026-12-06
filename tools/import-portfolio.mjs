// Bulk-import curated portfolio photos after deploy.
// CSV columns: filename,caption
// A header row is optional. Caption may be empty. Files are uploaded in CSV order.
//
// API_BASE_URL=https://tattoo-landing-page.onrender.com \
// ADMIN_EMAIL=you@example.com \
// ADMIN_PASSWORD='your password' \
// node tools/import-portfolio.mjs ./photos ./picks.csv

import { readFile, readdir } from 'node:fs/promises';
import { basename, join } from 'node:path';

const api = (process.env.API_BASE_URL || '').replace(/\/$/, '');
const email = process.env.ADMIN_EMAIL || '';
const password = process.env.ADMIN_PASSWORD || '';
const folder = process.argv[2];
const csvPath = process.argv[3];

if (!api || !email || !password || !folder) {
  console.error('Set API_BASE_URL, ADMIN_EMAIL, and ADMIN_PASSWORD. Usage: node tools/import-portfolio.mjs <folder> [captions.csv]');
  process.exit(1);
}

const rows = csvPath ? parseCsv(await readFile(csvPath, 'utf8')) : (await readdir(folder))
  .filter(name => /\.(jpe?g|png|webp)$/i.test(name))
  .sort((a, b) => a.localeCompare(b))
  .map(name => [name, '']);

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
const body = new FormData();
const csvLines = ['filename,caption'];
for (const [name, caption] of rows) {
  const file = await readFile(join(folder, name));
  body.append('files', new Blob([file]), basename(name));
  csvLines.push(`${basename(name)},${caption}`);
}
body.append('csv', new Blob([csvLines.join('\n')]), 'captions.csv');
const imported = await fetch(`${api}/api/admin/tattoo-portfolio/import`, {
  method: 'POST',
  headers: { authorization: `Bearer ${accessToken}` },
  body
});
if (!imported.ok) {
  console.error(`Import failed (${imported.status}).`);
  console.error(await imported.text());
  process.exit(1);
}
const result = await imported.json();
console.log(`Imported ${result.ids.length} photos.`);

function parseCsv(text) {
  const rows = [];
  let first = true;
  for (const raw of text.split(/\r?\n/)) {
    const line = raw.trim();
    if (!line) continue;
    const comma = line.indexOf(',');
    const name = (comma < 0 ? line : line.slice(0, comma)).trim().replace(/^"|"$/g, '');
    const caption = comma < 0 ? '' : line.slice(comma + 1).trim().replace(/^"|"$/g, '');
    if (first && name.toLowerCase() === 'filename') {
      first = false;
      continue;
    }
    first = false;
    rows.push([name, caption]);
  }
  return rows;
}
