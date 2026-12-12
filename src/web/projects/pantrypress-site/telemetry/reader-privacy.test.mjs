// PP7.2a: the SSR server's traces never carry a reader's details, and a reader can neither join nor steer a trace
// (PSEC-005). Runs the real SDK with the same processors, propagators, and instrumentations telemetry.mjs starts, an
// in-memory exporter in place of OTLP, and requests shaped like a reader's behind a proxy whose page-data call carries a
// query of its own (PP7.13's shape).

import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import { after, before, test } from 'node:test';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { SpanKind, trace } from '@opentelemetry/api';
import { startNodeSdk } from '@opentelemetry/sdk-node';
import { InMemorySpanExporter, SimpleSpanProcessor } from '@opentelemetry/sdk-trace';
import {
  instrumentations,
  isHealthProbe,
  propagators,
  removeReaderDetails,
  spanProcessors,
} from './reader-privacy.mjs';

const exporter = new InMemorySpanExporter();
const readerAddress = '203.0.113.9';
const readerBrowser = 'ReaderBrowser/9.9 (fingerprint-like)';
const chosenTraceId = '0af7651916cd43dd8448eb211c80319c';
const secrets = [
  readerAddress,
  readerBrowser,
  'plum-tart',
  'utm_source',
  'reader@example.com',
  'token-in-a-query',
  '#fragment',
  chosenTraceId,
  'steer',
];

let sdk;
let http;
const servers = [];

before(async () => {
  process.env.NODE_ENV = 'development';
  sdk = startNodeSdk({
    logLevel: 'none',
    resourceDetectors: [],
    metricReaders: [],
    logRecordProcessors: [],
    spanProcessors: spanProcessors(new SimpleSpanProcessor({ exporter })),
    propagators: propagators(),
    instrumentations: instrumentations(),
  });

  // Required after the SDK starts, so the instrumentation has patched it, as --import arranges for the server.
  http = createRequire(import.meta.url)('node:http');
});

after(async () => {
  await Promise.all(servers.map((server) => new Promise((resolve) => server.close(resolve))));
  await sdk.shutdown();
});

async function listen(handler) {
  const server = http.createServer(handler);
  servers.push(server);
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  return server.address().port;
}

async function settled() {
  // SimpleSpanProcessor exports as each span ends; give the event loop a turn for the last one.
  await new Promise((resolve) => setImmediate(resolve));
  return exporter.getFinishedSpans();
}

// A raw request, so the path reaches the server exactly as written (fetch would resolve `..` first).
function get(port, path, headers = {}) {
  return new Promise((resolve, reject) => {
    const request = http.get({ host: '127.0.0.1', port, path, headers }, (response) => {
      response.resume();
      response.on('end', () => resolve(response.statusCode));
    });
    request.on('error', reject);
  });
}

const serverSpans = (spans) => spans.filter((s) => s.kind === SpanKind.SERVER);

test('a reader request and its page-data call keep none of the reader’s details', async () => {
  exporter.reset();
  let forwarded;
  const api = await listen((req, res) => {
    forwarded = req.headers;
    res.end('{}');
  });
  const site = await listen(async (_req, res) => {
    const call = `http://127.0.0.1:${api}/page-data?path=/pie&token=token-in-a-query#fragment`;
    await (await fetch(call)).text();
    res.end('page');
  });

  const status = await get(site, '/pie?utm_source=mail&email=reader@example.com', {
    Host: 'apple-pie.localhost',
    'User-Agent': readerBrowser,
    'X-Forwarded-For': readerAddress,
    'X-Forwarded-Host': 'plum-tart.localhost',
    Forwarded: `for=${readerAddress};host=plum-tart.localhost`,
    traceparent: `00-${chosenTraceId}-b7ad6b7169203331-01`,
    baggage: 'reader=steer',
  });
  assert.equal(status, 200);

  const spans = await settled();
  const incoming = serverSpans(spans).filter((s) => s.attributes['url.path'] === '/pie');
  assert.equal(incoming.length, 1, 'the reader request is traced');
  const outgoing = spans.filter((s) =>
    String(s.attributes['url.full'] ?? '').includes('/page-data'),
  );
  assert.ok(outgoing.length >= 1, 'the page-data call is traced');

  for (const span of spans) {
    const text = JSON.stringify({ attributes: span.attributes, events: span.events });
    for (const secret of secrets) {
      assert.ok(!text.includes(secret), `${span.name} carries ${secret}: ${text}`);
    }
    assert.ok(
      !Object.keys(span.attributes).some((key) => key.includes('.header.')),
      `${span.name} captured a header`,
    );
  }

  for (const span of outgoing) {
    assert.match(String(span.attributes['url.full']), /\/page-data$/);
  }

  // The trace starts here: the reader's trace id is not joined, and nothing the reader sent travels on.
  const [server] = incoming;
  assert.notEqual(server.spanContext().traceId, chosenTraceId);
  assert.equal(server.parentSpanContext, undefined);
  assert.equal(forwarded.baggage, undefined);
  assert.match(forwarded.traceparent, new RegExp(`^00-${server.spanContext().traceId}-`));
});

test('only the exact health path is left untraced, and only where the route exists', async () => {
  exporter.reset();
  const site = await listen((_req, res) => res.end('ok'));

  await get(site, '/_pp/health');
  await get(site, '/_pp/health?probe=1');
  assert.deepEqual(serverSpans(await settled()), [], 'the probe is not traced');

  for (const path of ['/_pp/../pie', '/_pp/healthz', '/_pp/health/x', '/_PP/health']) {
    exporter.reset();
    await get(site, path);
    assert.equal(serverSpans(await settled()).length, 1, `${path} is traced`);
  }

  assert.equal(isHealthProbe({ url: '/_pp/health' }, { NODE_ENV: 'production' }), false);
  assert.equal(isHealthProbe({ url: '/_pp/health' }, {}), false);
});

test('an error recorded on a span keeps no query or fragment', async () => {
  exporter.reset();
  const span = trace.getTracer('test').startSpan('page-data');
  span.recordException(
    new Error('GET http://site/page-data?token=token-in-a-query#fragment failed'),
  );
  span.end();

  const [recorded] = await settled();
  const text = JSON.stringify(recorded.events);
  assert.ok(text.includes('http://site/page-data failed'), text);
  assert.ok(!text.includes('token-in-a-query') && !text.includes('#fragment'), text);
});

test('the older conventions lose the same details', () => {
  const attributes = {
    'http.url': 'https://apple-pie.example/pie?q=1',
    'http.target': '/pie?q=1#x',
    'http.client_ip': readerAddress,
    'net.peer.ip': readerAddress,
    'http.user_agent': readerBrowser,
    'http.host': 'plum-tart.localhost',
    'http.request.header.cookie': ['session'],
    'http.method': 'GET',
  };

  removeReaderDetails(attributes);

  assert.deepEqual(attributes, {
    'http.url': 'https://apple-pie.example/pie',
    'http.target': '/pie',
    'http.method': 'GET',
  });
});

test('a declarative configuration file stops the server rather than skip the privacy step', () => {
  const telemetry = join(dirname(fileURLToPath(import.meta.url)), 'telemetry.mjs');
  const run = spawnSync(process.execPath, ['--import', pathToFileURL(telemetry).href, '-e', ''], {
    env: {
      ...process.env,
      OTEL_CONFIG_FILE: 'otel.yaml',
      OTEL_EXPORTER_OTLP_ENDPOINT: 'http://127.0.0.1:9',
    },
    encoding: 'utf8',
  });

  assert.equal(run.status, 1);
  assert.match(run.stderr, /OTEL_CONFIG_FILE/);
});
