import {
  AngularNodeAppEngine,
  createNodeRequestHandler,
  isMainModule,
  writeResponseToNodeResponse,
} from '@angular/ssr/node';
import express from 'express';
import { join } from 'node:path';

const browserDistFolder = join(import.meta.dirname, '../browser');

const app = express();

// Forwarding headers are never believed, whatever NG_TRUST_PROXY_HEADERS says: given no option, Angular reads that
// variable, and trusting X-Forwarded-Host would let a reader name another blog (tenancy.md rule 5). Behind Front Door
// the reader's host arrives in the edge-proven X-PP-Reader-Host instead (PP2.14, PP9.3).
const angularApp = new AngularNodeAppEngine({ trustProxyHeaders: false });

// This server is a presentation tier only (PP-D08): no API endpoints, no data access beyond the page-data fetch, and
// it never decides which site a request belongs to.

/**
 * The health probe Aspire asks (PP7.2a), answered before static files, Angular, and its host check, as a probe is
 * everywhere (aspire.md). Under `/_pp/`, which no post or page address can hold (slugs are `[a-z0-9-]`), so it never
 * takes a blogger's `/health`. Development only, like ServiceDefaults' endpoints: deployed probes are TCP until PP19.2.
 */
if (process.env['NODE_ENV'] === 'development') {
  app.get('/_pp/health', (_req, res) => {
    res.set('Cache-Control', 'no-store').type('text/plain').send('Healthy');
  });
}

/**
 * Serve static files from /browser
 */
app.use(
  express.static(browserDistFolder, {
    maxAge: '1y',
    index: false,
    redirect: false,
  }),
);

/**
 * Handle all other requests by rendering the Angular application.
 */
app.use((req, res, next) => {
  angularApp
    .handle(req)
    .then((response) => (response ? writeResponseToNodeResponse(response, res) : next()))
    .catch(next);
});

/**
 * Start the server if this module is the main entry point, or it is ran via PM2.
 * The server listens on the port defined by the `PORT` environment variable, or defaults to 4000, and on the address in
 * `HOST` when one is set: the AppHost sets loopback (PP7.2a), so a developer's blogs are not served to their network; the
 * container sets none and listens on every address.
 */
if (isMainModule(import.meta.url) || process.env['pm_id']) {
  const port = Number(process.env['PORT'] || 4000);
  const host = process.env['HOST'];
  const listening = (error?: Error) => {
    if (error) {
      throw error;
    }

    console.log(`Node Express server listening on http://${host ?? 'localhost'}:${port}`);
  };

  if (host) {
    app.listen(port, host, listening);
  } else {
    app.listen(port, listening);
  }
}

/**
 * Request handler used by the Angular CLI (for dev-server and during build) or Firebase Cloud Functions.
 */
export const reqHandler = createNodeRequestHandler(app);
