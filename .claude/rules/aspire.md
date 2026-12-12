# Aspire

- `PantryPress.AppHost` is the only place resources are declared: SQL Server, Redis, Azure Storage (blob
  emulator locally), the migration service, ApiService, Site, Gateway, Worker, the admin Angular app, and the
  `pantrypress-site` Node SSR server.
- Site references the database and Redis and waits for Redis and for the migration service, which waits for the
  database (PP2.12): it resolves each request's site from its Host
  through the host map in Redis, reading the database only on a miss. ApiService references Redis too, because creating a
  site refreshes the map. Both connect through `AddCacheConnection` (ServiceDefaults), which never waits for Redis and adds
  no readiness check for it: each host carries on without the cache. ApiService and the Worker reference `blobs` and wait
  for it, and nothing else does: ApiService stages photo uploads in `media-staging` (PP6.2) and reads the library's previews from `media-public` (PP6.9a, read only), and the Worker runs the
  malware scan gate, reading staging and keeping originals in `media-originals` (PP6.3), then reads each original into its
  normalized copy in `media-normalized` (PP6.4), then makes from that copy what readers are sent in `media-public` (PP6.5).
  The AppHost declares the four containers (`AddBlobContainer`) so the
  emulator creates them, as the Terraform does in Azure; `media-public` stays private until the edge has a route to it (O-04). Neither blob client adds a
  readiness check - storage being away fails an upload or delays a scan, never every admin route or the Worker's other
  work - and each sets its own retries and timeout, because ServiceDefaults' HTTP resilience never reaches the Azure SDK's
  pipeline. Azurite has no lifecycle rules, so a local staging container is never emptied, and no Defender, so the Worker
  uses its Development-only stand-in scanner (EICAR) locally. Locally a site's pages answer at `{slug}.localhost` on
  `site-ssr`'s port and its public API on the Site resource's (SITE-009).
- `site-ssr` (PP7.2a; the Terraform's name) is the `pantrypress-site` Node SSR server, local Development only like the
  admin app (its container is PP19.2's). It runs the built `server.mjs`, never `ng serve`: `npm run serve:site:local`
  builds the development configuration into a temporary folder of its own (an owner file beside it; a later start clears
  one whose processes are gone) and runs it with `telemetry/telemetry.mjs` loaded first, on `HOST=127.0.0.1`. It
  references `site` alone and holds no connection string or PantryPress secret - only Aspire's own local dashboard key, as
  every resource does (the internal service token arrives with PP7.13, the edge secret with PP9.3); a test allow-lists its
  variables. It waits for the migrations and for `admin-installer`, the one `npm install` in `src/web`, never for `site`.
  Its probe is exactly `GET /_pp/health`, Development only and answered before the host check: `/_pp/` because no post or
  page slug can hold an underscore. `server.ts` pins `trustProxyHeaders: false`, so no `NG_*` variable widens it. Its
  traces keep the method, path, status, and timing alone - no reader address, User-Agent, host, query, header, `baggage`,
  or reader `traceparent` (`telemetry/reader-privacy.mjs`) - and it refuses to start with `OTEL_CONFIG_FILE`, which would
  bypass that. Integration tests drop it unless `EphemeralAppHost` is asked for it.
- The development seed (PP3.9a) is local Development only, three ways: the AppHost declares the `dev-seed-password`
  parameter inside its local-Development branch alone, so it is in no manifest and no IaC; the migration job registers
  the seeder that does nothing - and none of what seeding needs - outside Development; and that job refuses to start
  outside Development if it finds `DevSeed` configuration, rather than ignore it. It is the only host the setting is
  given to and the only one that binds it, so it is the only one that can act on it or refuse it. Set it with
  `dotnet user-secrets set DevSeed:Password <password> --project src/PantryPress.AppHost`; with none set the job seeds
  nothing and logs that one command. It seeds `owner@pantrypress.test` and `editor@pantrypress.test` - addresses
  confirmed, that one password, the second a member of no site - and two sites the first owns, at `apple-pie.localhost`
  and `plum-tart.localhost`. Running again changes nothing. Because the seed creates its sites through the Sites module
  exactly as the API does (PP2.10), the job also gets `Sites__SubdomainZone` and a Redis reference in Development, and
  waits for neither. Integration tests never read the developer's secret: `EphemeralAppHost` decides the password, and
  leaves it empty unless a test asks for one.
- Developer tools exist only in local Development and are never published: the mail catcher, DbGate (child of
  `sql`), and Redis Insight (child of `redis`). Session lifetime, no volumes; `EphemeralAppHost` drops the explorers
  from integration tests. The API's dashboard links open its Scalar reference.
- Use `add-aspire-resource` for any new resource. Dependents `WaitFor` what they need; everything waits for
  the migration service.
- Connection strings and secrets flow through Aspire references and parameters. No hard-coded endpoints.
- Local hosts: `localhost` for the platform home through the gateway (the landing page, sign-in, and `/dashboard`;
  PP-D19, PPL.1) and `{slug}.localhost` for sites (SITE-009). Account and invitation email links open
  `https://localhost:{gateway https port}`. A browser keeps `localhost` cookies apart by host, not port, so the
  gateway's cookies also reach the other resources on `localhost`. The Site host registers no cookie handling and a test
  proves they change nothing there; the developer tools are local only.
- ServiceDefaults provides OpenTelemetry, health checks (`/health`, `/alive`), service discovery, resilience,
  and the edge hardening every host shares (`EdgeHardening/`: security response headers, trusted proxies and the
  forwarding-header strip, body size limits, the HTTPS redirect). Every service calls `AddServiceDefaults()`;
  the edge pieces are opted into per host, because what each one owes differs.
- Both health endpoints short-circuit the moment they are routed, so no edge middleware runs for a probe: no
  redirect, no host check, and no security headers on a probe's answer.
- PantryPress has its own SQL server, Redis, storage, and Key Vault. Only the Front Door profile, Container
  Apps environment, and monitoring workspace are shared with CreatorPantry (PP-D16), and only in IaC.
- Verify with `aspire run`: every resource healthy in the dashboard.
