// Checks the production site server's own answers, beside the budget (PP7.2a): run with `npm run check:site-server`
// after `ng build pantrypress-site`, and at the end of `npm run build`.
//
// - The health probe exists in Development only. A production server answers `/_pp/health` as any other unknown path,
//   never `Healthy`.
// - Forwarding headers are never believed. Given no option, Angular would read NG_TRUST_PROXY_HEADERS, and a trusted
//   X-Forwarded-Host would decide the host a page is rendered for; server.ts pins the option off, so the variable is set
//   here to prove it changes nothing (tenancy.md rule 5).
import { startSite } from './site-server.mjs';

const failures = [];
const site = await startSite({
  env: { NODE_ENV: 'production', NG_TRUST_PROXY_HEADERS: 'x-forwarded-host,x-forwarded-proto' },
});

try {
  const health = await fetch(`${site.origin}/_pp/health`);
  const body = await health.text();
  if (health.status === 200 && body.trim() === 'Healthy') {
    failures.push('A production server answers the Development-only health probe.');
  }

  // Were X-Forwarded-Host believed, the request would be for a host no build allows, and Angular would refuse it (400).
  const spoofed = await fetch(`${site.origin}/`, {
    headers: { 'X-Forwarded-Host': 'plum-tart.example' },
  });
  await spoofed.arrayBuffer();
  if (spoofed.status !== 200) {
    failures.push(
      `A forwarded host changed the answer (${spoofed.status}): forwarding headers must never be believed.`,
    );
  }
} finally {
  await site.stop();
}

if (failures.length > 0) {
  for (const failure of failures) {
    console.error(`FAIL ${failure}`);
  }
  process.exit(1);
}

console.log('Site server checked: no health probe in production, no forwarding header believed.');
