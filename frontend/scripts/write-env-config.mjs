import fs from 'node:fs';
import path from 'node:path';

const raw = (process.env.WORKWEAVE_API_BASE_URL ?? '').trim().replace(/\/+$/, '');
if (raw) {
  let parsed;
  try {
    parsed = new URL(raw);
  } catch {
    throw new Error(`WORKWEAVE_API_BASE_URL is not a valid absolute URL: '${raw}'`);
  }
  if (parsed.protocol !== 'https:' && parsed.protocol !== 'http:') {
    throw new Error(`Unsupported WORKWEAVE_API_BASE_URL scheme: '${parsed.protocol}'`);
  }
}

const outPath = path.resolve('public', 'env-config.js');
fs.mkdirSync(path.dirname(outPath), { recursive: true });
fs.writeFileSync(
  outPath,
  `window.__WORKWEAVE_API_BASE_URL__ = ${JSON.stringify(raw)};\n`,
  'utf8'
);
console.log(`Configured env-config.js (WORKWEAVE_API_BASE_URL=${raw ? '[SET]' : '[EMPTY same-origin]'})`);
