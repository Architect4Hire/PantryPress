// How long the public site takes to render a page, measured against the production build on this machine (PP7.2).
// Run after `npm run build:site`: `npm run measure:site`. It is a measurement, not a gate: the numbers depend on the
// machine, and the page data comes from the fake source until PP7.13, so no page-data fetch is in them.
//
// The render is timed inside the server - from a request's arrival to its answer's last byte - by loading the build's
// own request handler into this process behind a timing wrapper, so the loopback's own delays (Windows holds a lone
// small packet for its delayed acknowledgement) are not counted as rendering. Throughput is what a client saw. A render
// also waits: Angular renders when the application is stable, after its scheduler's timers, and an event loop on
// Windows wakes on a coarse clock (about 15.6 ms), so the time to answer one page alone can be far above the CPU it
// costs. The CPU per page says what rendering itself costs.
import { existsSync } from 'node:fs';
import { createServer } from 'node:http';
import { join } from 'node:path';
import { performance } from 'node:perf_hooks';
import { pathToFileURL } from 'node:url';
import { siteDist } from './site-server.mjs';

const PAGE = '/';
const WARMUP = 50;
const SEQUENTIAL = 500;
const CONCURRENT = 1000;
const CONCURRENCY = 10;

const entry = join(siteDist, 'server', 'server.mjs');
if (!existsSync(entry)) {
  throw new Error('No site build found: run `npm run build:site` first.');
}
// The production build allows no host (PP7.13a/PP9.3); this run allows the loopback alone. Read when the engine is made.
process.env['NG_ALLOWED_HOSTS'] = 'localhost';
const { reqHandler } = await import(pathToFileURL(entry).href);

let timings = [];
const server = createServer((request, response) => {
  const start = performance.now();
  response.on('finish', () => timings.push(performance.now() - start));
  reqHandler(request, response, (error) => {
    response.statusCode = error ? 500 : 404;
    response.end();
  });
});
await new Promise((resolve) => server.listen(0, 'localhost', resolve));
const url = `http://localhost:${server.address().port}${PAGE}`;

const once = async () => {
  const response = await fetch(url);
  if (response.status !== 200) {
    throw new Error(`${PAGE} answered ${response.status}.`);
  }
  await response.arrayBuffer();
};

try {
  await once();
  const cold = timings[0];

  for (let i = 0; i < WARMUP; i++) {
    await once();
  }

  timings = [];
  for (let i = 0; i < SEQUENTIAL; i++) {
    await once();
  }
  const sorted = [...timings].sort((a, b) => a - b);
  const at = (p) => sorted[Math.min(sorted.length - 1, Math.ceil((p / 100) * sorted.length) - 1)];
  const mean = sorted.reduce((total, t) => total + t, 0) / sorted.length;

  let next = 0;
  const cpuStart = process.cpuUsage();
  const burstStart = performance.now();
  await Promise.all(
    Array.from({ length: CONCURRENCY }, async () => {
      while (next < CONCURRENT) {
        next++;
        await once();
      }
    }),
  );
  const burst = (performance.now() - burstStart) / 1000;
  const cpu = process.cpuUsage(cpuStart);

  const ms = (value) => `${value.toFixed(2)} ms`;
  console.log(
    `SSR render of ${PAGE} (production build, fake page data, ${process.platform}, Node ${process.version})`,
  );
  console.log(`  first render after start: ${ms(cold)}`);
  console.log(
    `  ${SEQUENTIAL} renders after ${WARMUP} warm-up: mean ${ms(mean)}, p50 ${ms(at(50))}, p95 ${ms(at(95))}, p99 ${ms(at(99))}, max ${ms(sorted.at(-1))}`,
  );
  console.log(
    `  ${CONCURRENT} requests, ${CONCURRENCY} at once: ${(CONCURRENT / burst).toFixed(0)} pages a second`,
  );
  console.log(
    `  CPU per page, server and client together: ${ms((cpu.user + cpu.system) / 1000 / CONCURRENT)} (an upper bound on rendering's own)`,
  );
} finally {
  server.closeAllConnections();
  await new Promise((resolve) => server.close(resolve));
}
