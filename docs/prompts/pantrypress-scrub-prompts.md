# PantryPress — SCRUB Microprompts

Atomic prompts for building PantryPress, a standalone hosted food-blogging platform, with Claude Code and the
PantryPress `.claude/` toolkit. Suggested repository home: `docs/prompts/pantrypress-scrub-prompts.md`.

The functional source of truth is `docs/requirements/pantrypress-requirements.md` (the "requirements").
The architectural source of truth is `CLAUDE.md`, `.claude/rules/`, `.claude/skills/`, and
`docs/architecture-decisions/pantrypress.md` once PP0.1 creates it. If they conflict, stop and reconcile the
documents before writing code.

PantryPress is its own repository and Aspire application. It shares **no code** with CreatorPantry. It
borrows CreatorPantry's delivery discipline: one seam per prompt, plan first, explicit restrictions,
checkpoints, and separate audit prompts.

**These are deliberately small.** The document has **21 phases (PP0–PP20) and 260 microprompts**. Run one
prompt at a time. A prompt may cross layers only when it is explicitly a vertical-integration or
verification prompt.

## The "easy as pie" product rule

PantryPress hides system complexity from bloggers. Every user-facing workflow must:

- begin with a plain-language goal such as "Write a recipe post" or "Launch my blog";
- show one obvious primary action per step and disclose advanced options only on request;
- save work automatically and survive refreshes, network failures, and another device;
- preview anything public before it goes live, and offer revision history or undo for content changes;
- never show DNS, caches, blobs, certificates, page data, or HTML unless the blogger opts into a custom
  domain, and then only the records they must copy;
- mean "it is on my blog now" when it says "Publish", and show the live URL, not a job ID;
- meet WCAG 2.2 AA without drag-only interactions.

## The reusable SCRUB skeleton

```text
SCOPE:        one observable change and the exact repository seam it touches
CONSTRAINT:   stack, rule files, skills, requirement IDs, and prerequisites
RESTRICTION:  explicit exclusions and invariants that must not be weakened
UTILIZATION:  skills, read-only reviewers, and tools to invoke
BEHAVIOR:     inspect, plan, wait for approval, implement, test, and report
```

## How to use this file

- Run the phases in order, one prompt at a time. Do not paste a whole phase into Claude Code.
- Start each prompt in a clean context when practical.
- Every authenticated route uses `add-endpoint`; every anonymous public-site route uses `add-public-endpoint`.
  Both follow `Controller → Facade → Business → DataLayer → Repository | Gateway`.
- Every site-owned entity uses `add-site-entity` and owes a **two-site test**: two sites with similar data
  cannot read, mutate, cache, or enumerate each other.
- Every recipe change uses `add-recipe-feature` and preserves the blogger's wording.
- Every editor block uses `add-editor-block`; every admin UI slice uses `add-admin-component`.
- Every theme or render change uses `add-theme-component` or `add-render-artifact` and updates golden files
  deliberately, never by blanket re-approval.
- Site design follows PP-D17 and `docs/requirements/pantrypress-customization-spec.md`: components read only
  snapshot tokens (`--L-*`, `--D-*`, shared tokens) and `data-*` attributes on the site root. No component
  reads settings directly, and no customization logic runs in the reader's browser.
- Public themes are Angular 22 SSR components rendered on every request and cached at the edge (PP-D02,
  PP-D08). They must be SSR-safe: no `window` or `document` access outside browser-only hooks, no data access
  except the route's page-data resolver, and no hydration outside `@defer (hydrate on …)` islands.
- Every external provider (Stripe, Front Door, email, malware scanning, Safe Browsing, spam challenge, ad
  networks) uses `add-external-integration`; provider DTOs never cross the gateway boundary.
- `public-site-reviewer` runs after every prompt that changes public output; `site-isolation-auditor` after
  every prompt that touches site-owned data.
- Plan first and wait for approval whenever the prompt says so.
- Mark a prompt `- done` only after its stated verification passes, and add a delivery note when what shipped
  differs from what was asked.
- PantryPress's own landing page is a companion document, `docs/prompts/pantrypress-landing-page-scrub-prompts.md`
  (PPL.1 to PPL.22). Its PPL.1 to PPL.3 move the gateway to the platform home on `pantrypress.app` (PP-D19, ADR 0019)
  and run before PP3.8; its "When each prompt runs" table places the rest among these phases.

## Credentials and external prerequisites

| First needed | Requirement |
| --- | --- |
| PP0 | .NET 10 SDK, Node and npm, a Docker-compatible runtime, and the Aspire CLI |
| PP0–PP8 | Nothing else. Everything runs locally under `aspire run` with `{slug}.localhost` hosts. |
| PP6 | Malware scanning approach for local development (fake) and the target service for staging |
| PP9 | Azure subscription, `pantrypress.app` delegated to Azure DNS, and the shared Front Door Standard profile |
| PP12 | Spam challenge site key and secret (default: Cloudflare Turnstile) |
| PP13 | Azure Communication Services Email with a verified sending domain |
| PP14 | Stripe account in test mode, Stripe Tax, webhook signing secret |
| PP15 | AdSense test publisher ID; IAB TCF v2.2 consent platform account |
| PP17 | A disposable test domain |
| PP18 | Nothing new; CreatorPantry is optional and only needed for an end-to-end demo |
| PP19 | Production subscription, deployment identity, Google Safe Browsing key, status page host |
| PP20 | Sample WordPress WXR exports with WP Recipe Maker and Tasty Recipes data |

## Checkpoints

| After | Demonstrable result |
| --- | --- |
| **PP0.8** | `aspire run` shows SQL, Redis, blob, migration service, API, site API, gateway, worker, and both Angular apps healthy |
| **PP1.12** | A blogger can register, verify email, sign in through the BFF, refresh, and sign out without exposing a token |
| **PP2.14** | Two sites cannot see each other; `demo.localhost` resolves through the site API; members have the right powers |
| **PP3.10** | The `@pantrypress/ui` showcase and the admin shell render in light and dark themes and pass an accessibility smoke test |
| **PP4.16** | A blogger creates a structured recipe, pastes ingredients, scales and converts it deterministically, and sees valid JSON-LD |
| **PP5.18** | A blogger writes a post with a recipe card, autosaves, restores a revision, schedules, and publishes |
| **PP6.10** | Images upload, scan, get alt text and focal points, and produce public derivatives without exposing originals |
| **PP7.14** | The published post renders through Angular SSR at `demo.localhost` with recipe card, print view, and scaling, with SQL stopped; a blogger previews a draft before publishing it |
| **PP8.14** | Home, archives, taxonomy pages, site pages with sections and page blocks, sitemaps, feeds, redirects, and search rebuild after a publish |
| **PP9.10** | A staging site is live over HTTPS through Front Door, survives the API being stopped, and updates within 60 seconds |
| **PP10.10** | A new account completes "Launch my blog" and has a live post in under 30 minutes |
| **PP11.19** | A blogger restyles a site from a preset with the customizer, previews, applies, and reverts; every preset and the option combination matrix pass accessibility and performance gates |
| **PP12.12** | Readers rate and comment; the blogger moderates; spam is held; `AggregateRating` reflects only real ratings |
| **PP13.8** | Readers subscribe with double opt-in; the blogger exports a CSV with consent data; the contact form works |
| **PP14.13** | A trial converts through Stripe; entitlements gate features; downgrade and non-payment never lose content |
| **PP15.8** | AdSense, an allow-listed network, affiliate disclosure, and consent work under a per-site CSP |
| **PP16.7** | Cookie-free analytics work; GA4 loads only after consent |
| **PP17.8** | A blogger opts into a custom domain, verifies it, gets a certificate, and can remove it with no downtime |
| **PP18.12** | A client using a publishing key creates, publishes, updates, and unpublishes a recipe post idempotently |
| **PP19.16** | Production launch gate passes |
| **PP20.8** | A WordPress food blog imports with recipes, media, comments, redirects, and a per-item report |

---

# Build sequence

## PP0 — Repository and runtime foundation

### PP0.1 Decisions record - done

```text
SCOPE: Create docs/architecture-decisions/pantrypress.md recording PP-D01 through PP-D18 and the owner
decisions in requirements section 1.2. The requirements, customization spec, and prompts are already in
docs/ from the repo starter; confirm they match the latest versions. Do not write code.
CONSTRAINT: Requirements sections 1, 3, and 8.
RESTRICTION: Do NOT silently resolve a DECIDE item. Record options, impact, and the default later prompts assume.
BEHAVIOR: Show the decision table, wait for approval, then write the record and link it from
docs/architecture.md.
```

*Delivery note (2026-10-23):* docs/architecture.md did not exist and was created as an index. With owner
approval, the customization spec and one requirements line were also reconciled (Starter gating, stale v1
wording, file paths); see section 5 of the decisions record.

### PP0.2 Toolkit alignment - done

```text
SCOPE: The repository starts from the PantryPress repo starter, which already contains CLAUDE.md,
README.md, and the .claude/ toolkit (17 rules, 12 skills, 7 reviewer agents, hooks, settings). Check them
against the PP0.1 decisions record and fix only what the record changed, such as a DECIDE item resolved
differently from its default.
CONSTRAINT: Requirements section 6; PP0.1 decisions record; .claude/README.md toolkit map.
RESTRICTION: No rewrite. CLAUDE.md stays under 250 lines and each rule file under 150. No product code.
UTILIZATION: architecture-reviewer.
BEHAVIOR: List each mismatch with the decision it conflicts with, wait for approval, apply the edits, then
prove the hooks run: a sample secret and an AI SDK reference are both blocked.
```

*Delivery note (2026-10-23):* With owner approval, the alignment also took in two items from the
requirements rather than the record: `auth.md` now gates publishing on email verification (ACCT-001), and the
AI SDK hook was widened to more package names plus imports and model endpoints in `src/`. ADR 0012's and ADR
0008's consequence lines were updated to match. Prompt conflicts found along the way (PP18.1, PP2.5, PP0.3)
are listed in section 5 of the decisions record.

### PP0.3 Solution skeleton - done

```text
SCOPE: Create the .NET 10 solution with the PP-D01 projects (AppHost, ServiceDefaults, Gateway, ApiService,
Site, Domain, Worker, MigrationService, Tests) and only the references they need.
CONSTRAINT: PP-D01; aspire.md and backend.md.
RESTRICTION: No entities, endpoints, auth, or feature code. Domain references no host project.
BEHAVIOR: Show commands and the reference graph, wait for approval, execute, and confirm the build succeeds.
```

*Delivery note (2026-10-23):* With owner approval, the solution is `PantryPress.slnx` (CLAUDE.md and
`format-guard.mjs` updated) and tests use xUnit. The AppHost registers the five executables with no
`WaitFor` yet (PP0.4, PP0.6). The AppHost SDK is 13.6.3 rather than the template's 13.6.1, because 13.6.1
pulls MessagePack 2.5.302 (GHSA-qhrr-8q5h-9q3h), which fails the build under warnings as errors. Shared build
settings live in `Directory.Build.props`; `global.json` pins SDK 10.0.402 with `latestFeature` roll-forward.

### PP0.4 SQL, Redis, and blob resources - done

```text
SCOPE: Declare PantryPress's own SQL Server database, Redis, and blob storage in the AppHost with secret
parameters, persistent lifetimes, and named volumes.
CONSTRAINT: PP-D16; aspire.md; add-aspire-resource.
RESTRICTION: No literal passwords, ports, or connection strings. Nothing shared with CreatorPantry.
UTILIZATION: add-aspire-resource.
BEHAVIOR: Plan names and persistence, wait for approval, implement, and show each resource healthy.
```

*Delivery note (2026-10-23):* With owner approval, the resources are `sql` with database `pantrypress`,
`redis`, and `storage` (Azurite locally) with `blobs`, on volumes `pantrypress-sql-data`,
`pantrypress-redis-data`, and `pantrypress-azurite-data`. `sql-password` and `redis-password` are generated
secret parameters persisted to the AppHost's user-secrets. No project references or `WaitFor` yet; they arrive
with their consumers (PP0.6). The AppHost pins `System.Security.Cryptography.Pkcs` 10.0.13 because
`Microsoft.Data.SqlClient` pulls 10.0.12 (GHSA-2fmv-rv2c-59x7, GHSA-846f-f764-76mx). An `Aspire.Hosting.Testing`
smoke test (`Category=Integration`, needs Docker) runs the containers ephemeral; model tests need no Docker.

### PP0.5 ServiceDefaults, health, and application clock - done

```text
SCOPE: Wire ServiceDefaults into every executable with /health and /alive, and add one injectable clock and
time-zone service for domain code, jobs, scheduling, and audit.
CONSTRAINT: aspire.md and backend.md.
RESTRICTION: Liveness never calls SQL, Redis, blob, or providers. No DateTime.UtcNow in feature code.
BEHAVIOR: Implement with fixed-clock and DST boundary tests and report per-process health behavior.
```

*Delivery note (2026-10-23):* ApiService, Site, Gateway, and Worker map `/health` and `/alive`, which short-circuit
after routing; the AppHost probes `/health` on all four. The Worker moved to the Web SDK so it can answer probes and
serves nothing else. MigrationService registers ServiceDefaults but exposes no endpoints, because it is one-shot and
its exit code is its health signal (from PP0.6). Startup fails if any health check other than `self` carries the
`live` tag. The endpoints stay Development-only, as in the template; production probes on internal ingress are a
recorded PP19.2 default. `IClock` and `ITimeZoneService` live in `Domain/Managers/Time` (Gateway does not register
them). Time zones are IANA ids from NodaTime's embedded database, kept internal to `TzdbTimeZoneService`. A skipped
local time moves forward by the gap and a repeated one takes its first occurrence, recorded as a PP5.16 default.
`BannedSymbols.txt` (`Microsoft.CodeAnalysis.BannedApiAnalyzers`, every project) makes system clock and server
time zone APIs build errors; `TimeProvider` stays injectable for timers only.

### PP0.6 Migration service and DbContext - done

```text
SCOPE: Add PantryPressDbContext (empty model) and MigrationService as a one-shot worker that applies
migrations through an execution strategy, with WaitFor(sql) in the AppHost.
CONSTRAINT: backend.md and aspire.md.
RESTRICTION: Host apps never apply migrations at startup.
BEHAVIOR: Show loop and failure behavior, wait for approval, implement, and prove an empty run exits cleanly.
```

*Delivery note (2026-10-23):* With owner approval, `PantryPressDbContext` lives in `Domain/Managers/Persistence`
with no provider, and migrations compile into `PantryPress.MigrationService`, so no other host can find them. The
migration service waits on the `pantrypress` database rather than the bare `sql` server; that wait includes the
server. ApiService, Site, Worker, and Gateway `WaitForCompletion` on it with exit code 0. The exit code defaults to
failure and becomes 0 only after `MigrateAsync` succeeds inside the retrying execution strategy. Transient errors
retry, other errors fail at once, and a stop mid-run exits 1. `BannedSymbols.txt` makes `Migrate`,
`EnsureCreated`, `EnsureDeleted`, and `CreateTables` build errors everywhere except one suppression in the worker.
A design-time factory with no connection string and a pinned `dotnet-ef` (root `dotnet-tools.json`, the .NET 10
default location) support PP1.1. `dotnet ef database update --connection …` is unsupported; only the migration
service applies migrations. The EF SQL Server provider is pinned to 10.0.13 to match Domain, because Aspire 13.6.3
brings 10.0.12. Known limitation for PP19: `Microsoft.EntityFrameworkCore.Design` copies Roslyn build hosts into
the migration service output; trim them in the container step.

### PP0.7 Angular 22 workspace - done

```text
SCOPE: Scaffold the src/web Angular 22 workspace with three projects: pantrypress-ui (library),
pantrypress-admin (application), and pantrypress-site (application, @angular/ssr), strict TypeScript,
standalone components, zoneless change detection, and the admin dev server wired into the AppHost.
CONSTRAINT: PP-D07, PP-D08; frontend.md.
RESTRICTION: No feature screens, no auth, no second CSS framework, no hard-coded service URLs.
BEHAVIOR: Plan dev and production paths, wait for approval, implement, and build all three projects.
```

*Delivery note (2026-10-23):* Angular CLI 22.2.4, plain CSS, selector prefixes `pp` (library), `ppa` (admin),
`pps` (site). Angular 22 is zoneless and OnPush by default; `strict`, `strictTemplates`, and `strictStandalone`
are set explicitly and ESLint (angular-eslint 22) enforces OnPush, standalone, and no `any`. `@pantrypress/ui`
has two entry points, `@pantrypress/ui` and `@pantrypress/ui/themes` (empty; filled from PP3.2 and PP7.4), which
apps resolve from source through `paths`; `ng build pantrypress-ui` packages both. ESLint bans crossing them by
package name and relative path, and `eslint.ssr-safety.js` bans `window`, `document`, web storage, timers,
`Math.random`, `Date.now`, and `new Date()` in the site and the themes entry point. The site uses
`RenderMode.Server` for every route (no prerendering), `withIncrementalHydration()` (ADR 0008), and a root of
only `<router-outlet />` so layouts own landmarks; `server.ts` keeps the generated Node app engine without the
example API block. With owner approval the dev path changed from a dev-server proxy to YARP: in local
Development the gateway is the entry point at `app.localhost` and a catch-all route (`Order` 1000, in
`appsettings.Development.json`) forwards to the `admin` resource (`AddJavaScriptApp`, `npm run start:admin --
--port {aspire port}`) through service discovery. The admin resource exists only in run mode in Development, so
publishing has none; it waits for migrations, and the gateway references it without waiting, so an admin compile
error never blocks the gateway. Aspire's installer runs `npm install` (not `npm ci`, which would wipe
`node_modules` on every run). `Yarp.ReverseProxy` 2.3.0 is pinned explicitly. `package.json` overrides
`@angular/build`'s exact `vite` 8.3.0 to 8.3.5 for GHSA-9jrq-w75r-8gcw (high, dev server); remove the override
when `@angular/build` ships 8.3.3 or later. Production: `ng build pantrypress-admin` emits static files for the
gateway to serve (PP1.5/PP19); `ng build pantrypress-site` emits `browser/` and `server/server.mjs` for the Node
server (AppHost PP7.2a, container PP19). Recorded for later prompts:

- **PP7.2a/PP9.3:** Angular SSR rejects any Host not in `security.allowedHosts` with a 400 (no client-side
  fallback). Development allows `localhost` and `*.localhost`; production is empty, so a production build
  serves nothing until host validation moves to Front Door plus `SiteHost` (`allowedHosts: ['*']` and
  `trustProxyHeaders` behind the `X-Azure-FDID` check, with two-site host-header tests - superseded at PP2.14:
  `trustProxyHeaders` stays off, and the reader's host is the edge-proven `X-PP-Reader-Host`). `NG_ALLOWED_HOSTS` was
  used only to smoke-test the production build.
- **PP7.2:** no `npm run budget` yet (CLAUDE.md lists it); Angular's default budgets are far above RND-007.
  Production critical-CSS inlining and event replay add inline scripts; decide `autoCsp` or
  `inlineCritical: false` with PP9.6.
- **PP7.2a/PP7.13a/PP19:** `server.ts` caches all static files for a year (including unhashed ones and
  `index.csr.html`) and falls through to Express's default 404 and error handler; `/health` and `/alive` on the
  SSR server would shadow blogger slugs; `lang` and favicon in `index.html` must come from page data (PP7.5, PP11).
- **PP1.5:** unmatched `/api/...` paths currently fall through to the SPA with 200; map `/api/{**rest}` to
  ApiService at a lower `Order` and test for a problem-details 404.
- **PP1.6/PP1.7:** the gateway runs on its `http` profile under Aspire; decide dev HTTPS before `__Host-`
  cookie tests, strip `Cookie` on the `admin-spa` route, and keep YARP's destination Host on that route (the
  Angular dev server rejects foreign hosts).
- `MigrationServiceTests` lists dependents by hand; a new resource can skip the migration wait unnoticed.

Verification: `npm run build` (all three), `npm run lint`, `npm test` (Vitest, 3 suites), `npm run
format:check`, `npm audit` (0), lint probes for every boundary and SSR rule, SSR smoke test (200 with
`ng-server-context="ssr"`; foreign host 400), `dotnet build`, `dotnet test` (73 passed, including integration
tests that reach the admin app through the gateway with `Host: app.localhost`), `dotnet format
--verify-no-changes`, and `aspire run` with `admin` and `gateway` healthy and the HMR websocket upgrading through
YARP. Reviewers: architecture-reviewer and public-site-reviewer; findings fixed or recorded above.

### PP0.8 First complete local run - done

```text
SCOPE: Run the empty system and repair only wiring that blocks startup.
CONSTRAINT: aspire.md.
RESTRICTION: No feature work.
UTILIZATION: architecture-reviewer.
BEHAVIOR: Give one health line per resource, list startup fixes with evidence, leave the build clean.
```

Delivery note: no startup fixes were needed and no code changed. `aspire start` (Aspire CLI 13.6.3) brought up
every resource on the first run: `sql`, `pantrypress`, `redis`, `storage`, `blobs`, `sql-password`, and
`redis-password` were healthy; `migrationservice` finished with exit code 0 ("0 migrations applied", since there
are no migrations yet); `apiservice`, `site`, `worker`, `gateway`, and `admin` were healthy, and `admin-installer`
finished. The `/health` and `/alive` probes returned 200 on ApiService, Site, Worker, and the gateway (HTTP and
HTTPS at `app.localhost`), and the gateway served the admin SPA. No resource logged a warning or error. This
differs from the checkpoint: only one Angular app runs, because the `pantrypress-site` Node SSR resource arrives in
PP7.2a. Recorded for later prompts:

- **PP1.5:** the gateway has no `apiservice` reference yet, so it cannot report API reachability (gateway.md);
  add `WaitFor(apiservice)` or a readiness check along with the reference.
- **PP1.6/PP19:** the `admin-spa` route follows the gateway's environment, but the `admin` resource follows the
  AppHost's. Set the gateway's environment from the AppHost, or gate the route on the `admin` service-discovery
  entries.
- **PP7.2a:** replace the hand-kept dependent list in `MigrationServiceTests` with a rule (every project or
  executable except `migrationservice` waits for it to complete) before the SSR resource is added.
- **PP19.2:** `WithHttpHealthCheck("/health")` probes will 404 in production while health endpoints stay
  Development-only. Key Vault (PP-D16) is not modeled until the first provider secret arrives.
- Redis and blobs have no consumers yet. Each consumer adds `WithReference` plus `WaitFor`.

Verification: `aspire start` with every resource in the states listed above, `dotnet build` (0 warnings),
`dotnet test` (73 passed), `dotnet format --verify-no-changes`, `npm run lint`, `npm test` (3 suites),
`npm run format:check`, and `npm run build`. Reviewer: architecture-reviewer, with no blocking or PP0.8 findings;
the rest is recorded above.

## PP1 — Identity, gateway, and browser boundary

### PP1.1 ApplicationUser and identity store - done

```text
SCOPE: Add ApplicationUser to PantryPressDbContext with ASP.NET Core Identity stores and the initial
identity migration.
CONSTRAINT: ACCT-001; auth.md.
RESTRICTION: No endpoints yet. Migration reviewed before it is applied.
BEHAVIOR: Plan, wait for approval, implement, apply through MigrationService, test.
```

*PP1.1 delivery note (recorded at PP1.12):* shipped before this file kept delivery notes, and found unmarked by the PP1.12
audit. `ApplicationUser` (`Modules/Accounts`) over Identity's EF Core stores in `PantryPressDbContext`, with the Identity
schema pinned to Version 2 with bounded keys and no passkeys, and the unique `EmailIndex` that is the last word on
concurrent sign-ups; migration `InitialIdentity`, applied only by MigrationService. Evidence: `IdentityModelTests`
(the model holds the Identity stores and nothing undeclared; the pinned schema; the unique email index; a host that did
not pin the schema is refused), `IdentityStoreTests`, and `MigrationServiceRegistrationTests` (the design-time and
registered models match the migrations).

### PP1.2 Registration and email verification - done

```text
SCOPE: Add registration and email verification through the request seam, with a development email sink.
CONSTRAINT: ACCT-001, ACCT-003; Template B.
RESTRICTION: Publishing is blocked until email is verified. Rate-limited. No enumeration of existing emails.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Split (owner-approved 2026-10-23):* the prompt needs a provider, host wiring, and endpoints, so it runs as one seam
each: **PP1.2a** email gateway and development sink, **PP1.2b** ApiService foundation (result types, problem
details, validation, OpenAPI, database and Identity registration), and **PP1.2c** registration and verification
endpoints. PP1.2 is marked done after PP1.2c. Approved defaults for PP1.2c: account routes under
`/api/v1/account/...`; verification email sent after commit until the PP1.10 outbox, with resend as recovery; no
enumeration (same `202` for new and existing addresses, password hashed on every path, the `EmailIndex` race
taken as "existing"); a global route limit plus a per-address email throttle in the facade, with per-IP limits at
the gateway (PP1.5, PP1.8); disposable domains from an embedded CC0 list; password length 12–128 with no
composition rules; sign-in allowed before verification; an Accounts publishing-eligibility contract for PP5; a
typed `AccountId`; Identity's default token provider (24 hours) on the development key ring. The spam challenge
moves to PP12.3 and must be on sign-up before public sign-up opens (BIZ-009).

*PP1.2a delivery note (done):* `IEmailGateway`, `EmailMessage`, and `EmailDeliveryException` live in
`Domain/Managers/Email`. Email is shared by Accounts, Audience, contact, and Billing, so no single module owns
it, and the shared kernel is the gateway's home. The interface is in domain terms:
- a caller-chosen message id, stable across retries and sent as `Message-ID`;
- one bare recipient;
- a single-line subject with no control or Unicode line-break characters;
- `ToString` shows only the id.

Gateways throw only `EmailDeliveryException`, with a transient or permanent flag and no inner provider exception,
because SMTP errors quote the recipient. The local fake is `Integrations/DevelopmentMail`, an SMTP sink with these
safeguards:
- it accepts only loopback hosts, checked at startup;
- it bounds each send with a token, because `SmtpClient.Timeout` does not apply to async sends.

It delivers to a `mail` container (`axllent/mailpit:v1.31.2`, version check off, no volume) declared only in the
local Development run-mode block. Tests use `RecordingEmailGateway`. Nothing consumes the gateway yet; ApiService
wiring arrives with PP1.2c. Recorded for later prompts:

- **PP1.2c:** register the sink only in Development. Outside Development, with no real gateway yet, the host fails
  to start rather than falling back. Reference the `mail` endpoints from `apiservice` inside the run-mode
  Development block.
- **PP13.1:** the sender address is an Azure Communication Services setting (parameter or Key Vault), never part of
  the message. A contact-form `ReplyTo` needs the same bare-address check. Consider a closed email-kind list
  (PP-D14). Set the Azure SDK retry and timeout explicitly and keep its content logging off. Map the message id to
  the provider's operation id. Add a boundary test that keeps provider types inside `Domain/Integrations/`.
- No test yet proves a non-Development run has no `mail` or `admin` resource; publish mode is covered.

Verification: `dotnet build` (0 warnings), `dotnet test` (121 passed, including the Mailpit round trip with UTF-8
text, HTML, and `Message-ID`), `dotnet format --verify-no-changes`. Reviewer: integration-reviewer; the five
should-fix items were fixed and the rest is recorded above.

*PP1.2b delivery note (done):* the shared kernel gains `Managers/Results` (`Result` and `Result<T>`, sealed classes so
an unset result is never read as success, and `Error` with a kind, a stable code, a plain title, and field messages)
and `Managers/Validation` (FluentValidation at the facade edge, errors keyed by the JSON field name). ApiService now
has:
- the database through the Aspire client (`WithReference(db)` in the AppHost), with the Identity schema pinned;
- controllers with camel-case JSON and strict kebab-case enums;
- RFC 9457 problem details with a `code` on every failure, including framework failures (404, 405, 415, 429, 500)
  and binding errors, which get plain messages instead of parser text, and 500s that never carry exception details;
- `Cache-Control: no-store` on every response by default;
- the OpenAPI document in Development only, with `code` declared on the problem schemas and 429 and 500 on every route;
- data protection with the application name `PantryPress`.

*PP1.2c delivery note (done):* `POST /api/v1/account/register`, `/email/verify`, and `/email/resend` through
`AccountController` → `IAccountRegistrationFacade` → `AccountsDataLayer` → `AccountUserStore`. Approved defaults apply.
These differ from the approved text or add to it:
- **Link tokens:** a PantryPress token provider replaces Identity's default. Same 24 hours, same protection, bound to
  the account, purpose, and security stamp, but timed by `IClock`, because Identity's provider reads the system clock.
- **Links:** the admin app origin comes from `Accounts:AppBaseUrl`, set by the AppHost (the gateway at
  `https://app.localhost:{port}` locally; the `app-base-url` parameter elsewhere), never from a Host header. Tokens
  sit in the URL fragment (`/verify-email#account=…&token=…`), so they never reach server or gateway logs.
- **Unit of work:** `AccountUserStore` turns off Identity's auto-save, and `AccountsUnitOfWork` commits once per facade
  call. Identity's own `UpdateAsync` re-attaches the user and breaks the concurrency check on a second update, so the
  store overrides it.
- **Email:** sent after commit through an in-process `IEmailQueue` (`Managers/Email`) drained by a background worker
  that retries transient failures twice. A crash loses queued mail; resend is the recovery until PP1.10 (replaced by the
  outbox at PP1.10b). The
  per-address throttle (1 a minute, 5 an hour, per kind) is stored in Identity's user-token table, so no migration.
- **Disposable domains:** the CC0 blocklist from `disposable-email-domains` (commit b5e699f, 9,925 domains),
  embedded; parent domains are matched.
- **Publishing check:** `IAccountPublishingEligibility` returns `email-not-verified` for PP5.

Recorded for later prompts:
- **PP1.5:** route `/api/v1/account/*` through the gateway, and add per-IP limits: the anonymous account routes share
  one global bucket (120 a minute), which one caller could exhaust.
- **PP1.9:** a client's `Idempotency-Key` is ignored today.
- **PP1.10:** replace `InProcessEmailQueue`, then forbid `Microsoft.Extensions.Hosting` in Domain's boundary test.
- **PP2:** add a module boundary test: other modules use only `Modules.Accounts.Contracts`.
- **PP5:** publish and schedule call `IAccountPublishingEligibility`.
- **PP12.3:** sign-up for a new address does more database work than for a registered one; review timing before
  public sign-up opens.
- **PP19:** set `app-base-url`, and keep the data protection key ring persistent (see PP1.3b).
- Validation errors about the whole body use the key `""` in `errors`; the admin client must handle it.

Verification for PP1.2b and PP1.2c, together with PP1.3 below: `dotnet build` (0 warnings), `dotnet test` (243
passed), and `dotnet format --verify-no-changes`. The tests include:
- account API tests through the real stack on SQL in a container, with recorded email and a fake clock;
- concurrent sign-ups for one address;
- an end-to-end run under the AppHost, where a sign-up on the running ApiService lands in Mailpit with a gateway
  link;
- AppHost wiring tests for run and publish modes;
- OpenAPI checks on statuses, problem content types, and `code`.

Reviewers: architecture-reviewer and api-contract-checker. Neither reported a blocking finding. Should-fix items
fixed:
- the publish-mode link origin, now a parameter;
- EF Core moved out of the data layer;
- the throttle decision moved to the facades;
- `Result` as classes;
- undeclared 404, 409, and validation statuses;
- `code` added to the OpenAPI schema;
- plain titles for 400, 405, 413, and 415.

The rest is recorded above and under PP1.3.

### PP1.3 Password management and two-factor - done

```text
SCOPE: Add password reset and change, and optional TOTP two-factor with recovery codes.
CONSTRAINT: ACCT-001; auth.md.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Split (owner-approved 2026-10-23):* **PP1.3a** password reset and change, and **PP1.3b** authenticator two-factor
with recovery codes. Approved defaults: reset links last 1 hour and work once; a reset also confirms the email;
recovery codes are stored hashed; the authenticator key is encrypted at rest; a code is accepted once; lockout after
5 failures for 15 minutes. Sign-in itself, and its code step, belong to PP1.6.

*PP1.3a delivery note (done):*
- **Routes:** `POST /api/v1/account/password/forgot` always answers 202, throttled per address like resend.
  `/password/reset` takes `{accountId, token, newPassword}` from the link fragment, not the email address the plan
  named, which keeps the address out of links. `/password/change` is for a signed-in caller.
- **Reset effects:** a reset confirms the email and also clears lockout; the plan did not name the lockout part.
- **Notices:** both reset and change rotate the security stamp, which voids outstanding links, and email a "password
  was changed" notice.
- **Lockout:** a wrong current password counts toward lockout.
- **Signed-in caller:** controllers read the account from the name-identifier claim, not through the planned
  `ICurrentAccount`. Until PP1.6, a `PendingSession` scheme authenticates nobody, so these routes answer 401 in real
  runs; tests sign in with their own scheme.

*PP1.3b delivery note (done):*
- **Routes:** `GET /api/v1/account/two-factor`, and `POST` to `/setup`, `/enable`, `/disable`, and `/recovery-codes`.
- **Setup:** makes a fresh key each time and refuses while two-step sign-in is on. Turning it on needs a valid code
  and returns 10 recovery codes once. Turning it off, or replacing the codes, needs the password. Each change emails
  a notice, and a used recovery code emails how many are left.
- **Codes:** RFC 6238 with a one-step window (Identity allows two). The accepted step is stored, so a code works once,
  and concurrent uses let exactly one through (tested).
- **Storage:** authenticator keys are encrypted with data protection. Recovery codes are 10 characters (50 bits) with
  no look-alike characters, stored as HMAC-SHA256 with a per-account salt, never as Identity's plain text.
- **Sign-in step for PP1.6:** `ITwoFactorFacade.VerifySecondFactorAsync` takes an authenticator or recovery code; it
  has no route.

Recorded for later prompts:
- **PP1.4:** require two-step sign-in for `PlatformAdmin` (auth.md).
- **PP1.6:**
  - replace `PendingSession` and put the account id in the name-identifier claim;
  - validate the security stamp, so a password or two-step change ends other sessions;
  - decide 401 or 404 for a session whose account is gone;
  - route sign-in through the Accounts facades, not `SignInManager` directly, because the store does not save on its
    own;
  - Identity's lockout reads the system clock, so lockout expiry is not `IClock`-testable.
- **PP1.9:** `password/change`, `password/reset`, and `two-factor/enable` fail on a retried request after a lost
  response; make them opt-in targets. `setup`, `enable`, and `recovery-codes` return secrets: never store their
  replayed responses in readable form.
- **PP1.11:** audit password reset and change, two-step on and off, recovery codes replaced, and recovery codes used.
- **PP19:**
  - the data protection key ring must be persistent and protected by Key Vault before any deployed account turns on
    two-step sign-in, or stored authenticator keys become unreadable; recovery codes still work;
  - lockout's 429 has no `Retry-After`; consider adding one.

### PP1.4 PlatformAdmin role and policy - done

```text
SCOPE: Add the PlatformAdmin role, an authorization policy, and an audited operator-only assignment path.
CONSTRAINT: ACCT-005; auth.md.
RESTRICTION: No self-service path to PlatformAdmin.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP1.4 delivery note (done):*
- **The role is reference data.** `PlatformAdmin` is seeded by the `PlatformAdminRole` migration with a fixed id, as
  platform data with no `SiteId` (PP-D03, PP-D06). No runtime code creates a role, so there is no code path for
  "make me an admin" to use. Rolling the migration back deletes the row, and Identity's cascade takes the
  assignments with it; the operator's list restores them on the next run forward.
- **The assignment path (owner-approved):** one configuration value, `Platform:Admins` — email addresses separated by
  commas, semicolons, or new lines — reconciled by the migration job right after it applies migrations. Listed
  accounts are granted, holders the list leaves out are revoked, and an empty or missing list changes nothing at all,
  so a lost secret cannot lock the operators out. An address with no account yet is a masked warning, not a failure;
  the next run picks it up. Any other failure fails the run, which leaves dependents unstarted.
- **No self-service.** There is no route, and `IPlatformAdminFacade`, `IPlatformAdminReconciler`, and `IAccountRoles`
  are registered only by `AddPlatformAdministration`, which only the migration job calls. The admin API cannot
  resolve them and no type in it asks for one; both are tested.
- **Seam.** `PlatformAdminReconciler → IPlatformAdminFacade (Modules/Platform) → IAccountRoles (Modules/Accounts) →
  AccountsDataLayer → AccountUserStore` (the data layer became `AccountRolesDataLayer` in the PP1.5 fold-in below).
  Platform reaches accounts only through the Accounts contract, which grants and revokes the one platform role and
  nothing else: there is no "add any role" call.
- **Sessions.** A real grant or revocation rotates the security stamp, so a revoked operator's existing sessions stop
  working once PP1.6 validates it. A repeat changes nothing and leaves the stamp alone, so running the list again
  never logs anyone out.
- **Policy.** The named `PlatformAdmin` policy needs the role *and* a passed second step
  (`AccountClaims.TwoFactorVerified`, `pp:mfa`), which is the PP1.3 note about requiring two-step sign-in for
  operators. No route carries it yet, so it is asserted directly through `IAuthorizationService`.
- **Audit (owner-approved):** each real change writes one structured event (`PlatformAdminGranted`,
  `PlatformAdminRevoked`) with the actor, the account id, and the reason, never an email address. PP1.11 adds the
  durable log, as it does for PP1.3's security events.
- **Not in this prompt:** no endpoint, operator console, or admin UI; no site roles; no claim issuance (PP1.6); no
  durable audit log (PP1.11).
- **Also changed:** `AddAccounts` and the new `AddAccountRoles` share an internal Identity registration and no host
  calls both. `AddAccountRoles` registers a refusing stand-in for data protection, because that process has no key
  ring and granting a role must never touch an authenticator key. The migrated-database test fixture became a
  collection fixture shared by the Identity and platform-role integration tests: one more AppHost per class outran
  what a developer machine starts inside the timeout.

Recorded for later prompts:
- **PP1.6:** the session must issue the role claims (`ClaimTypes.Role`) and `pp:mfa` only after the second step, and
  validate the security stamp, or a revoked operator keeps working with the cookie they hold.
- **PP1.11:** audit PlatformAdmin granted and revoked durably; the facade already emits both events with actor,
  account, and reason.
- **PP18, PP19:** operator endpoints attach the `PlatformAdmin` policy; the deployed `Platform:Admins` secret must
  reach the migration job from Key Vault, and the operator console's own grant path (if any) goes through
  `IPlatformAdminFacade` so it stays audited.

*PP1.4 review fold-in (applied at PP1.5):* the architecture review's two major findings and five of its minor ones
are in. **Secret parameter:** `Platform:Admins` now reaches the migration job as the secret Aspire parameter
`platform-admins`, always passed, so the list is masked in the dashboard, published as a parameter rather than
plaintext, and PP19's Key Vault hand-off is a binding; an empty value is still the reconciler's "no opinion".
**Role capability contained:** the role calls moved off the shared `AccountsDataLayer` onto `AccountRolesDataLayer`,
which only `AddAccountRoles` registers, and the role APIs are now banned symbols at both levels -
`UserManager.AddToRoleAsync`, `AddToRolesAsync`, `RemoveFromRoleAsync`, `RemoveFromRolesAsync`,
`GetUsersInRoleAsync`, the same three on `IUserRoleStore`, and `RoleManager.CreateAsync` (the role row is seeded by a
migration) - so a future facade that tries to change a platform role, directly or through the store it could cast to,
fails the build. Two files suppress the rule with a reason: `AccountRolesDataLayer`, and the Identity-store
integration test, which maps Identity's own tables with a throwaway role of its own. `.AddRoles<IdentityRole<Guid>>()` deliberately stays in the shared Identity
registration, against the review's suggestion: it also selects the claims principal factory that issues role claims,
which PP1.6's session needs, and removing it would not have removed the capability anyway (the user store implements
`IUserRoleStore` either way) - the ban is what removes it. **Module cycle:** the Identity role name now lives in
`Accounts.Contracts.AccountRoles` and `PlatformRoles` takes it from there, so the dependency runs Platform to Accounts
only - and `DomainBoundaryTests` now enforces the module graph by scanning module sources for references to another
module, because both members are `const` and the compiler inlines them, leaving nothing for a reflection test to see.
A probe confirmed the test fails when an Accounts file reaches into Platform. **Also:** the migration worker's duplicate "list applied" line is gone (the reconciler owns the summary);
`MigrationService` awaits `RunAsync`; `UnusedDataProtection` moved out of `Repositories/`; and
`TestDatabase.CreateOperatorServicesAsync` no longer pre-registers an ephemeral key ring, so every operator
integration test now runs the real composition and would fail if a role change ever reached for a protector.
Deferred with reasons: the reconcile rule's placement in a facade and its throw-instead-of-`Result` mechanism (both
placement, no behaviour change - they belong with PP1.11, which reworks that path for the durable audit log), and
warning when a granted account has no second step (m6: it fails closed today, and the warning needs a new Accounts
contract call, so it goes with PP1.6's claims work).

### PP1.5 Gateway routes and API versioning - done

```text
SCOPE: Configure YARP in PantryPress.Gateway to route the admin SPA's API calls to ApiService, add the API
versioning convention, and OpenAPI with a reference UI in development.
CONSTRAINT: ACCT-002; gateway.md and api-contract.md.
BEHAVIOR: Plan, wait for approval, implement with routing tests.
```

*PP1.5 delivery note (done):*
- **Routes (owner-approved reading).** `appsettings.json` declares one route for every environment:
  `/api/v1/{**rest}` to the `api` cluster, destination `http://apiservice` through service discovery. Everything else
  under `/api` is answered by the gateway itself with an RFC 9457 problem 404 (`not-found`, `no-store`): the publishing
  API keeps its own edge route and never crosses the BFF, the public site API answers on site hosts, and a version
  nobody declared does not exist. That tightens gateway.md's "`/api/*` proxied to ApiService" and closes PP0.7's note
  that unmatched `/api` paths fell through to the SPA with a 200. Orders are explicit - forwarded route 1, the
  gateway's fallback 2, the Development SPA catch-all 1000 - so which endpoint answers never rests on route-precedence
  subtleties. The bare prefix `/api/v1` is forwarded, and ApiService answers for it.
- **One error shape on the whole `/api` surface.** Both reviewers found the hole the 404 left open: YARP answers a
  forward it could not complete with a bodiless 502 or 504, which is exactly what the admin app would get when the API
  is down. The gateway now registers problem details with `UseExceptionHandler` and `UseStatusCodePages`, so a failed forward
  and an unhandled gateway fault both come back as RFC 9457 with a stable `code`, a plain title, `no-store`, and no
  exception detail. Codes and titles mirror `ApiProblems`, and a test compares the gateway's 404 with the API's field
  for field, values included.
- **Versioning is a convention, not a package.** `ApiSurfaces` lists each surface (route prefix, OpenAPI document,
  title) and `ApiSurfaceConvention` stamps every controller with its surface's document name and refuses to start the
  host when a route belongs to no surface: unversioned (`api/account`), an undeclared version (`api/v2/...`), or an
  action whose absolute route escapes the prefix. Controllers now read `ApiSurfaces.AdminV1Route + "/account"`.
  `Asp.Versioning` was considered and declined: its value is negotiating a version by header, query string, or media
  type, which api-contract.md does not want and which is the kind of client-supplied routing input this codebase
  refuses elsewhere; it also would not refuse a wrong route. Three guards came out of the reviews: MVC builds its
  action descriptors lazily, so the host now touches them before `Run`, which makes the refusal a failure to start
  rather than a failure on the first request; the convention sees controllers only, so a test walks every routable
  `/api` endpoint and asserts a surface covers it, which catches a minimal-API route too; and a test asserts no
  declared prefix covers another, since `ApiSurfaces.For` takes the first match. Each surface also carries its own
  `Version`, so PP18 can name a document `publishing-v1` without publishing that as the API's version.
- **OpenAPI and the reference UI.** One document per surface, each including only its own group, so PP18's publishing
  document cannot pick up admin routes and the admin document cannot pick up publishing routes. `/openapi/v1.json` is
  unchanged. `Scalar.AspNetCore` 2.18.3 serves the reference UI at `/scalar/v1` in Development only; the package
  embeds its script, which this app serves, and the default CDN fonts are off, so reading the documentation fetches
  nothing from the internet (a test asserts the page carries no `https://` URL and that both scripts answer 200). The
  Aspire dashboard links it on the `apiservice` resource in local Development only. Publishing the publishing-API
  document (API-009) stays with PP18.
- **API reachability (PP0.8's note).** The gateway references `apiservice` and reports reachability in its own
  `/health`: any HTTP answer counts as reachable - 401, 404, 503 - and only a refused connection, a DNS failure, or a
  timeout does not. Unreachable is **degraded**, not unhealthy, so a brief API outage does not take the gateway down
  with the admin app. The check is untagged, so `/alive` never calls the API, and the probe client has its resilience
  handlers removed, because a probe answers now or not at all. The gateway does not `WaitFor` the API: an API restart
  must not keep the admin app from loading.
- **Deferred with owner approval:** per-IP limits on the authentication routes, which PP1.2c recorded for this prompt,
  move to PP1.8. Per-IP partitioning before trusted-proxy configuration would put every request behind Front Door's
  address in one bucket - worse than today's global ceiling.
- **Not in this prompt:** the session cookie and sign-in (PP1.6); stripping forwarded and identity headers, CORS,
  antiforgery (PP1.7); security headers, body limits, trusted proxies (PP1.8); idempotency (PP1.9); the publishing
  surface, its document, and its edge route (PP18); serving the built admin files in production (PP19).

- **Integration tests share the running system.** The two end-to-end gateway tests use the `MigratedDatabase`
  collection fixture's running AppHost instead of starting their own. Starting one more was enough to tip the suite
  over: nine classes each bringing up SQL, Redis, Azurite, and five projects timed 35 tests out at five minutes. On the
  shared fixture the whole integration suite passes in 1m43s. The hand-kept list of classes that start their own
  AppHost is still the limiting factor, which is PP7.2a's recorded job.

Recorded for later prompts:
- **PP1.6/PP1.7:** the `admin-spa` route still passes `Cookie` through to the dev server, and the forwarded `/api/v1`
  route uses YARP's default `X-Forwarded` transforms. Both are PP1.7's to pin down with tests, together with dev HTTPS
  before the `__Host-` cookie tests.
- **PP18:** add the publishing surface to `ApiSurfaces` (`api/publishing/v1`) with its own document, and route it at
  the edge rather than through the gateway - the gateway's `/api` fallback already refuses it, and a contract test
  should keep it refused.
- **PP19/PP19.2:** production still has no SPA route; `/health` and `/alive` are Development-only, so the reachability
  report is a local signal until PP19.2 maps the probes for Container Apps.
- **Recorded from the reviews rather than fixed:** the logical name `apiservice` appears in the gateway's route
  configuration, the reachability probe, and the AppHost resource name, with no single constant tying them (the wiring
  test pins the reference, so a rename is caught); there is no test that a host carrying a bad controller route fails
  to start, only unit tests of the convention that would refuse it; `Scalar.AspNetCore` ships in production builds
  although nothing maps it outside Development, which the Production tests confirm is inert.
- **Pre-existing, unrelated:** `MigrationWorkerTests.Transient_errors_are_retried_then_fail_when_retries_run_out` and
  `Stopping_mid_run_exits_with_failure_and_logs_a_cancellation_not_an_error` fail at HEAD (ebd42b0) on this machine,
  verified in a clean worktree: the `ResettingSqlEndpoint` fake no longer provokes an EF retry (0 observed, 2
  expected). Nothing in this prompt touches that path.

Verification: `dotnet build PantryPress.slnx` (0 warnings), `dotnet test PantryPress.slnx` (336 of 338 passing; the
only red is the pre-existing `MigrationWorkerTests` pair above, which fails identically at HEAD), `dotnet format
PantryPress.slnx --verify-no-changes` (clean), and 46 new test cases: route matching and the problem 404 for every
non-forwarded `/api` path, a failed forward, the forwarded-prefix table against `ApiSurfaces`, the surface invariants
and the endpoint scan, the convention's refusals, the reference UI in Development and its absence in Production,
reachability healthy and degraded, liveness never probing, and the AppHost wiring. The end-to-end half runs on a real
Aspire AppHost: the admin API answering through the gateway at `app.localhost`, the publishing path refused there, the
gateway reporting `Healthy` against the live API, and `/openapi/v1.json` and `/scalar/v1` served by the running
ApiService. No separate `aspire run` was needed for this prompt - those tests bring up the same application model -
and a module-edge probe confirmed the new boundary test fails when an Accounts file reaches into Platform. Reviewers:
api-contract-checker and architecture-reviewer; both found the missing problem shape on a failed forward, which is
fixed above, and their remaining findings are either applied or recorded here.

### PP1.6 BFF session and cookies - done

```text
SCOPE: Implement BFF sign-in, sign-out, and session refresh with a __Host- prefixed, host-only, Secure,
HttpOnly, SameSite=Lax cookie.
CONSTRAINT: ACCT-002, PSEC-003, PP-D13; gateway.md and auth.md.
RESTRICTION: The browser never sees or stores a token.
BEHAVIOR: Plan, wait for approval, implement with cookie and cookie-tossing tests from a sibling subdomain.
```

*PP1.6 delivery note (done):*
- **The gateway holds the session; the API holds the truth (owner-approved plan).** `POST /api/v1/account/session`,
  `POST …/session/second-factor`, `GET …/session`, and `DELETE …/session` are answered by `PantryPress.Gateway`
  itself at YARP order 0 - ahead of the forwarded route (1) and the `/api` problem 404 (2) - because the gateway owns
  the cookie (gateway.md). It holds no rules: it asks ApiService, relays the API's problem document for a refusal a
  person is meant to read, and writes a cookie. `api-contract.md` and `gateway.md` now say so.
- **Two `__Host-` cookies.** `__Host-pp-session` for a session that may act (8-hour sliding, browser-session, not
  persistent) and `__Host-pp-pending` for a sign-in that owes its second step (5 minutes, fixed). Both are
  `Secure` in **every** environment, `HttpOnly`, `SameSite=Lax`, `Path=/`, with no `Domain` - the prefix plus the
  absent `Domain` is what stops a sibling tenant subdomain from writing one (PP-D13, PSEC-003). Two schemes rather
  than one claim, so a half-finished ticket is not even readable as a complete one. The second cookie was not in the
  prompt; it is what made "a right password reaches nothing" true.
- **The ticket is an account id and that account's security stamp - never a token.** The gateway forwards both as
  `X-PP-Account` and `X-PP-Stamp`, with `X-PP-Mfa` when the second step was passed, behind `X-PP-Gateway`: a secret
  the AppHost generates for those two processes alone and compares in constant time. Inbound `X-PP-*` and `Cookie`
  are stripped from every forwarded request. The headers carry no authority: ApiService reloads the account on every
  request, compares the stamp, and builds the claims - roles included - from the database, which is what makes a
  changed password, a changed second factor, or a revoked `PlatformAdmin` role end a session at its **next** request
  (ACCT-005), not whenever a cache expires. The cost is one keyed read per authenticated admin request.
- **`api/internal/v1`, a fourth API surface, is the gateway's alone.** It carries the two credential checks. The
  BFF's `/api` fallback already refuses anything that is not `/api/v1/...`, every route on the surface answers a
  plain 404 without the secret, and `ApiSurfaceConvention` now refuses to start a host whose internal-surface
  controller forgets that guard. Its OpenAPI document exists in Development only. **PP18 must keep it off the edge**
  when ApiService gets its own Front Door route.
- **The second step is bound to the first.** The half-finished ticket carries the stamp, and
  `ISessionFacade.CompleteSecondFactorAsync` checks it **before** the code and before anything is counted against the
  account. Without that, a holder of the shared secret could have turned "has a code" into "is signed in" without a
  password, and could have locked a named blogger out with wrong codes. Both are tested.
- **Sessions survive the requests that rotate the stamp.** `password/change` and `two-factor/setup|enable|disable`
  carry `[RefreshesSession]`, which returns the new stamp in `X-PP-New-Stamp`; a response transform re-issues the
  cookie against it. So the account's *other* sessions end and the caller's own carries on, which is what the plan
  promised. `recovery-codes` has no attribute: regenerating codes does not rotate the stamp.
- **A session that is over says so.** A stale stamp, a missing account, or a session that never passed a required
  second step gets 401 `session-ended` plus `X-PP-Session: ended`; the gateway clears its cookie and strips the
  header, so a person is told they were signed out instead of clicking into a wall of 401s. Neither that header nor
  `X-PP-New-Stamp` ever reaches a browser.
- **Refusals the blogger reads, and failures we own.** Only 400, 409, and 429 from the internal surface are relayed
  (with `Retry-After` when present). Anything else - a 404 from a mismatched secret, a broken API - is logged as an
  error and answered with the gateway's own 502, because "we couldn't find that" on a sign-in form is a dead end.
  The session client also has its resilience handlers **removed**: the standard handler treated the lockout 429 as
  transient, waited out the API's `Retry-After`, and turned "wait 15 minutes" into a 30-second timeout and a 500. A
  test caught it.
- **Approved defaults, as stated in the plan:** sign-in refusals are 400 `invalid-credentials`, one neutral answer
  word for word for an unknown address and a wrong password (timing equalized); a locked account gets 429
  `too-many-attempts`, which does disclose that the address exists; an unverified email can sign in (ACCT-001 gates
  publishing, not sign-in), and the session reports `emailVerified`.
- **Dev HTTPS decided (closes PP0.7's note).** The AppHost now shows only the gateway's HTTPS address at
  `app.localhost`; the plain one moves to the resource details, because a browser will not keep a `Secure` cookie
  over HTTP. `Secure` is never relaxed for Development.
- **Review fold-ins.** From `architecture-reviewer`: the stamp binding above; the "two-step sign-in must have been
  passed" rule moved out of the authentication handler into `ISessionFacade.ResolveAsync` (ARCH-002), where it is
  unit-testable and cannot be forgotten by a second surface; the relay allow-list and `Retry-After`; `Cookie`
  stripped on the Development `admin-spa` route too (a PP0.7 carry-over); a startup refusal when configuration has no
  `api-v1` route, since the whole identity layer keys on that id; the dead response-header lists now drive the
  transform; the `emailVerified` claim added to the half-finished ticket. From `api-contract-checker`: the rule and
  decision records above; the gateway's problem vocabulary completed and pinned against `ApiProblems` for every
  status, code and title alike; a test that the gateway's own `/api` endpoints are exactly the four session routes
  plus the fallback, and that the session path sits under the declared admin prefix; parity tests for the duplicated
  `SessionStart` record and the header names, with the gateway reading `SecondStepRequired` as `bool?` so a rename
  fails the sign-in instead of handing a complete session to an account that owes a second step; the internal
  document's scope, and its absence outside Development; `SessionView` moved to `PantryPress.Gateway/Contracts/`.
- **Not in this prompt:** CORS, antiforgery, and `X-Forwarded-*` (PP1.7 - this prompt pulled forward only the
  inbound `X-PP-*` and `Cookie` stripping its trust model needs); per-IP limits (PP1.8); idempotency (PP1.9); the
  admin app's sign-in screen and typed client (PP2); "remember me".

Recorded for later prompts:
- **PP1.7:** until antiforgery lands, a cross-site POST to the sign-in route is held off only by `SameSite=Lax` plus
  the JSON content type forcing a preflight nothing answers. A forced-login CSRF is the gap.
- **PP1.8:** the API's sign-in limiter is one global 300-a-minute window, so one caller can turn sign-in off for
  everyone for up to a minute, and a spray across many accounts is capped only by per-account lockout. Per-IP
  partitioning needs trusted proxies first (PP1.5's reasoning), so it stays here - with that consequence stated.
- **PP1.9:** sign-in, the second step, and sign-out take no `Idempotency-Key`. A replayed *stored* sign-in response
  must never re-issue a cookie without re-checking credentials.
- **PP1.11:** sign-out clears the browser's cookies but revokes no ticket - there is no server-side session store, so
  a stolen cookie works until it expires (8 hours) or the stamp rotates. A revocation list belongs with the audit log.
  Also: the lockout 429 still carries no `Retry-After` (PP1.3's note), while the rate limiter's does.
- **PP2:** the four session routes declare their shapes as endpoint metadata but have no OpenAPI document, so the
  admin client is written by hand for sign-in until the BFF publishes one.
- **PP19:** the gateway's data-protection key ring is neither persisted nor shared, so **the gateway must run
  single-replica** until it is: a second replica cannot read the first's cookies, and every restart signs everyone
  out. It must move to storage protected by Key Vault with ApiService's.
- **Recorded from the reviews rather than fixed:** `ResolveAsync` and `CurrentStampAsync` accept a
  `CancellationToken` they cannot pass on, because Identity's `UserManager` lookups take none; there is no catalogue
  test asserting every problem code across the five files that declare one is unique and kebab-case; the declared 400
  type on the session controller is `ValidationProblemDetails` while a refusal is a plain problem (surface-wide,
  pre-existing); `GET …/session` answers 401 `sign-in-required` on a normal cold start, which the admin app must not
  show as "you were signed out" (that is `session-ended`); and no test proves the host refuses to start without the
  `api-v1` route, only that the check is there.
- **Pre-existing, unrelated:** the `MigrationWorkerTests` pair recorded at PP1.5 still fails, verified in a clean
  worktree at HEAD (9333ff9) with this change absent: 2 failed, 2 passed, identical messages.

Verification: `dotnet build PantryPress.slnx` (0 warnings), `dotnet test PantryPress.slnx` (407 of 409 passing; the
only red is the pre-existing `MigrationWorkerTests` pair above), `dotnet format PantryPress.slnx
--verify-no-changes` (clean), and 71 new test cases: cookie attributes in Development and Production, the three
cookie-tossing shapes a browser would allow (another name, another key ring, a tenant host) and the sign-out clear;
the sign-in flow, the half-finished stage and its refusal on every forwarded route, the second step, a wrong code, an
expired half-finished sign-in, `Retry-After`, and the 502 for an answer that is not the blogger's business; identity
forwarded, a client's own identity headers stripped signed in or not, no `Cookie` forwarded on either route, the
session-ended clear and the stamp refresh; on real SQL, credentials and the second step including lockout counting,
the neutral refusal, a code without a real first step counting nothing, a stamp that moved mid-sign-in, the internal
surface's 404 without the secret, the forwarded scheme's 401s, `session-ended` with its header, roles read per
request, and the `PlatformAdmin` grant ending a running session; the cross-assembly parity tests; the internal
surface's document and its absence in Production; and the AppHost secret reaching exactly two resources. The
end-to-end half signs in through the real gateway into the real ApiService on SQL at `app.localhost` and reaches a
signed-in route. `aspire run` then proved the part no in-memory test can: every resource healthy (the gateway
reporting `Healthy` with the API reachable, the admin app served through it), and over **real TLS** at
`https://app.localhost` a sign-up and sign-in that set `__Host-pp-session` with exactly `path=/; secure;
samesite=lax; httponly` and no `Domain`, `Max-Age`, or `Expires`, cleared the half-finished cookie, reached
`/api/v1/account/two-factor` with 200 holding only that cookie, and got 401 without it. Reviewers:
`architecture-reviewer` and `api-contract-checker`; every major finding is either fixed above or recorded here.

### PP1.7 Header sanitization, CORS, and antiforgery - done

```text
SCOPE: Strip untrusted forwarding headers, set strict CORS, and require antiforgery on state-changing
requests through the gateway.
CONSTRAINT: ACCT-002; gateway.md.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP1.7 delivery note (done):*
- **Three checks ahead of routing, in the order an attack meets them (owner-approved plan).** Header hygiene first,
  so nothing downstream - routing, the session, the proxy's transforms - ever reads a client's claim about the hops in
  front of us; then closed CORS, which answers a preflight here; then the `Origin` check on a write; then the
  antiforgery token. All four sit in front of the endpoints, so no route can be written later that forgets them. The
  gateway still holds no rules and touches no database.
- **The gateway believes nobody about the hops in front of it.** `Forwarded`, `X-Forwarded-For`, `-Proto`, `-Scheme`,
  `-Host`, `-Port`, and `-Prefix` come off **every** inbound request, on every path, and the proxy then declares its
  own `X-Forwarded-*` with `ForwardedTransformActions.Set` rather than inheriting YARP's defaults: appending would
  hand a client's invention to ApiService as the first value of a list it had every reason to trust. The cost is
  recorded, not hidden: until PP1.8 adds the trusted-proxy step - which must run **ahead** of this strip - the gateway
  cannot see a real client address, so the per-IP rate limits gateway.md calls for have nothing to partition on yet.
- **CORS is closed on purpose, not by omission.** The default policy allows no origin, which means a cross-origin
  preflight is answered here (204, no `Access-Control-Allow-*`) and never forwarded. CORS only asks a browser not to
  *read* an answer, though, so a state-changing request whose `Origin` is not this exact scheme, host, and port - or is
  opaque, as a sandboxed frame sends - is refused outright: 403, code `cross-origin-blocked`. That enforcement was not
  in the prompt; "strict CORS" is not worth much without it, and it turns a cross-site write away on the header alone,
  whether or not it guessed a token.
- **A write under `/api/v1` carries a token the admin app could only have read from this origin.** ASP.NET Core
  antiforgery with `__Host-pp-antiforgery` (the cookie token, `HttpOnly`) and `__Host-pp-xsrf` (the request token, the
  one piece the app is meant to read), echoed in `X-PP-Xsrf`. Both cookies are `Secure`, `Path=/`, `SameSite=Strict`,
  with no `Domain`: the `__Host-` prefix is what stops a sibling tenant subdomain writing either (PSEC-003). The
  gateway's own session routes are included - a sign-in a stranger triggers is a forgery too - and the token is
  stripped before anything is forwarded, like the cookies. A read under `/api/v1` mints a pair when the browser has
  none, which is what the admin app's first call at startup does; a refusal mints one too, so a token that went stale
  for an honest reason (a cleared cookie, a gateway restart with a new key ring) costs a retry rather than a reload.
- **The token is bound to this origin, not to an account - and that took an explicit `UseAuthentication()`.** A
  `WebApplication` inserts authentication ahead of every middleware of its own accord, which silently bound each token
  to whoever was signed in when it was minted: the first write after a sign-in was then refused, because the app was
  still holding the token it read before. Calling `app.UseAuthentication()` ourselves, **after** the boundary checks,
  puts it where it belongs and leaves the token unbound, so one lifecycle rule replaces four re-minting points and no
  valid token is refused because the session underneath it moved on. What binds the token to us is the `__Host-`
  prefix, the same-origin policy that keeps another site from reading the cookie, and the `Origin` check. Nothing
  downstream changed: the session routes and the proxy read the session themselves.
- **Over plain HTTP the admin surface is read-only.** The cookie carrying the token is `Secure`, so there is nothing
  to hand out and nothing to accept: a read works, a write is refused with the same `antiforgery-failed` document
  rather than failing some other way. Nobody meets the admin app this way - the edge is HTTPS and locally it is
  `app.localhost` over TLS - and PP1.8 adds the redirect and HSTS that say so.
- **The tests now hold a browser's end of the bargain.** `GatewayFactory`'s browser carries the token the way PP2 will
  configure Angular's `HttpClient` - read it from the cookie, echo it in the header, fetch one with a read first - and
  every client it makes talks to `https://app.localhost`, because that is the only way the gateway is ever reached. The
  end-to-end half now runs over **real TLS** against the Aspire host, with the certificate unchecked because the test
  presents the `app.localhost` host while connecting to the local endpoint.
- **PP2:** the admin client must set Angular's `withXsrfConfiguration` to `__Host-pp-xsrf` and `X-PP-Xsrf`; there is no
  HTTP client in the admin app yet, so the names are written down in `gateway.md` rather than wired. The new 400 and
  403 are declared on the four session routes as endpoint metadata only, like the rest of their shapes, until the BFF
  publishes a document.
- **PP19:** antiforgery tokens are protected by the gateway's data-protection key ring, which is still neither
  persisted nor shared, so a restart invalidates every outstanding token (the re-mint on refusal is what keeps that
  from being visible) and the single-replica constraint recorded at PP1.6 now covers tokens as well as cookies.
- **Recorded rather than fixed:** a preflight's 204 comes from the CORS middleware, so it is the one answer under
  `/api` that is not a problem document - correct for CORS, and there is no body a browser would read; the two new
  problem codes live beside their middleware, as `SecondFactorRequiredCode` does, rather than in `GatewayApi`'s
  status-keyed catalogue; and an empty `Origin` header is untested because `HttpClient` will not send one.
- **Pre-existing, unrelated:** the `MigrationWorkerTests` pair recorded at PP1.5 still fails, unchanged.

Verification: `dotnet build PantryPress.slnx` (0 warnings), `dotnet test PantryPress.slnx` (452 of 454 passing; the
only red is the pre-existing `MigrationWorkerTests` pair), `dotnet format PantryPress.slnx --verify-no-changes`
(clean), and 45 new test cases: each forwarding header stripped on its own and the whole list at once, signed in and
not, on the admin route and the Development SPA route, with the API shown exactly the one value the gateway can see;
a preflight answered here with no CORS headers and nothing forwarded on both the forwarded route and a session route;
no `Access-Control-Allow-Origin` on any answer; a write refused for another origin, our host on another scheme, our
host on another port, our host as a prefix of theirs, and an opaque origin, with the sign-in case proving the API is
never asked; a write from the app's own origin and a write with no `Origin` at all going through; every unsafe method
refused without a token on a forwarded route and on all three session routes, with neither the API nor the internal
session call reached; the cookie alone, the header alone, a mismatched pair, and a pair minted by another gateway all
refused; a matching pair accepted and the token not forwarded; the bootstrap read's two cookies and their attributes
in full; no second mint for a browser that already has one; the re-mint on refusal letting the next attempt succeed;
one token surviving a sign-in and a sign-out; reads needing nothing; plain HTTP read-only; `/api/publishing/v1` still
answering PP1.5's 404 rather than a token puzzle; the SPA route not guarded; and the guarded path pinned against the
forwarded route's configured path. Reviewers: `architecture-reviewer` and `api-contract-checker`.

### PP1.8 Edge hardening - done

```text
SCOPE: Add security response headers, body size limits, and trusted-proxy configuration to Gateway,
ApiService, and Site.
CONSTRAINT: PSEC-002 (admin side); backend.md.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

- **One shared layer, opted into per host.** `PantryPress.ServiceDefaults/EdgeHardening/` holds the four pieces -
  security headers, trusted proxies and the forwarding strip, body limits, the HTTPS redirect - because Gateway,
  ApiService, and Site owe the same primitives and ServiceDefaults is the only project all three reference. What each
  one owes *differs*, though, so nothing is applied by `AddServiceDefaults()`; each host says what it wants and the
  differences are the interesting part. CLAUDE.md's layout line and `aspire.md` were widened to say so (approved).
- **The trusted-proxy step is what makes PP1.7 work in production, not just what per-IP limits were waiting on.**
  Behind Front Door, TLS ends at the edge: `Request.IsHttps` is false and `Request.Host` is the container's, so
  antiforgery would refuse every write as plain HTTP and the same-origin check would refuse it as cross-origin. The
  step runs **ahead** of PP1.7's strip, reads `X-Forwarded-For`, `-Proto`, and `-Host` from a peer listed in
  `Edge:TrustedProxies`, and the strip then takes whatever is left off every request. It is **empty by default**, and
  empty means the middleware is not registered at all rather than configured to trust nothing - there is no
  ambiguity about what an empty allow-list means. `ForwardLimit` counts the believable hops; the tests prove a known
  peer is believed, a stranger saying the same thing is not, and two hops do not get through one.
- **The strip grew the families PP1.8 actually started reading.** `X-Azure-FDID`, `X-Azure-ClientIP`,
  `X-Azure-SocketIP`, `X-Original-Host`, `X-Original-URL`, `X-Real-IP`, `X-ProxyUser-Ip` - `X-Azure-FDID` above all,
  because PP9.3 proves a request came through Front Door with it and a client that could forge one would walk past
  that check before it was written.
- **ApiService believes an address behind the secret, not an allow-list.** Pod addresses are not knowable in advance;
  the gateway's shared secret already is the thing this service believes an identity on (PP1.6), so it is what it
  believes an address on too. Any other caller - the publishing API's own edge route at PP18 - has its forwarding
  headers removed and gets no say. The forwarded *host* is deliberately not applied: no admin route reads it, and
  the one place a host decides anything is the public tier, where PP9.3 owns the rule.
- **The public site believes nobody at all** (PSEC-004). Its site resolution is Host-only, and proving a request came
  through the edge rather than straight at the origin is PP9.3's; until then the strip is the whole rule.
- **The headers are written on the response's start**, so the answers that never reach an endpoint - a 413, a
  cross-origin 403, an antiforgery 400, a problem 404 - carry them too, which is exactly when a missing header would
  matter most. `X-Frame-Options: DENY` here is what PP1.7's `SuppressXFrameOptionsHeader` was making room for. An
  `/api` answer gets `default-src 'none'; … sandbox`, because JSON is not a document; a document gets the admin
  app's own policy, looser in Development for the dev server's sake and tightened by PP19 with a nonce.
- **Where the surfaces differ, they differ for a reason.** `Referrer-Policy` is `no-referrer` on the admin side and
  `strict-origin-when-cross-origin` on the public site, because a blogger's outbound links are credited back by the
  referrer. `Permissions-Policy` denies everything except `screen-wake-lock=(self)` on the public site, for cook
  mode. HSTS is one year with `includeSubDomains`, **no `preload`** (a one-way door owned by browser vendors), on
  the gateway and the public site alone and outside Development only, so no developer's browser is pinned. Only the
  gateway redirects plain HTTP to TLS, with 307 so a write keeps its method and body: the internal APIs are reached
  over plain HTTP inside the environment, and a redirect there would break the system rather than harden it.
- **Body limits are refused on the declared length, before anything reads one.** 1 MiB on the admin side, 64 KiB on
  the public side, where everything a reader sends is small by rule. Early on purpose: the gateway would otherwise
  stream an over-sized body to ApiService and turn a 413 into a 502, and an antiforgery check that parses a body is
  work an anonymous caller must not be able to ask for.
- **The gateway answers its own host check.** The framework's host filtering would do this with a bodiless 400,
  which would be the one answer under `/api` that is not a problem document, so a host outside `Gateway:Hosts` gets
  the gateway's neutral problem 404 instead - a tenant site host included, since Front Door routes those elsewhere.
  `Gateway:PublicOrigin`, when set, is what the same-origin check compares against, so that check stops depending on
  proxy configuration being right (an earlier PP1.7 review's suggestion).
- **The deferred limit landed** (approved as part of this prompt; PP1.5, PP1.6, and PP1.7 each recorded it here).
  The gateway limits its two sign-in routes per address, 20 a minute by default. ApiService partitions its anonymous
  account routes by the address the gateway vouches for (`AnonymousAccountPerIpPerMinute`, renamed from
  `AnonymousAccountPerMinute` so the name says what it means), and its sign-in ceiling stays **global on purpose**:
  only the gateway reaches that surface, it calls with a client of its own rather than through its proxy, and the
  gateway already partitions sign-in by address in front of it. That closes PP1.6's note that one caller could turn
  sign-in off for everyone.
- **PP1.7 fold-in (approved):** a write with no `X-PP-Xsrf` header is refused before `ValidateRequestAsync` is
  called. ASP.NET Core's token store falls back to the posted form for a form content type, so a token-less
  multipart write would otherwise have its whole body parsed - and a malformed one throws `InvalidDataException`,
  which escapes the antiforgery `catch` and makes a 500 of a documented 400.
- **Three existing tests changed, and one deliberately lost its old meaning.** PP1.7's "over plain HTTP the admin
  surface is read-only" is now "over plain HTTP nothing is served": the redirect answers before the token question
  arises, and the scheme guard behind it is a backstop rather than something a caller meets. Two integration tests
  moved from the gateway's http endpoint to its https one, and the tenant-host cookie test now ends at the host
  check rather than at the ticket (that a ticket this gateway did not write names nobody is still proven on its own
  host, in the test above it).
- **The reviews changed the shipped design in four places, and all four were worth it.**
  - *A deployed host now refuses to start trusting nobody.* Everything the empty `Edge:TrustedProxies` default costs
    is invisible locally, because Kestrel terminates TLS itself in a local run - so an unconfigured production would
    have had the per-address limits collapse into one bucket **tighter** than the ceilings they replaced (20 a
    minute for every caller on earth, where PP1.6 recorded 300), no HSTS, and every admin write refused. It says
    who its proxy is or sets `Edge:TrustedProxies:TrustNobody` in writing.
  - *The redirect is registered only where the scheme is knowable* - Development, or a deployment that named a
    proxy. An HTTPS port configured without one would answer 307 to the address the edge had just come from, and
    the admin app would be an infinite loop. The two are coupled in code rather than in two lines of IaC that have
    to agree.
  - *HSTS on the public tier drops `includeSubDomains`.* DOM-001 allows a custom domain at its apex, and a year of
    it from `example.com` pins `mail.example.com`, `shop.example.com`, anything the blogger runs - on a domain that
    is not ours, not undone by leaving PantryPress. The gateway keeps it; its host is ours.
  - *Believing a proxy about the host became a separate decision from believing it about an address.*
    `TrustedProxyOptions.ForwardHost` is off by default and the public tier leaves it off: on that tier the host is
    the tenant (PSEC-004), and one CIDR in configuration would otherwise have made tenant selection header-settable
    with no test turning red. The gateway turns it on and bounds it to `Gateway:Hosts`.
- **Also from the reviews:** the public tier's 413 was a bare framework document with no `code` - the shared
  middleware now states the vocabulary itself, so a host whose own problem vocabulary has not been written yet
  (PP2, PP7) still answers a document a person can read; the 413 is written through `Results.Problem` rather than
  `IProblemDetailsService` directly, because that service declines to write when the caller's `Accept` names
  neither JSON nor `*/*` - a browser form post, which is exactly the shape of an over-sized upload - and the caller
  would have got a bodiless 413; 413 is declared globally on ApiService beside 429 and 500 and on the gateway's
  session group, since the cap sits ahead of every route; `Gateway:PublicOrigin` is compared as an origin rather
  than as the string someone typed; the Privacy Sandbox advertising features are denied alongside the device ones,
  which is the consistent position for a platform whose analytics are cookie-free and whose ads are opt-in; and the
  local host names moved out of the deployed `Gateway:Hosts`.
- **Recorded rather than fixed:** a chunked body that declares no length is enforced by Kestrel only when something
  reads it, which for a forwarded request happens inside YARP, so an over-sized chunked write surfaces as a 502
  rather than a 413 - real clients send `Content-Length`, and PP6 is where chunked uploads become real; the body
  cap is one number per host and cannot be raised per route, which PP6 (media) and PP18 (publishing uploads and
  larger publish payloads) will each need, and both will have a route to hang it on and a test to prove it;
  `HTTPS_PORT=443` is PP19's to set alongside the trusted peer, not instead of it; nothing enforces the middleware
  order the comments insist on, so a future host could reverse the trusted-proxy step and the strip and still
  compile (an ordered composite would fix it); where the gateway forwards, a security header ApiService set itself
  is what the browser gets, because the writer does not overwrite - the values agree today and a test now pins
  which wins; ApiService hand-rolls a small forwarding parser beside the framework-based one, because its trust
  gate is a secret rather than an address; the public origin has no rate ceiling of its own and no deliberate cache
  headers yet (PSEC-001, PP9.4); the placeholder public CSP still lacks `frame-src`, `media-src`, `worker-src` and
  a reporting endpoint, and `fullscreen=(self)` will block fullscreen on an allow-listed video embed, all of which
  PP9.6's generator must handle; and both health endpoints short-circuit the moment they are routed, ahead of every
  edge middleware, so a probe's answer carries no security headers and meets no host check (correct, and the
  exemptions in the redirect and the host check are belt to that braces).
- **Not in this prompt:** Front Door configuration, `X-Azure-FDID` origin trust and WAF rules (PP9.2, PP9.3), the
  generated per-site CSP (MON-005, PP9), media upload limits (PP6), Worker hardening (it has no public surface),
  idempotency (PP1.9), and the PP1.7 contract backlog an earlier review raised - the missing `ProducesProblem`
  metadata on the session routes above all, which is a separate fix-up and is **not** closed by this prompt.
- **Pre-existing, unrelated:** the `MigrationWorkerTests` pair recorded at PP1.5 still fails, unchanged.

Verification: `dotnet build PantryPress.slnx` (0 warnings), `dotnet test PantryPress.slnx` (514 of 516 passing; the
only red is the pre-existing `MigrationWorkerTests` pair), `dotnet format PantryPress.slnx --verify-no-changes`
(clean), and 62 new test cases: every header pinned by exact value on a forwarded answer, a problem 404, a session
route and the SPA catch-all, and on each refusal that never reaches an endpoint; the API policy against the document
policy, and the Development document policy against the strict one; HSTS present outside Development, absent
locally, absent over plain HTTP, and without `includeSubDomains` on the public tier; the redirect preserving path,
query and method, skipping both probes, and not registered at all where the scheme cannot be known; a known peer
believed about the address and the scheme, a stranger and an unconfigured host believed about neither, one hop out
of two, a peer bounded to the gateway's own host list, and the plain-HTTP write that only works because of that
step; each rewriting-proxy header stripped on its own, the Azure family included; a foreign host, a suffix attack, a
trailing dot and an uppercase spelling against the host check, with a probe answering on any host; the 413 refused
on declared length with its code, title, `traceId` and `no-store`, nothing forwarded, a body at the limit passing,
and a refusal that still has a body for a caller sending `Accept: text/html`; sign-in limited per address with
`Retry-After` and the refused attempt never reaching the API, and a second address with its own allowance;
ApiService's address believed from the gateway's secret and not from a caller without it; the deployed host that
refuses to start rather than trust nobody by accident; the shared rule on its own small host, proving that believing
a peer about an address is not believing it about a host; and on the public tier the reader headers, the API policy
on a reader endpoint's path, the body cap at and over the limit, and four tenant host spellings answered alike. The
end-to-end half runs against the real AppHost: real Kestrel refusing an over-sized declared length with the API's
problem shape, the headers on a real TLS answer, the neutral 404 for a foreign host, plain HTTP redirected, and the
probe that is not. Reviewers: `architecture-reviewer`, `api-contract-checker`, and `public-site-reviewer`; every
blocker and major finding is either fixed above or recorded here.

### PP1.9 Idempotency foundation - done

```text
SCOPE: Add an idempotency-key store and middleware for unsafe requests that opt in, returning the stored
result on replay.
CONSTRAINT: POST-005, API-005; backend.md.
RESTRICTION: Keys are scoped to the caller and expire (DECIDE 24 hours).
BEHAVIOR: Plan, wait for approval, implement with replay and concurrency tests.
```

- **DECIDE closed at its default:** a key is remembered for **24 hours** (`Idempotency:Retention`). An unfinished claim
  holds the key for a **5-minute lease** (`Idempotency:Lease`) before a retry may take it over; a retry meanwhile gets
  409 with `Retry-After: 1`, because the request holding the key usually finishes in well under a second.
- **Opt-in per write, and only where it is safe.** `[Idempotent]` (optionally `Required = true`) on an action. The host
  refuses to start when it sits on a read, on a route without a signed-in caller (keys are scoped to the caller -
  `account:{id}` today), beside `[AnswersWithSecret]` (new; on two-factor `setup`, `enable`, and `recovery-codes`),
  beside `[RefreshesSession]`, or on the gateway's internal surface. Controllers only: a minimal endpoint would not be
  checked, and ApiService maps none under `/api`.
- **The store** is one SQL table in the shared kernel (`Managers/Idempotency`; migration `IdempotencyRecords`, purely
  additive), primary key (`CallerScope`, `Key`) in a binary collation so keys are case-sensitive. Not site-owned data
  (PP-D06): the caller isolates it, and the fingerprint - SHA-256 over caller, key, method, path and query, and body -
  carries the site through the path. A claim is an insert, so concurrent first requests cannot both win; takeover,
  completion, and release are conditional on the lease token, so a request whose claim was taken over can change
  nothing. The store uses its own context, never the request's, and recognises its own row when the connection's
  retry policy re-sends an insert that did land; an insert that failed for any reason but a race is thrown, not
  retried.
- **The middleware** runs after authentication, authorization, and the rate limiter. A replay is the stored status,
  body, and allow-listed headers (`Content-Type`, `Location`, `ETag`, `Content-Language`) plus `Idempotent-Replayed:
  true` - never a cookie or the gateway's session headers. Stored: every answer below 500 but 401, 408, and 429, so a
  refusal is replayed and the client sends a new key after fixing the cause. An opted-in write **runs to its end even
  when the caller goes away**: the request's abort token is withheld from the route and a gone caller's stream stops
  being written to while the copy carries on, so the retry of a lost answer gets the whole answer. That was a review
  finding against the first cut, which would have released the key or stored a cut-short body; a test simulating the
  disconnect proves it, and fails when the fix is taken out. Answers over 1 MiB, or with headers over 4,000
  characters, are not stored, and the key is released.
- **Problems:** 400 `idempotency-key-invalid` and `idempotency-key-required`, 409 `idempotency-key-in-use`, 422
  `idempotency-key-reused`, following the IETF Idempotency-Key draft. OpenAPI documents the header (with its pattern
  and the configured retention), `Idempotent-Replayed` on success, `Retry-After` on the 409, and the 400/409/422
  answers where a route or its controller has not declared its own. The gateway passes the key and the marker through.
- **Seam reconciled:** `backend.md` and `architecture.md` gave idempotency to the facade. Key replay is now stated as
  host plumbing ahead of MVC, and the facade keeps making its own work safe to repeat. `api-contract.md` holds the
  header's rules; the decisions record closes the DECIDE item.
- **Not delivered from the PP1.3 backlog (above):** `password/change`, `password/reset`, and `two-factor/enable` were
  recorded as opt-in targets. None of them can be one. `reset` is anonymous, so it has no caller to scope a key to;
  `change` and `enable` rotate the security stamp, so the retry of a lost answer carries the old stamp and is refused
  as signed out before the key is read, and a replay could not carry the new stamp anyway; `enable` also answers with
  recovery codes. The obligation moves to the facades: make each safe to repeat (a `change` whose new password is
  already the current one succeeds; a `reset` link already used by the same request reports success). **Open.**
- **Recorded for later prompts:**
  - **PP1.10 or the next jobs prompt:** schedule `PurgeExpiredAsync` from the Worker. Until then expired records are
    ignored and overwritten but never deleted. **This must ship before or with the first route that opts in**, because
    stored answers will then hold site data.
  - **PP2:** site membership must be decided by an authorization policy ahead of the idempotency step - a replay never
    reaches MVC filters or the facade, so a membership check there would let a replay outlive a revoked membership for
    24 hours. Put the resolved `SiteId` into the scope or the fingerprint (tenancy.md rule 8: the path's slug can be
    renamed), which needs `CallerScope` widened past 80 characters; consider not storing 403 and 404 once refusals
    depend on membership; give site deletion a way to remove these records; and add the two-site cases - one account in
    two sites with one key (422, nothing created in B), membership revoked inside the retention (404, not a replay), a
    renamed slug, a suspended site.
  - **PP18:** a publishing key is a caller of its own (`publishing-key:{siteId}:{keyId}`), never the Owner's account,
    and the convention should check that every opted-in route's scheme yields a scope. Decide `Required` for the
    publishing surface before its first release (changing it later is breaking) and enforce it at startup for every
    write there. Key creation is `[AnswersWithSecret]`. Two keys of one site never replay each other.
  - **Before opting in any route with reader data:** stored answers are not encrypted at rest (PSEC-005); such a route
    stays out until they are.
  - **Atomic completion:** a crash after a facade commits but before the answer is stored re-runs the write once the
    lease ends. Closing it means the facade completes the key in its own transaction.
- **Minor, recorded rather than fixed:** EF logs an error for each insert that loses a race (one line per losing
  concurrent first request); the clustered key on random strings fragments, which a short-lived table tolerates;
  rolling the migration back drops in-flight keys, so retries in that window run again.
- **Local note:** an `aspire run` started during this prompt applied the `IdempotencyRecords` migration to the
  persistent local database. It is additive; nothing to undo.

Verification: `dotnet build PantryPress.slnx` (0 warnings; built to a separate artifacts path, because a running
`aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test
PantryPress.slnx` (587 of 588; the one red, `AdminAppTests.Gateway_serves_the_admin_app_and_keeps_its_own_health_endpoint`,
timed out waiting for the admin dev server while another AppHost was running, and passes on its own). The PP1.5
`MigrationWorkerTests` pair passed in this run. New: 18 API cases against the migrated schema - replay, a different
body or path, ten retries held off while the first runs and twenty racing first requests that run once, two callers
with one key, the 24-hour boundary, a lease taken over with the late finisher changing nothing, a disconnect mid-request
whose retry gets the whole answer, a replay that still needs a signed-in caller, failures released, refusals replayed,
the required and malformed key, quoted and case-sensitive keys, no cookie or session header replayed, and an over-sized
answer not stored; 6 store cases racing claims and takeovers for real against SQL Server, stale leases, release, and the
purge; the rules, key parsing, the salted fingerprint, and which statuses are kept; the startup refusals (a read, an
anonymous or unguarded route, a secret, a session rotation, the internal surface); the OpenAPI header, pattern, response
headers, and a controller's own 400 kept; and the gateway passing the key and the marker through. Reviewers:
`architecture-reviewer`, `api-contract-checker`, and `site-isolation-auditor`; every blocker and major finding is either
fixed above or recorded here.

### PP1.10 Transactional outbox - done

```text
SCOPE: Add a transactional outbox and dispatcher in the Worker with at-least-once delivery and idempotent
handlers.
CONSTRAINT: backend.md; Template G.
BEHAVIOR: Plan, wait for approval, implement with crash and replay tests.
```

*Split (owner-approved 2026-10-24):* building the outbox and moving email onto it at once would be a schema, a job,
provider wiring in a new host, and every Accounts facade. So it runs as one seam each: **PP1.10a** the outbox store,
the Worker's dispatcher, the migration, and the Worker's database wiring, proven with test handlers; **PP1.10b** account
email onto the outbox (`IEmailQueue` stages an `email.send` message whose id is the email's id, facades stage it before
their save, the Worker hosts the email gateway and the development mail sink, and the in-process queue goes). PP1.10 is
marked done after PP1.10b. The owner also approved the Worker purging expired idempotency keys here (PP1.9's hand-off).

*PP1.10a delivery note (done):*

- **Writing.** `IOutbox` (scoped, `Managers/Outbox`) stages a message on the request's own context, so it commits with
  the facade's save, or its transaction, and is lost with it. A message type implements `IOutboxMessage` with a stable
  `OutboxType` (lowercase dot-separated, owner first) instead of its CLR name. It carries ids, not data: at most 64 KiB
  of JSON, and never a site id of its own. A type with a `SiteId` property is refused when it is enqueued or a handler is
  registered for it. `siteId` is a required argument, so platform work is `null` said out loud. ApiService registers
  `IOutbox` only; the Worker alone registers the store and the dispatcher.
- **The table** `OutboxMessages` comes from the additive migration `Outbox` (Template K reviewed: one table, two
  filtered indexes, no data touched). It is not site-owned data (PP-D06). The dispatcher reads every site's messages,
  so there is no global filter and no `IgnoreQueryFilters`. No route reads the table. A boundary test keeps every Domain
  file outside `Managers/Outbox` from naming it.
- **State machine.**
  - Pending → claimed: the lease is set, the claim takes an attempt count snapshot, and nothing is charged yet.
  - Claimed → started: the lease is renewed from now and the attempt is charged before the handler runs. A claim whose
    lease was taken over while it waited in the batch is not started, costs nothing, and is left to the Worker that
    took it.
  - Started → Succeeded: the payload is cleared. Or → retry with exponential backoff jittered over its upper half
    (5 s doubling, capped at 30 min). Or → Poisoned on `OutboxPermanentFailureException`, an unreadable or missing
    payload, the last of 12 attempts (roughly one to two hours), or a claim past the last attempt (a message that kills
    the process runs out instead of looping).
  - A stopping Worker hands its messages back due now. One that never started costs nothing; a handler it cut short
    keeps its charge, so a handler that hangs until every stop still runs out.
  - Every write after the claim is conditional on the lease token, so a late finisher records nothing. The handler is
    cancelled a tenth of the lease before the lease ends.
- **Competing Workers, and types a Worker does not know.** The claim is one conditional update over freshly read
  candidates, so of two Workers reaching for one row exactly one gets it. A Worker claims only the types it has
  handlers for, so during a rolling deploy an old Worker leaves a new type to the new one instead of poisoning it. A
  type nobody handles waits, visible in the `pantrypress.outbox.ready.age` gauge (the OPS-004 backlog alert). Once its
  update is sent, a claim runs to its end, so a stop never strands leased rows.
- **Telemetry.**
  - The `PantryPress.Outbox` meter counts delivered, retried, poisoned, and released messages, tagged with the type
    only, and records handler duration and ready age.
  - The consumer span joins the writer's trace through the stored `traceparent`. ServiceDefaults registers the
    `PantryPress.*` meters and sources.
  - Logs carry ids, types, and a failure's description (its exception type, or a permanent failure's stated reason),
    never a handler exception's text. A test proves an email address in a handler's exception reaches no log.
- **The sweep** runs every minute on the Worker. It samples the ready age and purges, in batches, delivered rows after
  7 days, poisoned rows (payload kept for an operator) after 30, and idempotency keys past their retention.
- **Test harness.** The Worker now sweeps on the real clock, so the two fixtures that move a fake clock over a shared
  database (`MigratedDatabase`, `AccountApiFixture`) start their AppHost without it (`EphemeralAppHost(runWorker:
  false)`). Otherwise it would purge keys their tests still use.
- **Out-of-scope repair:** `EdgeHardeningEndToEndTests.The_real_gateway_hardens_its_answers` (PP1.8) failed in two of
  three full runs. Its over-sized body raced the gateway's refusal, and the client saw the reset instead of the 413. It
  now sends `Expect: 100-continue`, which makes it deterministic and proves the body was refused unread.
- **Deferred, for named prompts:**
  - **PP1.10b:** email onto the outbox. Atomicity there needs each facade to stage the message immediately before its
    one save. Identity's `UserManager` shares the context and saves on its own, so a message staged before a failed step
    could ride a later save.
  - **PP2.4/PP2.5:**
    - The writer's site comes from `ISiteContext`, not an argument. A mismatch throws, and platform work gets an
      explicit path that refuses while a site context is set. Switch to the typed `SiteId?`; the column is unchanged.
    - The dispatcher, not each handler, re-resolves the site in each delivery's scope before invoking: it loads the
      site, finishes or poisons quietly if it is missing or `Deleted`, and sets the context. A platform message gets a
      context that matches nothing.
    - The global filter keys on `ISiteOwned`, never on a property named `SiteId`, which would starve the outbox. Record
      `OutboxMessage` beside `Site` as a written exception.
    - Two-site tests through the PP2.7 harness: a mismatched-site enqueue, parallel siblings with separate contexts, and
      a platform message that sees no site rows. Today's two-site test proves only that sites' messages stay separate,
      carry their own site, and fail alone. (PP2.7: the harness is ready; these wait for the Worker's site resolver and
      belong to the first site outbox message.)
  - **PP7 and the import prompts:** per-site fairness in the claim (round-robin or a per-site cap). Today the claim is
    oldest-first across sites, and competing Workers reach for the same candidates. The losers' partial claims cost
    throughput, not correctness; an `UPDATE TOP … READPAST … OUTPUT` claim is the upgrade.
  - **Handler idempotency kit.** There is no shared processed-message table yet. The contract on `IOutboxHandler` is
    that an external effect passes the message id as the provider's idempotency key, and a database effect records it in
    its own transaction or is safe to repeat. The first database-effect handler that cannot be naturally idempotent adds
    the kernel table.
  - **PP19:** an operator view and replay for poisoned messages, an alert on `pantrypress.outbox.poisoned`, and the
    ready-age alert.
  - **Site and account erasure (OPS-011):** delete outbox rows by `SiteId`, with an index then. Payloads stay
    references, not personal values; PSEC-005 covers reader data.
  - **PP9:** re-root an inbound `traceparent` on the public tier before any reader write enqueues.
- **Minor, recorded rather than fixed:**
  - The clustered key is a random GUID on a churning table, which fragments it, as PP1.9's does.
  - Leases are timed by the Workers' clocks.
  - A completion re-sent by the retry policy after it landed logs a spurious "lost its lease".
  - Message ids derived from site-local values must include the site, or two sites collide; this is documented on
    `IOutbox`.
- **Local note:** an `aspire run` that restarts its migration service will apply the additive `Outbox` migration to the
  persistent local database. Nothing to undo.

Verification:

- `dotnet build PantryPress.slnx` gave 0 warnings and 0 errors. It was built to a separate artifacts path, because a
  running `aspire run` held the default outputs. The tests ran with the same path as `UseArtifactsOutput` and
  `ArtifactsPath` environment variables, so the projects the test AppHost launches run the fresh build.
- `dotnet format PantryPress.slnx --verify-no-changes` is clean.
- `dotnet test PantryPress.slnx` passed 645 of 645, twice in a row. One earlier full run had 26 account-API tests
  answer 500 under parallel AppHost load; they passed alone and in both final runs.
- New tests:
  - 22 outbox integration cases against the migrated schema, with the production retrying execution strategy: commit
    with the change, a failed save, a rolled-back transaction, delivery and payload clearing, trace continuity, crash
    and redelivery with the late finisher refused, a claim taken over before it started, the lease renewed after
    waiting in the batch, a poison pill, a handler outliving its lease, backoff, poisoning at the last attempt with the
    payload kept and nothing personal logged, permanent failure, unreadable and missing payloads, 200 messages across
    three competing Workers each delivered once, 60 redeliveries with the same id and no repeated effect, a stop that
    charges only the cut-short delivery, the hosted dispatcher, an unhandled type left waiting with the backlog gauge,
    two sites, and the sweep.
  - Unit tests: the backoff table, attempts, type names, stored descriptions, settings refusals, staging and its
    refusals, the site-carrying message type, duplicate handlers, the no-handler Worker, and the hosted registrations.
  - The boundary test above.
- Reviewers: `architecture-reviewer` and `site-isolation-auditor`. Every blocker and major finding is either fixed above
  (the lease charged at the claim, exception text in logs, stranded claims, the head-of-queue row, the free `siteId`
  default, site ids in payloads) or recorded here.

*PP1.10b delivery note (done at PP1.12, owner's "fix all", 2026-10-24):* account email is on the outbox, and the
in-process queue is gone (`IEmailQueue`, `InProcessEmailQueue`, and ApiService's `ApiEmail`).

- **Differs from the approved split, deliberately.** The plan had `IEmailQueue` stage an `email.send` message carrying
  the email. What shipped is `accounts.email` (`AccountEmailMessage`, Accounts-owned): the account id, the kind of email,
  when it was asked for, and - for a reset - a one-way fingerprint of the security stamp. The Worker's
  `AccountEmailHandler` reads the address and makes any link when it sends, so no address and no live reset token ever
  sits in `OutboxMessages`, where a poisoned row keeps its payload for 30 days. A link email that waited longer than its
  link lives, or a reset whose account's stamp has moved since, is not sent (the person asks again).
- **Staging.** Each facade stages its email immediately before its one save; sign-up stages the first confirmation email
  in the same save as the account. A save that loses a race drops the staged message with the change, and a dropped
  resend or reset is logged.
- **Delivery.** The email's id is the outbox message id, sent as `Message-ID`, so a redelivery is recognizable; it does
  send again, the one written exception to "idempotent on the message id" (`backend.md`). A refused recipient, or an
  address no email can be written to, is poisoned at once; a transient failure is retried with the outbox's backoff.
  The provider call goes through `AccountMailDataLayer` (ARCH-002).
- **Hosts.** ApiService sends no email and needs no link origin. The Worker registers the email handler only where it
  has a provider - local Development, the mail sink - and otherwise claims no account email at all: messages wait,
  visible in the backlog gauge, `/health` reports `account-email` degraded, and the rest of the Worker runs. PP1.2a's
  "refuse to start without a provider" became that, because a Worker that refuses to start takes the dispatcher and the
  sweep down with it. A Worker that would send outside Development without a persisted key ring refuses to start: it
  makes the links ApiService checks. The AppHost and the Terraform moved `Accounts__AppBaseUrl` and the mail sink to the
  Worker and gave it ApiService's key ring; the gateway's ring is now a container and key of its own.
- **Recorded for later prompts:** PP19 must persist ApiService's key ring, shared with the Worker, before PP13.1 sends
  deployed email (PP13.1's text now says so). The recovery-code count in its email is read when it is sent, so two codes
  used in quick succession both report the later count.

### PP1.11 Audit log - done

```text
SCOPE: Add an append-only audit log for security-relevant and operator actions, with actor, site, action,
target, and timestamp.
CONSTRAINT: ACCT-005, OPS-006; backend.md.
RESTRICTION: No personal data beyond what the action needs. No content bodies.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP1.11 delivery note (done):*

- **Writing.** `IAuditLog` (scoped, `Managers/Audit`) stages an entry on the request's own context, exactly as the
  outbox stages a message. The facade records it immediately before its one save, so the entry commits with the change
  or is lost with it - a failed save, a rolled-back transaction, and a lost concurrency race all leave nothing (tested).
  A repeat that changes nothing records nothing. Each module owns its action codes in its contracts (`AccountAudit`);
  the kernel only checks their shape. `AddAccounts` and `AddAccountRoles` register the log themselves, so no host can
  forget it.
- **The record (owner-approved).** `AuditEntries`: an identity `bigint` key (append order, no GUID fragmentation), the
  time from `IClock`, the action code, the actor kind (`account`, `operator-configuration`, `system`) with the account's
  id for an account, an optional site, a target kind and id, an optional reason, and the W3C trace id. Ids and codes
  only: no email, name, IP address, user agent, request body, content, or free-form details. A target id is letters,
  digits, and `. _ : -`, so an email cannot be one, and a whole publishing key (`pp_live_…`) is refused. A reason is at
  most 256 characters and refused if it contains an at sign, checked on the NFKC form so full-width ones count.
- **Append-only, three layers.**
  - The API has no update or delete.
  - `PantryPressDbContext` refuses to save a modified or deleted entry, including one edited in place.
  - The `TR_AuditEntries_AppendOnly` trigger refuses every update and delete in the database, which covers raw SQL and
    `ExecuteUpdate`/`ExecuteDelete`. EF Core is told about the trigger (`HasTrigger`).
  - The deployed app logins are `db_datareader`/`db_datawriter`, so they cannot drop or disable the trigger; only the
    migration job is `db_owner`.
- **Events.**
  - Account (actor is the account itself): password changed, password reset (the link proves who), two-step on, two-step
    off, recovery codes replaced, recovery code used.
  - `account.locked-out`, actor `system`: only the wrong password or code that locks the account. The attempts before it
    are not audited, and nor is a refused attempt on an account that is already locked.
  - `account.platform-admin-granted` and `-revoked`, actor `operator-configuration`, with the reason. These are named
    `account.*` rather than the planned `platform.*` because the Accounts module records them and the account is the
    target.
  - Not audited: successful sign-ins and authenticator codes, which stay in logs and telemetry (owner-approved), and
    setting up an authenticator key, which turns nothing on.
- **PlatformAdmin atomicity.** `IAccountRoles.Grant/RevokePlatformAdminAsync` now take the actor and reason, so
  `AccountRolesFacade` records the entry in the same save as the role change and the new security stamp. The entry is
  validated before anything is staged, so a refused reason cannot leave a role change on the context (tested).
  `IPlatformAdminFacade` takes a typed `AuditActor`; its structured log lines stay.
- **Tenancy.** The table is not `ISiteOwned` and has no filter, like `OutboxMessages`: only the operator reads it, across
  sites (OPS-006). `tenancy.md` now names both tables as written exceptions. `SiteId` is nullable and passed out loud,
  `Guid.Empty` refused, and every PP1.11 event records `null`. The `(SiteId, Id)` index is filtered to non-null sites;
  `(TargetKind, TargetId, Id)` and `(ActorId, Id)` serve the console's "find by account". A boundary test keeps every
  source file in every project, apart from `Managers/Audit` and the migrations, from naming the type or the table, so a
  host cannot read it with raw SQL either. A probe proved the test fails on such a file; its first version could not
  fail, because a scripting slip left backspace characters in the pattern, and that is fixed.
- **Migration** `AuditLog` (Template K reviewed by `architecture-reviewer`): one table, three indexes, and the trigger.
  It is additive, with no backfill, no foreign keys, and no locks on existing tables. Its rollback refuses while the
  table has rows, because `DROP TABLE` fires no delete trigger and would silently erase the trail. The guard is not
  covered by a test: rolling back the shared test database would break the other fixtures. Deployment: the migration
  job must finish before an API revision that records entries serves traffic.
- **PP1.4 fold-in.** The reconcile rule moved into `Business/PlatformAdminReconciliation` as a pure function. The
  reconciler keeps its throws, with the reason written beside them: its only caller is the migration job, whose
  non-zero exit is what keeps dependents from starting on a half-applied list.
- **Declined from review, with reasons.** Detaching a staged entry when a save fails. The entry stays tracked beside the
  change it describes, and that is deliberate: detaching only the entry would let a later save on the same scope commit
  the change unaudited. `IAuditLog` documents the outbox's rule instead: a caller that gives up on a save gives up on
  the scope.
- **Not in this prompt:** reading the log, routes, or the console (PP19); retention, purge, and erasure (OPS-011); the
  publishing-key actor (PP18); taking the site from `ISiteContext` (PP2.4); the sign-out revocation list from PP1.5's
  note, which is a server-side session store and its own seam (PP1.12 should place it); lockout's `Retry-After`;
  `DENY UPDATE, DELETE` for the app logins (IaC).

Recorded for later prompts:
- **PP2.4:**
  - Take the site from `ISiteContext`, refusing a `siteId` that differs from the context, and `null` for a `site.*`
    action. Keep an explicit "no site" path, so account and platform actions never inherit a request's site.
  - The global filter keys on `ISiteOwned`, never on a `SiteId` property: `AuditEntry` sits beside `OutboxMessage` as a
    written exception.
  - Two-site tests: a mismatched-site record refused, and provisioning's `site.created` recorded with the new site.
  - The `SiteId` stamping interceptor runs after the save guard; check the guard still sees the final tracked state.
- **PP18:**
  - A publishing-key actor kind. `ActorId` is read by `ActorKind`, so `IX_AuditEntries_Actor` becomes
    `(ActorKind, ActorId, Id)` in that prompt's migration, and the key's stored id is what is recorded.
  - Every publishing-API write is audited (PP18.9) with a two-site test using matching slugs.
- **PP19:**
  - The one reader lives in `Modules/Platform/`, behind `PlatformAdmin` with two-step sign-in, and is declared as the
    boundary test's exception.
  - Reads of site-scoped targets filter on `SiteId`, or record globally unique ids (a `PostId`, never a slug), so two
    sites' `post:same-slug` never mix.
  - Operator reasons arrive as input: validate them with FluentValidation at the facade and return a plain validation
    error, rather than letting `AuditRules` throw.
  - `TraceId` helps find logs but is not evidence: nothing re-roots an inbound `traceparent` at the gateway yet (PP9 does
    it for the public tier).
- **OPS-011:**
  - Decide whether pseudonymous `ActorId`, `TargetId`, and `SiteId` survive account and site erasure, and set
    retention: PP18.9 and PP19 add high-volume events.
  - The trigger fires on statements that match no rows, so blanket erasure jobs and database-reset tools must leave
    this table out. Changing the trigger is a migration of its own.
- **PP1.12:**
  - Place the sign-out revocation list.
  - Note that `docs/architecture-decisions/pantrypress.md` has no PP1.10 row.
- **Minor, recorded rather than fixed:** every save now runs change detection twice, once for the guard and once in
  EF Core. That is cheap today; revisit it when the Worker builds page data with many tracked entities.
- **Local note:** a running `aspire run` may apply the `AuditLog` migration to the persistent local database as soon as
  it restarts its migration service. It is additive; nothing to undo.

Verification:

- `dotnet build PantryPress.slnx` gave 0 warnings and 0 errors, built to a separate artifacts path because a running
  `aspire run` held the default outputs; tests ran with the same path as `UseArtifactsOutput` and `ArtifactsPath`.
- `dotnet format PantryPress.slnx --verify-no-changes` is clean.
- `dotnet test PantryPress.slnx`: 704 of 704 passed. The first full run had three failures, all model inventory tests that must
  declare each new table on purpose (the entity list, the tables allowed a `SiteId`, and the migration list); they now
  name the audit log.
- New tests:
  - Unit: action, target, reason, and actor rules, including the publishing-key prefix and the full-width at signs;
    staging with the application clock and the trace id; refusals that stage nothing; two sites keeping their own site;
    the save guard refusing an edited or removed entry; and the reconcile rule.
  - Against the migrated schema:
    - an entry committing with its save, and lost with a failed save, a rolled-back transaction, or a lost concurrency
      race;
    - append order;
    - the context refusing a change or removal, and the trigger refusing raw SQL, `ExecuteUpdate`, and `ExecuteDelete`;
    - the trigger present and enabled.
  - Through the real ApiService routes:
    - each account event writing exactly one entry, and refused or repeated requests writing none;
    - lockout from a password change, from sign-in, and from wrong two-step codes, each audited once;
    - an authenticator code at sign-in not audited;
    - two accounts' trails kept apart;
    - no column holding the account's email.
  - Platform: grants, revocations, and the operator's list recorded with their actor and reason; a refused reason
    changing nothing.
  - The model inventory tests now declare the table.
- Reviewers: `architecture-reviewer` (with the Template K review) and `site-isolation-auditor`. Neither found a blocker.
  Their two major findings - the destructive rollback, and the tenancy exception that was not written down - are fixed
  above. Of the minor ones, the boundary scan's reach, validation before staging, the at-sign normalization, the
  publishing-key target, and the missing tests are fixed; the rest are recorded above.

### PP1.12 Identity and boundary audit - done

```text
SCOPE: Audit PP1 against ACCT-001–005 and PSEC-003. Report only.
CONSTRAINT: Template L.
UTILIZATION: architecture-reviewer, api-contract-checker.
BEHAVIOR: Return findings and checkpoint evidence. Wait for approval before fixes.
```

*PP1.12 delivery note (done 2026-10-24):* the audit (Template L, `architecture-reviewer` and `api-contract-checker`)
found 1 blocker, 4 high, 8 medium and 13 low findings; the owner approved "fix all and run until green". Everything below
shipped in one change, which the constitution would have split - three seams at least (PP1.10b, session revocation, the
small rule fixes) - and is recorded here as one because the owner asked for one.

- **Blocker, fixed: PlatformAdmin went to whoever signed up first with a listed address.** A grant now needs a confirmed
  address; an unconfirmed listed address is a masked warning and resolves to nobody, which also revokes a holder in that
  state. Two-step sign-in needs a confirmed address too, and a reset that first confirms one clears a second factor the
  account already had, so a squatter's authenticator cannot stand between the owner and the account.
- **High, fixed:**
  - *Anonymous routes shared one rate-limit bucket.* The gateway vouched only for signed-in requests, so ApiService saw
    its address for sign-up and reset. It now sends its secret on every forwarded admin request; a test replays what the
    real gateway forwards into the real ApiService.
  - *Sign-out revoked nothing, and sessions slid for ever.* Each complete session has an id; sign-out revokes it
    (`RevokedSessions`, migration `SessionRevocations`), so a copied cookie stops working, and a session ends 12 hours
    after sign-in however busy (decision log). Proven end to end over real TLS.
  - *PP1.10 was unfinished.* PP1.10b, above.
  - *ACCT-004 had no prompt.* PP19.11a now builds account deletion and export; the requirement maps to PP19.
- **Medium, fixed:** the second-step claim counts only while the account has two-step sign-in; `GET /session` asks the
  API (and an address confirmed since sign-in now shows as confirmed); the gateway's session routes declare every status
  they answer, and an unreachable or slow API is a 502; the admin document declares the gateway's own answers, with each
  route's 401 worded for whether it needs a sign-in; a lockout's 429 carries `Retry-After`; a right authenticator code
  sent twice is refused as used without counting toward lockout; writes that cannot be repeated say in the document what
  a retry after a lost answer gets; the module-boundary scan sees a root-namespace or relative reference; and the
  hand-offs that lived only in delivery notes are in their prompts (PP5.13 and PP5.14 cite ACCT-001's publishing check,
  PP12.3 puts the spam challenge on sign-up, PP2.8 reserves `app`).
- **Low, fixed:** the session-refresh filter reads the action's result, not a response status that is still 200; rules
  moved from the facades into `Business/AccountSecurityRules.cs`; the principal is named by the account id; the
  internal surface answers strangers before authentication and the rate limiter (and declares `credentials`' 409);
  `ValidationProblemDetails` has `errors` optional; a catalogue test checks every problem code; the expired half-finished
  cookie is cleared; the gateway's mirrored records sit in `Contracts/`; Domain references no `Microsoft.Extensions.Hosting`;
  PP1.1 is marked done with a note, and the decision log has PP1.10's row.
- **The reviews of the fix changed it again** (`architecture-reviewer`, `api-contract-checker`, `integration-reviewer`):
  the session checks have their own limits on both sides, never the sign-in ceiling; turning two-step sign-in on keeps the
  caller's session, with the second step passed (`X-PP-Second-Step`); everything the proxy forwards is marked
  (`X-PP-Via`) and the internal surface refuses it; sign-up is one save; the Worker sends email only with a provider;
  stale links are not sent; the gateway's key ring is apart from the one that signs reset links; and the admin v1
  "pre-release" rule is written down, in `api-contract.md` and the decision log.
- **Declined, with reasons:**
  - *Rotating the stamp when an address is first confirmed* (architecture review). It would end a squatter's running
    sessions, but a squatter who knows the password signs straight back in, and it would break confirming twice with the
    same link. The residual risk - an owner who confirms an account they never created - is PP19's: the operator console
    should email the account when PlatformAdmin is granted, and operators should sign up themselves before they are listed.
  - *Equalizing the timing of a wrong password on a real account with an unknown address* (contract review). The real
    one saves a failed-attempt count; faking a write for an unknown address would be a write for nothing. The gateway's
    20-a-minute limit per address bounds the measurement; PP12.3 reviews sign-up and sign-in timing together.
  - *A second secret for the gateway's session client* (architecture review). The proxy mark gives the same protection -
    nothing forwarded reaches the internal surface - without another secret to provision and rotate.
- **Deployment ordering:** ship the gateway and ApiService together. A new ApiService needs `X-PP-Sid`, and a new gateway
  needs `sessions/current` and `sessions/end`; everyone is signed out once, because older cookies carry no session id.
  The migration job runs first, as always. `SessionRevocations` (Template K, reviewed with the change by
  `architecture-reviewer`) is additive: one table, a binary-collated primary key, an index on `ExpiresAt`, no foreign keys
  and no backfill. Rolling it back drops the sign-outs, which older code never reads.
- **Checkpoint (PP1.12):** "A blogger can register, verify email, sign in through the BFF, refresh, and sign out without
  exposing a token" - met, and proven by `AccountEmailEndToEndTests` on the real AppHost over TLS: sign-up through the
  gateway, the Worker's email in the mail catcher, the link confirming the address, sign-in setting only `HttpOnly`,
  `Secure`, host-only cookies with a view that holds no stamp or token, the session read again from the database's word,
  and sign-out after which a copy of the cookie reaches nothing. There is no admin screen for it yet (PP3.8).
- **Not verified:** no browser has run the flow (PP3.8 builds the screens); the Terraform was edited without a
  `terraform validate` (no CLI here); the deployed key-ring behaviour waits for PP19.
- **Environment, not code:** one full run had 20 account tests answer 500 because their fixture's SQL container stopped
  answering mid-run (connections forcibly closed, then "server not found"), the load symptom PP1.10a recorded. The same
  tests passed alone, and the final full runs passed twice in a row.
- **Local note:** an `aspire run` that restarts its migration service applies the additive `SessionRevocations`
  migration to the persistent local database. Nothing to undo. Signed-in browsers are signed out once.

Verification: `dotnet build PantryPress.slnx` (0 warnings, built to a separate artifacts path because a running
`aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test
PantryPress.slnx` 809 of 809, twice in a row (704 before this prompt).

## PP2 — Sites, membership, and tenancy

### PP2.1 Sites module skeleton - done

```text
SCOPE: Create Modules/Sites/ in PantryPress.Domain with Facade, Business, Data, and Managers folders and the
module registration, plus ModuleBoundaryTests for the domain.
CONSTRAINT: PP-D01; backend.md.
RESTRICTION: No entities yet.
BEHAVIOR: Plan, wait for approval, implement, run the boundary tests.
```

*PP2.1 delivery note (done):*

- **What differs from the prompt.** The prompt named the folders Facade, Business, Data, and Managers. With the owner's
  approval the module uses the names Accounts and Platform already use, which are the seam's own (`Contracts/`,
  `Facades/`, `Business/`, `DataLayer/`, `Repositories/`, `Gateways/`, `Validation/`), and has no `Managers/`: that
  name is the shared kernel at the domain root. Git keeps no empty folder, so the skeleton is the declared folder list
  in `ModuleBoundaryTests`; each folder appears with its first file (PP2.2 on). Recorded in the decision log;
  `backend.md` and the `add-site-entity` skill (which said `Modules/<Context>/Domain/`) updated to match.
- **Registration.** `Modules/Sites/SitesServiceCollectionExtensions.AddSites()` registers nothing yet; ApiService calls
  it, because admin site routes live there. Other hosts call it when they need something from it.
- **Boundary tests.** The module tests moved from `DomainBoundaryTests` (which keeps the assembly-reference and
  unfiltered-table tests) to `Modules/ModuleBoundaryTests`, beside a shared `DomainSource` locator, and gained the
  rules inside a module: declared contexts only, a registration at each root, only the seam's folders, one namespace
  per file and it is the folder's, layers naming only what the seam allows, nothing below a facade naming a facade
  interface, EF Core only in repositories and entity configuration, no query leaving the data layer, Business without
  I/O, Contracts without root or Identity types, and no module naming another's root types. Scans ignore comments and
  join qualified names broken across lines; global usings and aliases into a module are refused. Each rule was checked
  by planting a violation and seeing it fail, then removing it.
- **Reviewer:** `architecture-reviewer` found no blocker. Its findings changed the tests and docs as above: the stale
  skill, facade interfaces reachable through Contracts, EF Core outside repositories, the ways to hide a reference, root
  types in contracts and composition roots, the Business I/O list, unchecked root files, and the wording of
  `backend.md`. Recorded, not changed: Accounts' facades hold the unit of work, and its email handler calls
  `IEmailGateway` itself; both are existing PP1 code the test allows.
- **Not verified:** nothing; there is no runtime behaviour beyond the empty registration.

Verification: `dotnet build PantryPress.slnx` (0 warnings, built to a separate artifacts path because a running
`aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test
PantryPress.slnx` 836 of 836 (809 before this prompt).

### PP2.2 Site entity - done

```text
SCOPE: Add Site per SITE-001 with a platform-wide unique slug index and a concurrency token.
CONSTRAINT: SITE-001; Template C.
RESTRICTION: Site is the tenant root, so it carries no SiteId of its own; document that exception.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

*PP2.2 delivery note (done):*

- **What shipped.** `Modules/Sites/Site` with `SiteId`, `SiteStatus`, and `SiteLimits` in `Contracts/`: name (60), tagline
  (120, empty hides it), slug, status, IANA time zone, BCP 47 locale, creation time, and a `rowversion` concurrency token.
  The slug is unique platform-wide (`UX_Sites_Slug`) under a binary collation, and `CK_Sites_Slug_Shape` admits only 3 to 40
  of `a-z`, `0-9`, and `-`, so the byte-for-byte index is as strict as a case-insensitive one. That check is a backstop;
  the slug policy is still PP2.8's. Status is stored as fixed numbers, and `CK_Sites_Status` is built from the enum.
  Migration `Sites`: one new table and index, additive; its rollback refuses while any site exists.
- **What differs from the prompt.** SITE-001 also lists design settings, the current theme snapshot, and settings. With
  the owner's approval they land with PP11.1, PP11.4, and PP8 and PP10, which already own them. No repository yet: its
  first caller is PP2.10 (owner-approved; Template C's skill lists one).
- **The exception, documented.** `Site` is the tenant root: no `SiteId`, not `ISiteOwned`, no filter. This is recorded in
  `tenancy.md` ("Tenant root"), on the entity, and in the decision log. Because nothing filters it, `tenancy.md` now also
  says that only the Sites module reaches the table (`DomainBoundaryTests` scans every host; checked by planting three
  violations), that a read by a slug the caller holds no claim to answers existence only, that PP2.5's filter and stamp key
  on `ISiteOwned` and never on the `SiteId` type, that the resolution caches are keyed by slug or host and invalidated when
  one changes hands, and that slugs and hosts are checked for ASCII in .NET before a lookup.
- **Tests.** Model tests pin the missing `SiteId` and filter, the unique binary slug index, the row version, the limits,
  and the status numbers. Integration tests against SQL Server cover two look-alike sites kept apart on update, a held
  slug refused to a second site, a stale save refused, every off-shape slug refused (upper-case, short, space, underscore,
  dot, accented, Cyrillic look-alike, trailing space, empty), an over-long slug refused rather than cut short, an
  out-of-range status refused, and the shortest and longest slugs accepted.
- **Reviewers.** `site-isolation-auditor` and `architecture-reviewer` found no blocker. The architecture reviewer's major
  finding (the trailing-space slug might pass the check) was closed by the existing test, which ran green against SQL
  Server. Changed after review: the tenant-root rules and boundary scan above, the status check built from the enum, the
  rollback guard, and two tests that claimed more than they proved. Left for later: the two-site checks a route owes
  (another site's member cannot read A by slug; listing returns only the caller's sites; availability hides the holder)
  belong to PP2.7 and PP2.10; `SiteHost`'s host column should take the same binary collation (PP2.9). Test files that
  name `Site` put the module's `using` inside their namespace, because `PantryPress.Tests.Site` would otherwise win.
- **Not verified:** the local database. The migration was generated while `aspire run` was up, which applied it
  as soon as it existed in earlier prompts. After that, its status check was edited in place from `BETWEEN 0 AND 5` to
  `IN (0, 1, 2, 3, 4, 5)`, the same meaning, and its rollback gained the guard. A local database that already took the
  first version keeps the old text, which allows the same values.

Verification: `dotnet build PantryPress.slnx` (0 warnings, built to a separate artifacts path because a running
`aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test
PantryPress.slnx` 858 of 858 (836 before this prompt), with the model matching the migrations.

### PP2.3 Site membership and roles - done

```text
SCOPE: Add SiteMember (SiteId, UserId, role Owner | Editor | Author, status) and membership policies.
CONSTRAINT: SITE-010, PP-D03; tenancy.md and auth.md.
RESTRICTION: Every site has at least one Owner; the last Owner cannot leave or be demoted.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

*PP2.3 delivery note (done):*

- **What shipped.** `Modules/Sites/SiteMember`: SiteId, AccountId (the prompt's UserId, named as Accounts names it), role
  Owner | Editor | Author, status Active | Suspended, creation time, and a `rowversion`. The primary key is (SiteId,
  AccountId), with a `Restrict` foreign key to `Sites`, an account index, and role and status checks built from the enums.
  Migration `SiteMembers` adds the table and the trigger `TR_SiteMembers_KeepAnOwner`; its rollback refuses while any
  member exists. A read path `ISiteMembershipFacade` -> `SiteMembershipDataLayer` -> `SiteRepository` and
  `SiteMemberRepository`, `SiteRoles` (what each role covers, and the last-owner rule), and `SiteSlugs` (a slug's shape and
  ASCII, checked before any lookup). In ApiService, the `SiteOwner`, `SiteEditor`, and `SiteAuthor` policies, a result
  handler for their 404 and 403, `SitePolicyConvention`, and the admin document's declaration of both answers.
- **Owner-approved choices.** Membership is part of the tenant root: a required `SiteId`, but not `ISiteOwned` and no
  filter, because it is read before any site is known (`tenancy.md`, "Tenant root"). The owner rule is a business rule plus
  a database trigger. The policies answer 404 `site-not-found` and 403 `site-role-required` now, rather than at PP2.4. Two
  statuses, and removal deletes the row.
- **What differs from the prompt.** "The last Owner cannot leave or be demoted" holds in the database from today, and
  `SiteRoles.CanChangeRole`, `CanSuspend`, and `CanRemove` hold it as a plain refusal (`last-owner`). No route changes a
  membership yet, so those rules' first caller is PP2.11, and the first Owner is written by PP2.10's create-site facade.
- **Also changed: committed-snapshot reads.** Azure SQL reads committed snapshots by default; containers don't. The
  migration service now turns them on where they are off, before migrating, so local, test, and Azure databases read alike.
  Your local database switches the next time the migration service runs; that run rolls back any open session, such as
  the data explorer's.
- **Reviewers.** `site-isolation-auditor` and `architecture-reviewer` found no blocker. Their two majors were fixed:
  - the API host decided the role rule itself; the decision is now `ISiteMembershipFacade.AuthorizeAsync`, and a new test
    keeps every host to a module's contracts and registration;
  - nothing tied `{siteSlug}` routes to site policies; `SitePolicyConvention` now refuses to start otherwise.

  Minors fixed:
  - the membership cache is keyed by account and normalized slug, inside the request-scoped facade;
  - the trigger checks only rows that were active owners, and its comment states the whole-transaction rollback and the
    deadlock case;
  - the committed-snapshot switch moved from the test fixture to the migration service;
  - the tenant-root boundary scan now covers `DbSet<>`, `typeof`, bare `SiteMembers`, and SQL after a keyword;
  - auth.md now records the site policies, the 404 and 403, Suspended, and the per-request cache;
  - `tenancy.md` lists the trigger's limits.

  Recorded, not changed: authorization runs before the rate limiter, so a signed-in caller's site lookups are not limited
  yet. The answers reveal nothing, and the order is revisited with PP2.10's first real route.
- **Tests.**
  - Model: key, index, foreign key, trigger, checks, and the enum numbers the trigger's SQL relies on.
  - Business: the role-coverage table and the last-owner rule; the slug shape, including look-alike letters.
  - Integration (SQL Server):
    - the last owner kept against update, suspension, delete, and a bulk delete;
    - a bulk update across two sites refused whole;
    - an owner moved to another site refused;
    - a staggered race and ten simultaneous ones, each leaving exactly one owner;
    - a deleted site exempt, duplicates and orphans refused, committed snapshots on;
    - one lookup per account and slug per request.
  - Two-site lookups through the facade, and over HTTP against the real lookup: one account with its own role on each
    look-alike site; a stranger's answer for a real site byte-for-byte that of no site, headers included; suspended
    members and deleted sites reach nothing; a slug in any case.
  - Policies: the full role matrix, a 401 without a lookup, every startup refusal, and the document's 404 and 403.
  - Checks proven by planting: the race test fails without the lock hint; the boundary scans catch six planted
    references.
- **Left for later.** PP2.10: write a site and its first Owner in one transaction, and test it. PP2.11: answer 51003 and
  1205 on member changes. PP2.4: build the site context on this lookup, not a second one. Seeing the new answers in the
  admin client waits for PP3.

Verification: `dotnet build PantryPress.slnx` (0 warnings, built to a separate artifacts path because a running
`aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test
PantryPress.slnx` 937 of 937 (858 before this prompt), with the model matching the migrations.

### PP2.4 Site-owned contract and request context - done

```text
SCOPE: Add the ISiteOwned contract, a site request context, and route-based site resolution for admin routes
from the authenticated membership.
CONSTRAINT: PP-D03, ARCH-015; tenancy.md.
RESTRICTION: Never accept SiteId from a body, query string, or client header. Unknown and inaccessible sites
are indistinguishable (404).
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP2.4 delivery note (done):*

- **What shipped.** `Managers/Tenancy`: `ISiteOwned`, `ISiteContext`, the internal `ISiteContextWriter`, the scoped
  `SiteContext` (set once), `SiteScope`, and `AddSiteContext`. `SiteId` moved here from `Modules/Sites/Contracts` (no schema
  change). `ISiteMembershipFacade.AuthorizeAsync` enters the site when it admits the caller, with an overload taking every
  least role a route stacks, and the API's site handler asks once for all of them. `SiteIdBindingConvention` refuses to
  start a host whose routes could bind a site id. Nothing implements `ISiteOwned` yet; the filter and stamp are PP2.5's.
- **Owner-approved choices.** `SiteId` in the kernel; the outbox and audit writers take `SiteScope.Current` or
  `SiteScope.None` instead of `Guid? siteId`, as `tenancy.md` assigned to this prompt.
- **What differs from the prompt.** The prompt's restriction names a body, query string, and header; the convention also
  covers route values, form fields, binder-renamed properties, plurals, and polymorphic subtypes. "Unknown and inaccessible
  are indistinguishable" already held from PP2.3; this prompt adds that a refusal enters no site and that a stranger is
  refused before the body is read.
- **Reviewers.** `site-isolation-auditor` and `architecture-reviewer` found no blocker. Both raised one major, now fixed:
  the convention skipped interface-typed parameters (`IReadOnlyList<T>`, `IEnumerable<Guid> siteId`), missed plurals, and
  missed binder-renamed nested properties. Minors fixed:
  - stacked site policies decided per requirement, so a 403 could still leave the site entered; now one decision;
  - the boundary scan missed a fully qualified `SiteContext`, and the writer is now internal as well;
  - an outbox message with a `SiteId`-typed property under another name was allowed; the refusal's wording was stale;
  - `OutboxDelivery.SiteId` and `OutboxEnvelope.SiteId` were raw `Guid?`;
  - the docs overstated "a refusal leaves none" for non-site policies, and did not say that the Worker has no resolver yet.

  Recorded, not changed:
  - an untyped body (`JsonElement`, `object`) and direct reads of `Request.Query`, `Headers`, `Cookies`, or `Form` are
    not checked; no controller does either today;
  - the Worker enters no site context until the first site message type adds the dispatcher's resolver.
- **Tests.**
  - Unit: the context's set-once rules, scopes, and repeated registration; `SiteScope` for the outbox and audit (no site,
    site action without a site, account work inside a site request, an unknown scope).
  - Convention: fifteen planted routes, each refused at startup, and one that only reads the context, which starts.
  - Integration (SQL Server), two look-alike sites:
    - one account reaches each site as that site;
    - a site id in the query, headers, or body changes nothing;
    - a stranger's malformed body gets the same 404 as no site, while the owner gets 400;
    - an owner-only route stacked on an author policy admits A's owner and refuses B's author;
    - through the facade: a decision enters the site, a refusal or a partly met role enters none, `FindAsync` enters
      nothing, and a second site throws.
  - Boundary: only the resolvers name the writer, with planted references the scan must catch.
- **Left for later.** PP2.5: the filter and stamp read `ISiteContext`. PP2.12: host resolution joins the resolvers. The
  first site outbox message: the dispatcher enters the context from `OutboxDelivery.SiteId`.

Verification: `dotnet build PantryPress.slnx` (0 warnings, built to a separate artifacts path because a running
`aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test
PantryPress.slnx` 980 of 980 (937 before this prompt).

### PP2.5 Global site query filter and SiteId stamping - done

```text
SCOPE: Add the global query filter for ISiteOwned entities and a SaveChanges interceptor that stamps SiteId
from the request context and forbids changing it.
CONSTRAINT: ARCH-015; tenancy.md.
RESTRICTION: IgnoreQueryFilters is prohibited outside documented operator and erasure paths.
UTILIZATION: site-isolation-auditor.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP2.5 delivery note (done):*

- **What shipped.** In `Managers/Tenancy`:
  - `SiteQueryFilterConvention`, a model-finalizing convention. It puts the EF Core 10 named filter `site` on every
    `ISiteOwned` root, makes `SiteId` required and a concurrency token, and refuses a model that would escape it.
  - `SiteStampInterceptor` stamps a new row and refuses any other site-owned write that is not wholly the context's site.
  - `SiteIdUpdateGuard` refuses a bulk update that sets `SiteId`.
  - `SiteIdConverter`, `ISiteScopedDbContext`, and `ResolvedSiteContext`.

  `PantryPressDbContext` takes `ISiteContext` and refuses pooled options or any site context but the kernel's own.
  `AddPantryPressDbContext` registers it per scope. A site-owned query with no site throws.
- **Owner-approved choices.** One context per scope, never pooled: ApiService, Worker, and MigrationService moved from
  Aspire's `AddSqlServerDbContext` to `AddPantryPressDbContext` plus `EnrichSqlServerDbContext`. Throw, not empty, with
  no site.
- **What differs from the prompt.**
  - Erasure is not a separate exception. The PP0.2 reconciliation stands, and erasure is `Modules/Platform/` code.
  - The plan said EF Core refuses to pool this context. It does not: it pooled it with a root-provider site context
    that every request would share. The context now refuses pooled options itself.
  - From the review, the model also refuses:
    - a reference between site-owned types not keyed by `(SiteId, id)`;
    - a non-site-owned dependent of a site-owned type, implicit join tables included;
    - TPT, TPC, and entity splitting;
    - turning the `SiteId` token off.
  - The migration service's wrapper is now `AddMigrationDbContext`, and the two per-property `SiteId` conversions in
    Sites gave way to the global converter, with no model change.
- **Reviewers.** `site-isolation-auditor` and `architecture-reviewer` found no blocker. Majors, fixed:
  - one site could attach a row under another site's row by id, and a delete would then cascade across;
  - a non-site-owned dependent or join table went unfiltered;
  - the context accepted any `ISiteContext`.

  Minors fixed:
  - a projected bulk update slipped the guard;
  - the `IgnoreQueryFilters` scan missed type arguments, a next-line parenthesis, and method groups, and counted any
    comment as a reason (it now wants `// Cross-site:`);
  - convention results were unchecked;
  - `AddDbContextFactory` was not scanned;
  - there was no health-check test;
  - the skill's token wording, the duplicate converters, the shared method name, and comment nits.

  Recorded, not changed:
  - `Database.SqlQuery` and `ExecuteSql` are not filtered and no test confines them to repositories (backend.md's rule,
    not this prompt's);
  - the `AutoDetectChangesEnabled = false` path is untested;
  - no boundary test refuses an `ISiteContext` implementation outside the kernel; the context's own check makes one
    harmless to it.
- **Tests.**
  - Integration (SQL Server), two look-alike sites over probe types planted through a replacement model customizer, in
    a `probe` schema created and dropped by the test (only the migration service builds the product schema):
    - reads, counts, `Find`, `Include`, and `FromSql` stay inside the site;
    - bulk updates and deletes reach only the site's own rows;
    - two scopes share one cached model and each reads its own site;
    - a site entered after the context was made is the one it filters by;
    - no site throws;
    - stamping;
    - a changed site, an attached foreign row, a stub delete, and a lie caught by the concurrency token;
    - references across sites by add, stub, re-parenting (synchronous save), and raw insert;
    - a cascade stays inside its site.
  - Model: every guard on the probe and product models; each refusal; a one-table hierarchy accepted; pooling and a
    stand-in site context refused; ApiService and MigrationService per scope with the resolver's context, retries, and
    ApiService's health check; no host pools or uses a factory.
  - Boundary: the `IgnoreQueryFilters` scan with nine planted cases.
- **Left for later.** The first real site-owned entity (`add-site-entity`, now with the reference rule). PP2.6 cache keys.
  PP2.7 the two-site harness. The Worker's site resolver.

Verification: `dotnet build PantryPress.slnx` (0 warnings, built to a separate artifacts path because a running
`aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test
PantryPress.slnx`: 1015 of 1016 (980 before this prompt). The one failure,
`AdminAppTests.Gateway_serves_the_admin_app_and_keeps_its_own_health_endpoint`, timed out waiting for the Angular dev
server under full-suite load; it passed in an earlier full run and on its own (4 of 4), and this prompt does not touch
it.

### PP2.6 Site cache-key helper - done

```text
SCOPE: Add a cache-key helper so every site-scoped cache key begins with the site identifier.
CONSTRAINT: ARCH-015, PSEC-007; tenancy.md.
BEHAVIOR: Plan, wait for approval, implement with collision tests.
```

*PP2.6 delivery note (done):*

- **What shipped.** `SiteCacheKey` in `Managers/Tenancy`: `{siteId}:{area}:{part}:…`, beginning with the site's lowercase
  id.
  - It is built only from the `ISiteContext` a resolver entered.
  - The area has a closed shape.
  - Each part is non-empty, well-formed text, with `%` and `:` escaped.
  - A key is at most 1,024 UTF-8 bytes.
  - `Prefix` covers a site, or one area of it.

  `PlatformCacheKey` (`platform:{area}:…`) covers what belongs to no site. A boundary test refuses any raw cache API
  outside a declared adapter (none yet).
- **Owner-approved choices.** The site comes from the context, never a passed `SiteId`. No Redis hash-tag braces. A
  length cap, with long values hashed by the caller.
- **What differs from the plan.**
  - `PlatformCacheKey` was added, from the audit. A slug may legally be spelled like a site id, so "platform keys start
    with a word" needed a type behind it.
  - The cap counts UTF-8 bytes, not characters.
  - `Prefix` also takes an area.
- **Reviewer.** `site-isolation-auditor`.
  - **Blocker, fixed:** `For` and `Prefix` accepted any `ISiteContext`, so a stand-in could name another site. Both now
    go through `ResolvedSiteContext`.
  - **Majors, fixed:**
    - the platform-key promise had nothing behind it (`PlatformCacheKey`);
    - the raw-cache scan missed concrete types, namespaces, other Redis surfaces, output caching, keyed and `Add…`
      registrations, packages, and project aliases.
  - **Minors, fixed:**
    - lone surrogates could share a key once encoded as UTF-8;
    - the cap counted characters;
    - an area prefix was missing;
    - personal values are now hashed at any length (rule text);
    - `tenant-provisioning.md` said every Redis key is a `SiteCacheKey`;
    - the look-alike test ids now differ only in their last character;
    - the allow-list now matches exact files.
  - **Recorded, not changed:**
    - a hand-rolled in-process cache (a `ConcurrentDictionary`) and the Node SSR server are not scanned;
    - `Prefix` returns a string, and Redis glob characters in parts are not escaped. Both are for the PP7.12 adapter to
      settle, with routine purges by generation or tag rather than a scan;
    - whether PP2.8's reserved list should refuse id-shaped slugs, which `PlatformCacheKey` makes harmless here.
- **Tests.**
  - Unit:
    - the key's shape;
    - look-alike sites never sharing a key or a prefix;
    - fifteen crafted near-collisions;
    - a part spelling another site's prefix;
    - 10,000 seeded random inputs from a hostile alphabet, all distinct and each decoding back to its input through an
      independent decoder;
    - no site, a stand-in site, and the empty id refused;
    - area prefixes;
    - platform keys never inside a site's key space, even keyed by an id-shaped slug;
    - area, part, byte-length, and malformed-text refusals;
    - ordinal comparison.
  - Boundary: the raw-cache scan over source, projects, and shared props, with twenty-one source and five project
    planted cases.
- **Left for later.** The cache adapter (PP7.12), resolution-cache keys (PP2.12), blob prefixes (PP7.11), purge tags
  (PP9.5).

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default
outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1065 of 1065
(1016 before this prompt). One earlier full run failed two `IdentityModelTests` in the context's constructor. That run's
output was filtered too tightly to keep the message, and five later runs (two full, three unit-only) all passed. The
cause is unknown and recorded here so a recurrence is recognized.

### PP2.7 Two-site test harness - done

```text
SCOPE: Add a reusable test harness that seeds two sites with similar data and asserts no read, write,
cache, or enumeration crosses between them.
CONSTRAINT: ARCH-015, PSEC-007.
BEHAVIOR: Plan, wait for approval, implement and apply it to Site and SiteMember.
```

*PP2.7 delivery note (done):*

- **What shipped.** In `PantryPress.Tests/TwoSite/`:
  - `TwoSiteHarness`, over the shared migrated database, with ApiService on request. It seeds two look-alike sites per
    test with fresh ids:
    - the same name and tagline;
    - slugs one letter apart, A's a prefix of B's;
    - an Owner, Editor, Author, and suspended member each;
    - accounts that cross between the sites in role (Author on A, Owner on B) and in standing (suspended on A, Editor
      on B), and a stranger.
  - `TwoSiteChecks`:
    - `AssertSiteOwnedIsolatedAsync<T>`, the floor for every site-owned entity;
    - `AssertReadPathIsolatedAsync<T>`;
    - `AssertTenantRootUnchangedAsync`;
    - `AssertIndistinguishableAsync`.
  - `TenantRootTwoSiteTests`, which applies them to `Site` and `SiteMember`.

  No production code changed.
- **What differs from the plan.**
  - **No cache check.** The planned `AssertCacheKeysApart` was a key-shape check that could not fail for a cache that
    mixes sites, so it was dropped. The cache the tenant root has today, the facade's per-request lookup, is tested
    directly. The PP7.12 adapter and the PP2.12 resolution caches each owe a behavioral check, named in `tenancy.md`.
  - **Two checks added, from the review:** the read-path check and the tenant-root snapshot check.
  - **The seeded world grew:** an account that crosses status between the sites, and B's slug is now A's plus a letter
    rather than a last letter apart.
  - **The four existing seeding helpers are left as they were**, as planned.
- **Reviewers.** `site-isolation-auditor` and `test-gap-analyzer` found no blocker.
  - **Majors and highs, fixed:**
    - the cache check could not fail (dropped, as above);
    - the generic check never tried B's row passed off as A's, the one write only the `SiteId` token stops;
    - the checks reached only `db.Set<T>()`, so the docs now call the entity check a floor and name what each change's
      own paths owe, including PP2.10 and PP2.11 for the tenant root;
    - no seeded account crossed status between the sites.
  - **Mediums and minors, fixed:**
    - refusals now expect their own exception and message, and the write-back changes a value so a leak would show;
    - the indistinguishability check now pins status and code;
    - a membership suspended between two HTTP requests is refused on the next;
    - the standings table is symmetric;
    - a one-statement write across both sites for one account is refused whole, and neither site's rows change;
    - uppercase slugs over HTTP;
    - the no-site read and a new row naming B joined the generic check;
    - the seed prefix is validated;
    - `ChangeAsync` takes a site;
    - the probe proof runs through the harness.
  - **Recorded, not changed:**
    - A stranger's lookup of a real site makes two queries where an unknown slug makes one, so response time can still
      tell them apart. That is for the tenancy audit (PP2.14).
    - The negative controls show each check failing on a visible leak. They cannot show the generic check failing with
      the stamp or the token removed, because the context will not build without them.
    - A dependent pointing at the other site's principal is proven for the probe types (PP2.5), not by the generic
      check.
    - PP1.10's outbox two-site tests (a mismatched-site enqueue, parallel siblings with separate contexts, a platform
      message that sees no site rows) wait for the Worker's site resolver. They now belong to the first site outbox
      message, through this harness.
- **Tests.**
  - The probe types through the generic check: a root, and a dependent keyed by site.
  - Each check shown able to fail: the same site twice; a `SqlQuery` read past the filter.
  - Tenant root:
    - every account's standing on each site, by the facade, in both cases;
    - roles never carried between sites, and a refusal enters nothing;
    - the request cache keyed by account and slug, and gone after the request (facade and HTTP);
    - one site's owners never counting toward the other's, with the other's rows unchanged;
    - one account's cross-site bulk delete and suspend refused whole;
    - six ways of not reaching a site, each indistinguishable from no site in both cases;
    - a deleted site the same;
    - a too-low role the only 403.
- **Left for later.** Host-header tricks (PP2.12). The cache check (PP7.12). The resolution-cache check (PP2.12). The
  tenant-root route tests (PP2.10, PP2.11).

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default
outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1075 of 1075
(1065 before this prompt).

### PP2.8 Reserved slugs and slug policy - done

```text
SCOPE: Implement the SITE-002 slug policy with a versioned reserved list stored as platform reference data.
CONSTRAINT: SITE-002; PSEC-003; Template A.
RESTRICTION: ASCII only, case-insensitive comparison. The list reserves every host PantryPress itself answers on,
`app` above all: the BFF's `__Host-` cookies are host-only for app.pantrypress.app, and a tenant site on that host
would share the admin app's origin (PP1.12).
BEHAVIOR: Plan, wait for approval, implement with table-driven tests.
```

*PP2.8 delivery note (done 2026-10-27):*

- **What shipped.**
  - `Modules/Sites/Business/SlugPolicy`, pure code. `Check` returns the stored slug or the refusal. `IsWellFormed` is
    there for PP2.10's validator. The order of checks:
    - ASCII, before anything is lower-cased (`SiteSlugs`), so comparison is case-insensitive and no look-alike letter
      becomes a real one;
    - a host name's label: no hyphen at either end, and none doubled, which rules out `xn--` labels a browser shows in
      Unicode;
    - not a site id's 8-4-4-4-12 hex shape;
    - the reserved list.
  - `Business/ReservedSlugs`, versioned (`Version` and each entry's `Since`). Four reasons:
    - platform hosts: `app`, `api`, `www`, `dev`, `mail`, `status`, and others;
    - infrastructure;
    - impersonation;
    - product pages.

    `demo` and `cook` stay claimable.
  - Platform reference data, `ReservedSlugs` (no `SiteId`), seeded from that list. Migration `ReservedSlugs` adds:
    - `TR_Sites_SlugNotReserved`: refuses a new or changed reserved slug (51005); an unchanged one is let through;
    - `TR_ReservedSlugs_NotHeld`: refuses reserving a slug any site holds, a deleted one included (51006, naming the slug
      for the operator). It is created before the seed, so the first list is checked too;
    - the hyphen rules in `CK_Sites_Slug_Shape`.
  - `SiteErrors.SlugUnavailable` (`slug-unavailable`, 409).
- **Owner-approved choices.**
  - A migration that would reserve a held slug fails; it never grandfathers the site.
  - `--` is refused anywhere.
  - Both triggers are in.
- **What differs from the plan.**
  - A refused shape is `Error.Validation` (`validation-failed`) with a `slug` field rather than a new `slug-invalid` code,
    because every field error in the codebase has that shape.
  - The site-id shape rule answers PP2.6's open question (both reviewers asked for it). It is in .NET only, not the
    check constraint.
  - `mta-sts`, `openpgpkey`, and `platform` joined the list after review.
- **Template K.**
  - The migration is not purely additive: it tightens a check on `Sites` and adds a trigger there. No app path writes
    `Sites` before PP2.10, so no row can fail the tighter check.
  - An app build without the `HasTrigger` declaration would fail its writes to `Sites`.
  - Rollback drops both triggers and the table, and restores the looser check. Only reference data goes.
- **Reviewers.** `architecture-reviewer` and `site-isolation-auditor` found no blocker and no major.
  - **Changed after review:**
    - the site-id shape rule;
    - a boundary test keeping `ReservedSlug` to the Sites module and the migrations;
    - the Terraform check widened to every literal host label;
    - a race test for the lock hint, which fails with the hint removed;
    - `IsReserved` made internal;
    - the 51006 message names the slug;
    - wording that claimed no path could skip the trigger;
    - cases for the Kelvin sign, fullwidth letters, a zero-width joiner, and NUL.
  - **Recorded, not changed:**
    - A bulk load skips triggers and checks unless it asks for them, and an operator can disable a trigger or delete a
      reserved row. The .NET policy still refuses, because it reads the list in code.
    - The auditor's trailing-space concern does not hold: `SiteSchemaTests` shows `'pie '` refused by the shape check.
    - `SlugPolicy.Check` names the `slug` field; PP2.10's validator may own that key instead.
- **Left for later.**
  - PP2.10:
    - map 51005, 51006, and the slug index's 2601 to `slug-unavailable`, never the trigger's text;
    - declare the 409 in the admin document;
    - an indistinguishability test across a reserved slug, a held one, a deleted site's, and a case variant.
  - PP2.9 and DOM-001: refuse a custom domain under the platform's own zones (`app.*` above all), and decide whether a
    slug kept by a rename redirect is unavailable.
  - PP2.12: host-header tricks with `app.<zone>` and `xn--` hosts.
- **Not verified: the local database.** With `aspire run` up, the migration may have reached your local database early.
  It was regenerated under the same id after review (three more seed rows and the 51006 message). A local database that
  took the first version lacks those rows and has the older trigger text; drop and re-create it, or roll the migration
  back and forward.

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default
outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1174 of 1174
(1075 before this prompt).

### PP2.9 SiteHost and canonical host - done

```text
SCOPE: Add SiteHost (SiteId, host, kind Subdomain | Custom | WwwVariant, IsCanonical, status) with a unique
host index and exactly one canonical host per site.
CONSTRAINT: SITE-005; Template C.
RESTRICTION: Hosts stored lower-case without port or trailing dot.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

*PP2.9 delivery note (done 2026-10-27):*

- **What shipped.**
  - `Modules/Sites/SiteHost`, with `SiteHostId`, `SiteHostKind` (Subdomain, Custom, WwwVariant), and `SiteHostStatus`
    (Active, Pending) in `Contracts/`.
  - Each host row holds: SiteId, host, kind, IsCanonical, status, creation time, and a `rowversion`.
  - `Business/SiteHostNames.TryNormalize` gives the stored form of a host:
    - ASCII is checked before lower-casing;
    - one trailing dot is dropped;
    - no port;
    - two labels or more, each 1 to 63 characters with no hyphen at either end;
    - 253 characters at most;
    - the last label starts with a letter, so no IPv4 literal is accepted in any spelling.
  - Migration `SiteHosts` adds one table:
    - `UX_SiteHosts_Host`: unique and binary;
    - `UX_SiteHosts_SiteId_Canonical`: filtered to canonical hosts;
    - `IX_SiteHosts_SiteId_Kind`;
    - a `Restrict` foreign key to `Sites`;
    - checks on the host's shape, kind, and status, and one that a canonical host is Active and never a `WwwVariant`;
    - the trigger `TR_SiteHosts_Guard`.

    The trigger refuses losing a canonical host on a site that is not deleted (51007). It also refuses changing a host's
    site or spelling, or making a host a subdomain or no longer one (51008). The rollback refuses while any host exists
    (51009).
- **Owner-approved choices.**
  - `SiteHost` is part of the tenant root, not site-owned. It has a required `SiteId` but no filter or stamp, because the
    public tier resolves a site from its Host before any site context exists. Template C's filter and stamp were set aside
    for the same reason as in PP2.2 and PP2.3.
  - The host index is the second written exception to `SiteId`-leading indexes.
  - Statuses: Active and Pending; PP17 adds the rest.
  - A `WwwVariant` is the other spelling of a custom domain and is never canonical.
  - All of this is recorded in `tenancy.md` ("Tenant root"), `sites.md`, and the decision log.
- **What differs from the plan.**
  - After review:
    - the last-label rule became "starts with a letter", because `127.0.0.0x1` passed the all-digits rule;
    - the trigger also refuses a kind change to or from `Subdomain`;
    - a restore from `Deleted` must also find a canonical host.
  - `Kind` can change between `Custom` and `WwwVariant`, because switching between apex and `www` swaps them.
- **What later prompts must do.**
  - Moving the canonical host has to be one statement (`ExecuteUpdate`). Two tracked updates always fail, whichever order
    they reach the database in (tested).
  - Two moves on one site at the same instant can deadlock (1205), and callers must answer that too.
- **Template K.**
  - Additive: one new table and trigger, with no backfill. Nothing outside tests creates a site yet.
  - No code reads the table yet, so it can ship ahead of PP2.10 and PP2.12.
  - Rollback refuses while any host exists.
- **Tests.**
  - Model: keys, indexes, foreign key, trigger, checks, and the enum numbers.
  - `SiteHostNames`: a table of accepted and refused host names, including the Kelvin sign, fullwidth, zero-width joiner,
    dotless ı, Cyrillic, ideographic full stops, ports, and IP literals.
  - Against SQL Server:
    - the same shapes run through the normalizer and the check, so the .NET rule and the schema agree;
    - a held host refused to another site;
    - a second canonical host refused;
    - losing the canonical host refused, whether by update, delete, or a bulk delete; a deleted site is exempt;
    - the one-statement move passes and two statements fail;
    - site, spelling, id, and subdomain kind are fixed;
    - a stale save is refused.
  - Two-site:
    - the harness seeds each look-alike site's canonical subdomain;
    - `AssertTenantRootUnchangedAsync` now covers hosts;
    - B cannot take A's host as a pending or active domain, or in upper case or with a trailing dot;
    - B's host changes leave A alone;
    - a bulk write across both sites' hosts is refused whole.
  - Boundary: the tenant-root scan covers the host set, type, configuration, and table, with planted cases.
- **Reviewers.** `site-isolation-auditor` and `architecture-reviewer` found no blocker.
  - **Fixed:**
    - both flagged the claim that a cached host lookup goes stale only when a row comes or goes. That is true of host to
      site, not of status, kind, or canonical, which change in place, and the wording now says so;
    - the hex IPv4 gap;
    - the kind guard;
    - the restore precondition;
    - the two-site spellings;
    - the missing decision-log row.
  - **Recorded, not changed:**
    - nothing refuses a custom host under the platform's zones (`app.<zone>`, `www.{slug}.<zone>`, a slug nobody holds
      yet). The zone is configuration, and dev runs under `dev.pantrypress.app`, so the database cannot say it; this moves
      from PP2.9 to PP17.2;
    - a Pending claim holds the unique index, so one site could block another's real domain (PP17: expire claims or
      filter the index);
    - nothing enforces that every host query is keyed by host or by a resolved site, the same gap `SiteMember` has.
- **Left for later.**
  - PP2.10:
    - write the site, its first Owner, and its subdomain host in one transaction;
    - map 2601 on the host index, and 51007 and 51008, to a neutral answer such as `slug-unavailable`;
    - availability checks `SiteHosts` too, because a renamed site's old host still holds its address.
  - PP2.12:
    - resolve Active hosts only, through `SiteHostNames` after splitting off the port, and with a real IP-literal check;
    - a Pending host answers exactly like an unknown one;
    - key the cache with `PlatformCacheKey`, and refresh a site's entries on every write to its hosts and on every
      change of its status;
    - add a two-site test that a canonical host moving and a custom domain changing hands never send A's readers to B;
    - the auditor's host-header list, including `www.` plus the other site's host and `127.0.0.0x1`.
  - PP17:
    - platform zones;
    - pending claims;
    - pairing a `WwwVariant` with its custom domain;
    - a site-owned row that refers to a host keys it by `(SiteId, Id)`, which needs an alternate key here.
- **Not verified.**
  - **The local database.** With `aspire run` up, the migration may have reached your local database before its trigger
    and shape check were edited after review. If the local `SiteHosts` table is there, drop and re-create the database,
    or roll the migration back (it is empty) and forward.
  - **A test that fails intermittently, and failed before this prompt too.** These two tests fail in some full runs:
    - `IdentityModelTests.Context_refuses_a_host_that_did_not_pin_the_identity_schema`;
    - `IdentityModelTests.Host_identity_settings_cannot_change_the_pinned_schema`.

    They throw EF Core's `ManyServiceProvidersCreatedWarning` once more than 20 internal providers already exist in the
    process, which depends on test order. They pass alone, and one of two runs failed them on a clean checkout of
    `51d6f76`.

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default
outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1289 of 1291
(1174 before this prompt), with the model matching the migrations. The two failures are the intermittent ones above, and
they pass alone.

### PP2.10 Create, list, and read sites - done

```text
SCOPE: Add endpoints to create a site (with its subdomain SiteHost and the creator as Owner), list the
caller's sites, read one site, and check slug availability.
CONSTRAINT: SITE-002, SITE-003; Template B.
RESTRICTION: Plan limits arrive in PP14 through the entitlements facade. Availability never reveals the
holder of a taken slug.
BEHAVIOR: Plan, wait for approval, implement with two-site tests.
```

*PP2.10 delivery note (done 2026-10-27):*

- **What shipped.**
  - Four admin routes in `SitesController`, which injects only `ISitesFacade`:
    - `POST /api/v1/sites` answers 201 with `Location` and the new site. It is `[Idempotent]`, with the key optional.
    - `GET /api/v1/sites` lists the caller's active memberships on sites that are not deleted, by slug. `limit` runs 1 to
      100 (default 50) and the cursor is opaque.
    - `GET /api/v1/sites/{siteSlug}` sits behind `SiteAuthor`.
    - `GET /api/v1/slug-availability?slug=` answers `{slug, available}`.
  - Across the seam:
    - Contracts: `ISitesFacade`, `SiteRequests` (no site id anywhere), and `SiteAudit` (`site.created`).
    - Business: `SiteSubdomains`, `SiteListCursor`, and `SiteText` (one-line plain text, BCP 47 shape).
    - Validators for the create request, the list query, and the availability query.
    - `SitesFacade` and `SitesDataLayer`.
    - Repositories: `SiteHostRepository`, a list and an existence read on `SiteRepository`, and `SitesUnitOfWork`.
    - `SitesOptions.SubdomainZone`, checked at startup.
  - Wiring:
    - The AppHost sets the zone to `localhost` locally (SITE-009) and to a parameter otherwise. The Terraform sets it to
      `dns_zone_name`.
    - Each site route has its own per-account limit: list and read 60 a minute, address checks 120 a minute, creates 5
      an hour.
  - An account whose email address is not confirmed owns at most one site (`Sites:UnconfirmedAccountSiteLimit`,
    owner-approved after review), counting every Owner membership, deleted sites included. Past it, create answers 403
    `email-not-verified` before the address is asked about. The save counts again inside its transaction under
    `UPDLOCK, HOLDLOCK` on the account's memberships, so simultaneous creates cannot all pass.
- **Owner-approved defaults (DECIDE, stated).**
  - A new site starts `Live`, with no `sites.provision`, because no handler exists (G-01).
  - Creating before the email is confirmed is allowed.
  - No plan limit until PP14.
  - A slug is never reissued: reserved, held by any site (deleted included), or still some site's host all answer as one.
- **What differs from the plan.**
  - Availability moved from `/api/v1/sites/availability` to `/api/v1/slug-availability`, so it can never shadow a site whose
    slug is `availability` (`api-contract.md` updated).
  - Races are settled by re-asking after a failed save rather than reading SQL Server error numbers. This meets PP2.8's and
    PP2.9's request to map 2601 and 51005 to 51008, and no database message reaches a caller.
  - From review:
    - a retried save that meets its own committed site counts as saved;
    - creating sites got its own hourly limit, and a refused create counts toward it;
    - `AddSites` no longer registers the clock (the host does);
    - availability is validated with FluentValidation;
    - a site with no canonical host fails with a named error.
- **Also changed.**
  - A query parameter that fails to bind is reported under its own name (`limit`), not as an unnamed field.
  - The admin document now:
    - gives a 201 its `Location` header;
    - names both codes a 409 on an idempotent create can carry;
    - drops the unreachable 403 from `SiteAuthor` routes.
  - The resolver boundary test names `SiteMembershipFacade.cs` and `SitesFacade.cs` by file instead of the whole folder.
  - `tenancy.md` rules 2 and 4 name site creation as the second place a site is entered.
- **Tests.**
  - Business and validators: zones, cursors, locales, one-line text with unpaired surrogates, and each field's error.
  - Two-site, over ApiService against SQL Server:
    - create writes three rows and one audit entry, and A's and B's tenant-root rows stay unchanged;
    - held, case-variant, deleted, reserved, and host-only slugs give byte-identical refusals from create and from
      availability;
    - every account in the seeded world lists exactly its own sites and roles;
    - pagination, and every bad query parameter named;
    - a cursor made from A's slug grants nothing;
    - reads by every role, and by the shared account on both sites;
    - non-members in both cases, and a deleted site, answer like no site;
    - a `siteId` in the body names nothing;
    - an idempotent replay works, and one account's key replays nothing to another;
    - a six-way race leaves one site, one owner, one host, and one audit entry, and each loser's answer is a taken
      address's;
    - the save path covers held, hosted, and reserved slugs, a non-address fault that throws, and a landed retry that
      counts as saved;
    - anonymous callers get 401, alike for a real and a missing site.
  - Unconfirmed limit (its own harness, limit 1):
    - one site, then 403 for a free, a taken, and a reserved address alike;
    - an owned site counts, deleted or not, and an Editor role does not;
    - a confirmed account is not limited;
    - six simultaneous creates by one unconfirmed account make one site. This fails three runs in three without the
      lock hint.
  - Startup is refused with a negative limit.
  - Contract and host:
    - every declared status, `Location`, the 409's codes, and the required `slug`;
    - no id in any schema;
    - startup refused without a valid zone;
    - the create limit counts refused creates;
    - the AppHost wiring, local and published;
    - creating a site is the only idempotent route.
- **Reviewers.** `site-isolation-auditor`, `architecture-reviewer`, and `api-contract-checker` found no blocker and no
  isolation major.
  - **Fixed:**
    - Terraform did not set the zone, so a deployed API would not start;
    - a lost commit acknowledgement could answer the creator 409;
    - one shared limit for create, list, and checks;
    - the folder-wide resolver allow-list;
    - rules 2 and 4;
    - the missing-host 500;
    - hand validation in availability;
    - the unnamed query-field error;
    - the 409 and `Location` declarations;
    - the 403 on `SiteAuthor` routes;
    - the cursor message;
    - the missing test cases the auditor listed.
  - **Recorded, not changed:**
    - authorization still runs before the rate limiter, so a refused site read is not counted (PP2.3's order, now
      decided);
    - refusals differ in timing, and only content is compared (PP2.7);
    - the tenant root's tables are joined through the caller's memberships for the list;
    - response schemas mark no member required, as with every existing record; a client-generation concern for PP3.
- **Left for later.**
  - Squatting by many confirmed accounts is left to PP14's site counts and PP19.9's velocity limits. Releasing the slugs
    of sites whose owners never confirmed stays an option for the operator console (PP19).
  - PP2.12:
    - a newly created site's subdomain must resolve at once, with no stale "unknown host";
    - the Site host calls `AddSites` and so needs `Sites:SubdomainZone`.
  - PP14: the entitlements check before creating (step 1).
  - PP17.2: a pending custom host under the platform zone can block a slug; refuse it there.
  - The provisioning prompt after PP9.5: `Provisioning`, `sites.provision`, default theme and settings. Numbered
    PP9.5a at PP2.14.
- **Not verified.** Nothing ran against Azure. The Terraform change is one environment variable.

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default
outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1400 of 1400
(1291 before this prompt). PP2.9's intermittent `IdentityModelTests` (`ManyServiceProvidersCreatedWarning`,
order-dependent) passed in this run and failed in an earlier one; they pass alone.

### PP2.11 Invitations and member management - done

```text
SCOPE: Add invite by email, accept, change role, and remove member endpoints.
CONSTRAINT: SITE-010; Template B.
RESTRICTION: Owner only. Invitations expire and are single-use.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Split at planning (owner-approved, 2026-10-27):* the prompt needed a new table, the first site outbox message with the
Worker's site resolver, and four endpoints, which is more than one seam (CLAUDE.md). PP2.11a invites and accepts; PP2.11b
lists members, changes roles, and removes them.

### PP2.11a Invite by email and accept - done

```text
SCOPE: Add invite by email and accept an invitation, with the invitation table and its email from the outbox.
CONSTRAINT: SITE-010; Template B and Template C.
RESTRICTION: Owner only to invite. Invitations expire and are single-use. Accepting needs the invited address, confirmed.
BEHAVIOR: Implement with two-site tests.
```

*PP2.11a delivery note (done 2026-10-27):*

- **What shipped.**
  - Two admin routes in `SiteInvitationsController`, which injects only `ISiteInvitationsFacade`:
    - `POST /api/v1/sites/{siteSlug}/invitations` (`SiteOwner`, `[Idempotent]`) answers 202 with `{id, role, expiresAt}`
      and stages the email. The answer is the same whether or not the address has an account, and it never carries the
      address.
    - `POST /api/v1/site-invitations/accept` (signed in, account-level, `[Idempotent]`) answers 200 with the joined site's
      summary.
  - `SiteInvitation`, the first site-owned entity: key `(SiteId, Id)`, a filtered unique index for one pending invitation
    per address per site, check constraints on role, status, acceptance, and expiry, and a rollback that refuses while
    rows exist (51010). Migration `SiteInvitations`.
  - Across the seam:
    - Contracts: `ISiteInvitationsFacade`, `SiteInvitationRequests`, `SiteInvitationId`, `SiteInvitationStatus`, four
      errors, and two audit codes (`site.member-invited`, `site.member-joined`).
    - Business: `SiteInvitationRules` and `SiteInvitationEmails`.
    - Validators for both requests.
    - `SiteInvitationsFacade` for inviting, and `SiteInvitationAcceptance` for accepting, which is the resolver.
    - `SiteInvitationsDataLayer`, `SiteInvitationMailDataLayer`, and `SiteInvitationTokens`.
    - `SiteInvitationRepository`, `SiteMemberRepository.IsMemberAsync`, and two `SitesUnitOfWork` saves.
  - Accounts gained `IAccountAddressCheck`, which answers only about the caller's own address. `EmailAddresses` and
    `EmailLinkOrigin` moved to `Managers/Email` so both modules share them.
  - Worker:
    - `OutboxHandlerRegistration` enters the delivery's site before a handler runs. This is the Worker's resolver, for
      every site message.
    - `AddSitesWorker` registers `SiteInvitationEmailHandler` when email is sent.
    - The AppHost and the Terraform set `Sites__AppBaseUrl` to the admin origin.
  - Rate limits: invites 20 an hour and accepts 20 an hour, per account.
- **Owner-approved decisions:** the split, 7-day links, and acceptance bound to the invited address, confirmed.
- **Defaults (DECIDE, stated in the decision log):**
  - 50 open invitations per site; the address being invited again does not count;
  - non-live sites can still invite and admit;
  - a revoke by re-inviting is not audited on its own.
- **What differs from the plan.**
  - The invite answer has no `email`: idempotent answers are stored, and an address does not belong there.
  - Accepting checks membership before the invitation, so the retry of a lost answer hears `already-member`, as the
    route's description says.
  - From review:
    - acceptance moved into its own file, so the resolver allow-list names only it;
    - the site is entered only once found not deleted;
    - same-address invites take turns under an app lock, with the unique index beneath it (one lock per site since
      PP2.14, under which the cap is counted again);
    - the cap no longer counts the invitation being replaced;
    - a boundary test keeps every file but the Worker's processor from making an outbox delivery, since a delivery now
      enters a site;
    - the message carries the invitation id alone.
- **Tests.**
  - Unit: the rules, the email (encoding, the link fragment, day wording), the token (round trip, altered, other purpose,
    garbage), the validators, address normalization, and the Worker registration.
  - Outbox: a delivery works on its message's site and account work on none, scope by scope.
  - Two-site, over ApiService against SQL Server:
    - `AssertSiteOwnedIsolatedAsync<SiteInvitation>` and the repository's read paths;
    - an invite is filed under its site alone, with its outbox message and audit entry there;
    - only the named site's Owner may invite, and strangers, suspended members, and B's Owner get A's answer as if A
      were not there;
    - re-inviting replaces only that site's invitation;
    - accepting joins only the invited site, and B's tenant root is unchanged, including for B's own Owner;
    - the link works once;
    - only the invited inbox, confirmed, may accept, in any letter case;
    - every unusable link gets one byte-identical answer, a token sealed for B naming A's invitation included;
    - a membership is never changed by an invitation;
    - six simultaneous accepts make one member, and six simultaneous invites leave one open;
    - each site has its own cap;
    - an idempotent replay works;
    - the email is redelivered under one id with a working link, is not sent once closed, and reads only as its site;
    - a refused accept files nothing under either site.
  - Contract: every declared status and code, no site id or address in the schemas, startup refused for bad lifetimes
    and caps, the accept limit, the idempotent route list, the AppHost wiring, and the model and migration lists.
- **Reviewers.** `site-isolation-auditor`, `architecture-reviewer`, and `api-contract-checker` found no blocker.
  - **Fixed:**
    - the rules and the decision log for the two new resolvers;
    - the outbox delivery reachable from anywhere;
    - the accept route's retry description;
    - the cap counting a replaced invitation;
    - concurrent invites leaving two open;
    - the unguarded rollback;
    - the misplaced doc comment;
    - the unused payload field;
    - the incomplete 400 descriptions;
    - the missing two-site cases.
  - **Recorded, not changed:**
    - a live link's refusals differ from a dead one's;
    - closed invitations are kept until PP19 purges them, and PP19.11a must erase by address;
    - the 429 title says "a minute" for the hourly limits, as `sites-create` already did;
    - an Owner can re-invite one address up to the hourly limit, since revoked invitations do not count;
    - `EmailAddressRules` now only forwards to the kernel.
- **Left for later.**
  - PP2.11b: the members list, role changes, and removal, with the 51003 and 1205 answers PP2.3 assigned to PP2.11, and
    the tenant-root two-site tests for a role change or removal on A leaving B's rows unchanged.
  - PP3: the admin app's `/join` page, which reads the token from the fragment and posts it. Moved to
    `/dashboard/join` at PP2.14 (PP-D19: the app's routes live under `/dashboard`).
  - PP14: the member count, checked at accept. PP19: the persisted key ring, and purging closed invitations.
- **Not verified.** Nothing ran against Azure. If `aspire run` was up, the first version of the migration may have
  reached your local database before its index changed in review: drop and re-create the database, or roll the
  migration back (it refuses while it has rows) and forward.

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1467 of 1467
(1400 before this prompt).

### PP2.11b Members list, role changes, and removal - done

```text
SCOPE: Add list members, change a member's role, and remove a member, on the site's admin routes.
CONSTRAINT: SITE-010; Template B; PP2.11a.
RESTRICTION: Owner only. The last active Owner can never be demoted or removed: SiteRoles' rules, the trigger's 51003, and a
deadlock (1205) all answer last-owner. Unknown and other sites' members are indistinguishable.
BEHAVIOR: Plan, wait for approval, implement with two-site tests, including a role change or removal on A leaving B's
rows unchanged (the shared account's above all).
```

*PP2.11b delivery note (done 2026-10-27):*

- **What shipped.**
  - Three admin routes in `SiteMembersController`, which injects only `ISiteMembersFacade`, all behind `SiteOwner`:
    - `GET /api/v1/sites/{siteSlug}/members` answers 200 with a page of `{id, email, role, status, joinedAt, isYou}`,
      ordered by join time and then account. `limit` runs 1 to 100 (default 50) and the cursor is opaque.
    - `PUT /api/v1/sites/{siteSlug}/members/{memberId}/role` with `{role}` answers 204. It is `[Idempotent]`, with the key
      optional.
    - `DELETE /api/v1/sites/{siteSlug}/members/{memberId}` answers 204. It is `[Idempotent]`, with the key optional.
  - New codes: 404 `member-not-found` and 409 `member-changed`. The existing 409 `last-owner` gets its first callers.
  - Across the seam:
    - Contracts: `ISiteMembersFacade`, `SiteMemberRequests`, two errors, and two audit codes
      (`site.member-role-changed`, `site.member-removed`).
    - Business: `SiteMemberCursor`. `SiteRoles`' last-owner rules get their first caller.
    - Validators for the list query and the role request.
    - `SiteMembersFacade` and `SiteMembersDataLayer`.
    - `SiteMemberRepository` gains a keyset page (`FromSql`, keyed by site), a tracked find, an owner count, and a
      remove.
    - `SitesUnitOfWork.SaveMemberChangeAsync`.
  - Accounts gained `IAccountDirectory` (`AccountDirectory`, `AccountAddressRepository`): addresses for the ids given,
    at most 100 a call.
  - Rate limits per account: list 60 a minute, changes 30 a minute.
- **Owner-approved decisions:**
  - the Owner sees members' addresses, through the new Accounts contract;
  - a member's id is their account id;
  - listing is Owner-only, as the prompt says.
- **What differs from the plan.**
  - The domain has no SQL Server package, so SQL error numbers are not read. After a failed save the unit of work asks
    again, as PP2.10 did. A change that would now leave no owner is `last-owner`, which covers both 51003 and 1205.
  - That second read has a `READCOMMITTEDLOCK` hint: a snapshot read could let a deadlock's loser see the site from
    before the winner's commit.
  - From review:
    - A member id is accepted only in the lower-case spelling the list writes, so a key matches one request.
    - Retries of an Owner's own step-down or removal are documented (403 `site-role-required`, 404 `site-not-found`),
      because the site policy runs before the replay.
    - `member-changed` tells the client to use a new key.
    - A fault that outlasted its retries with nothing changed is `member-changed`, not a 500.
    - The audit reason is a fixed `role:{was}->{now}`, not prose.
    - A boundary test keeps `IAccountDirectory` to the member list.
    - A test ties the list's page size to the directory's.
- **Tests.**
  - Unit:
    - the cursor (round trip, offsets, every malformed shape);
    - the validators;
    - both audit entries;
    - the page-size coupling.
  - Two-site, over ApiService against SQL Server:
    - each Owner lists exactly their own site's members, with the shared accounts' own role and standing on each;
    - addresses come from Accounts, and no address of a non-member appears;
    - pages cover every member once, A cursor from B, or the lowest position there is, lists only A's members.
    - every bad query parameter is named;
    - Editors, Authors, and the shared account get 403;
    - suspended members, strangers, and B's Owner get A's answer as if A were not there;
    - B's members, unknown ids, malformed ids, and other spellings are byte-identical 404s through A, with both sites
      unchanged;
    - **a role change and a removal of the shared account on A leave B's rows unchanged**, and the account's next request
      reflects each on A alone;
    - the shared account acting as B's Owner reaches only B's members, and its changes on B leave A unchanged;
    - suspended members keep their standing;
    - a repeat records nothing;
    - the last active Owner can be neither demoted nor removed, and a suspended Owner does not count;
    - an Owner who is not the last may step down or leave;
    - six-round and six-way races leave exactly one Owner, every loser answered `last-owner`;
    - the trigger's refusal is mapped through the unit of work;
    - a forced deadlock that outlasts its retries is answered `last-owner` only after the winner commits;
    - stale reads answer changed, not found, or done;
    - keyed replays of both writes, a key reused on another request, and keyed retries of an Owner's own change;
    - the change allowance.
  - Contract: every declared status, code, and description, the `memberId` description, the idempotent route list, the
    route list, and no site id in any schema.
  - **Checked by planting:** with the lock hint removed, the deadlock test fails three runs in three. The ordinary races
    pass without it: their losers arrive after the commit, and in the race runs 19 losers met the trigger (51003) and
    none deadlocked.
- **Reviewers.** `api-contract-checker`, `site-isolation-auditor`, and `architecture-reviewer` found no blocker and no
  major except the contract checker's one:
  - **Fixed:**
    - retry descriptions that promised a replay an Owner's own change cannot get;
    - `member-changed` advice for the key;
    - the `memberId` description and its two spellings;
    - the list's 400 description;
    - the `email` doc;
    - who may read the directory;
    - the weak cursor check;
    - the shared account acting from B;
    - the "provider-neutral" comment;
    - the 500 after exhausted retries;
    - the prose audit reason;
    - the page-size coupling;
    - staging a role through the data layer.
  - **Recorded, not changed:**
    - two Owners removing one member at once both hear 204, and only the first is audited;
    - the unit of work applies `SiteRoles` itself, as PP2.10's save does;
    - an Owner of two sites sees one account id on both.
- **Left for later.**
  - PP14: suspending and reinstating members for a downgrade (`SiteRoles.CanSuspend` is ready), and member-count limits.
  - PP3: the admin app's members page.
  - A route for an Editor or Author to leave a site, listing and revoking pending invitations, and email to a member who
    was changed or removed are not in any prompt yet.
  - PP19.11a must erase memberships before an account's row goes; until then the list shows `email: null` for it.
- **Not verified.** Nothing ran against Azure. No migration.

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1540 of 1540
(1467 before this prompt).

### PP2.12 PantryPress.Site host and host resolution - done

```text
SCOPE: Configure PantryPress.Site as the anonymous public site API, add it to the AppHost, and resolve Host to
SiteId through a cached SiteHost lookup, with {slug}.localhost support in development.
CONSTRAINT: ARCH-003, SITE-005, SITE-009, PSEC-004; sites.md and public-endpoints.md; add-public-endpoint.
RESTRICTION: No Identity or BFF cookies on this host. Read the site only from Host. No SQL per request once
warm. Reject IP-literal hosts.
UTILIZATION: public-site-reviewer.
BEHAVIOR: Plan, wait for approval, implement with known, unknown, mixed-case, port, www, and two-site tests.
```

*PP2.12 delivery note (done 2026-10-28):*

- **What shipped.**
  - `PantryPress.Site` is the anonymous public site API:
    - It references the database and Redis in the AppHost and waits for both, plus the migration service.
    - Every request except a health probe has its site resolved from the `Host` header. This runs after the
      forwarding-header strip.
    - A Host that names no active site gets the platform's neutral problem 404 (`not-found`, `no-store`). An unknown path
      on a real site gets the same document, whatever `Accept` asks for.
    - Locally a site answers at `{slug}.localhost` on the Site resource's port (SITE-009). The dashboard link says so.
  - Across the seam, in the Sites module:
    - Contracts: `IPublicSiteResolution` and `PublicSite`.
    - Business:
      - `PublicHostNames` splits off the port (1 to 65535, plain digits). It refuses IP literals in every spelling before
        any lookup, and stores the rest in `SiteHostNames`' form.
      - `SiteHostMap` is the cache entry, with its lifetimes and its fill delay.
    - Data layer: `SiteHostMapDataLayer` reads the map, fills it from SQL on a miss, and refreshes it.
    - Facade: `PublicSiteResolution` enters `ISiteContext`. It is the fourth facade resolver on the boundary list.
    - Repository: `SiteHostRepository.FindActiveAsync` (one query, keyed by host, active hosts only) and `ListHostsAsync`.
    - `SitesFacade` refreshes the new subdomain after a site is created (tenant-provisioning G-02, step 6).
    - Registration: `AddSitePublicResolution`.
  - The first cache adapter, brought forward from PP7.12:
    - `IPlatformCache` over `RedisPlatformCache` in `Managers/Caching`. It is the one file that names StackExchange.Redis,
      and it takes only a `PlatformCacheKey`.
    - `CacheConnection` in ServiceDefaults registers the Aspire Redis client. It fails fast, gives each command 500 ms,
      and adds no readiness check.
  - The host map:
    - Keys are `platform:site-host:{host}`. A host that names a site is cached for 10 minutes, one that names nothing for
      60 seconds.
    - Each entry carries a version. A fill writes only while the version is still the one its read saw.
    - The version outlives the value by a day, because the value expires as its own hash field.
    - A lookup that took more than 5 seconds from read to fill caches nothing.
  - The Site host's own pieces:
    - `IPublicSiteContext` must agree with `ISiteContext`.
    - `SiteProblems` writes every refusal and fault in full.
    - The host refuses to start if `Edge:TrustedProxies:ForwardHost` or `AllowedHosts` is set.
    - No Identity, authentication, antiforgery, session, or cookie.
  - ApiService connects to Redis for the refresh and carries on without it.
- **Decided by default (in the approved plan).**
  - No 301 to the canonical host from this API. Resolution reports the canonical host and whether the request used it;
    PP2.13 and PP7.13a answer with the redirect.
  - A Redis outage falls back to SQL and caches nothing.
  - No in-process cache in front of Redis, which would break "a host that changes hands resolves to its new site at once".
- **Tests (154 new; 1694 in all).**
  - Unit:
    - Host reading: ports, every IP spelling, look-alikes, lengths.
    - The map entry: round trip for every status, and every malformed entry read as a miss.
  - Platform cache, over the test AppHost's Redis:
    - a miss, a fill, and lifetimes;
    - a fill refused after one and after two invalidations;
    - the version kept after a short fill expires;
    - every call fails fast when Redis is unreachable.
  - Host resolution and two-site, over SQL and Redis with ApiService and the Site in memory:
    - each site's host resolves that site and enters it;
    - case, a trailing dot, and a port;
    - an unknown host is indistinguishable from an unknown path, under three `Accept` values;
    - IP literals and bare names are refused with zero SQL and zero cache calls;
    - a warm host makes no SQL, and a cold host makes exactly one query;
    - every forwarding header and every host-header trick, both now in `TwoSiteChecks`;
    - a custom domain, its `www` variant, and the old subdomain, each with its canonical host;
    - a pending host is answered like an unknown one;
    - a host changing hands, a canonical host moving, and a status change are each seen at once, with the other site's
      entry byte-identical;
    - without its refresh a write is not seen;
    - a lookup racing a write is refused, and a slow lookup caches nothing;
    - G-02: request, create, request again;
    - a site created with zone `localhost` answers at `{slug}.localhost` on any port;
    - every key is under `platform:site-host:`;
    - no `Set-Cookie`, and no sign-in services;
    - a known host still resolves with Redis unreachable.
  - Edge:
    - the `ForwardHost` and `AllowedHosts` refusals;
    - zero or two Host headers are refused without a lookup.
  - Wiring: the AppHost's references and waits.
  - Boundary:
    - the resolver list;
    - the cache adapter and package lists (one package per project);
    - only the Sites module and the Site host name the public resolver, and only the resolution middleware sets the
      public site.
  - **Checked by planting:**
    - Dropping the refresh after creation fails G-02.
    - Dropping the version condition fails three cache tests and the race test.
    - Letting a fill's lifetime cover the version fails the short-fill test.
- **Reviewers.** `site-isolation-auditor` and `public-site-reviewer` found no blocker. Both raised the same major issue.
  - **Fixed:**
    - Configuration could turn `ForwardHost` on and let a proxy choose the tenant. The host now refuses to start.
    - A fill shortened the version's life, so a very slow lookup could match a restarted count. The version now outlives
      the value, and the fill-delay guard was added.
    - A hung Redis was waited on for 5 s per command. Commands now give up after 500 ms.
    - A non-JSON `Accept` got a plain-text 404 without `no-store`. Every refusal is now written in full.
    - The public site holder and the resolver are now kept to their files by boundary tests.
    - The host-header tricks moved into the harness.
    - Missing tests: two Host headers, a `{slug}.localhost` site end to end, and the `ForwardHost` refusal.
    - Rule text on resolvers, status, and the cache.
  - **Recorded, not changed:**
    - Resolution enters a site whatever its status. The status answers are PP2.13's, owed before any endpoint reads
      site-owned data.
    - The request target and HTTP/2 `:authority` are Kestrel's to reconcile with Host; TestServer cannot show it.
    - `PublicSiteResolution` returns `PublicSite?`, not `Result<T>`, like `ISiteMembershipFacade.FindAsync`.
    - Health probes are mapped in Development only, so a deployed probe gets the neutral 404. This was already so, and
      is PP19's.
    - Redis eviction under memory pressure can drop a version early. The fill-delay guard covers that window.
- **Left for later.**
  - PP2.13: the status answers (SITE-008: 503 with `Retry-After`, 410) and the 301 to the canonical host, from
    `PublicSite`.
  - The first prompt that removes a host or changes a site's status (PP14, PP17, PP19): call `RefreshAsync` or
    `RefreshSiteAsync`, and make the refresh survive a crash through the outbox.
  - PSEC-001: a cap on uncached lookups under a flood of random hosts.
  - PP9.3 and PP19:
    - Superseded at PP2.14 (owner decision): not "Front Door must pass the reader's Host through" and "the ingress
      must accept tenant hosts", but Front Door keeps the origin's Host and overwrites X-PP-Reader-Host, read only
      with the edge secret (PP9.3).
    - Deployed health probes.
  - PP9.5: tenant-provisioning step 7, the edge purge of a new host.
- **Not verified.**
  - Nothing ran against Azure. Azure Managed Redis needs 7.4 or later for the per-field expiry; the local image is 8.6.
  - No migration.
  - **The intermittent race test.** `SiteMembersTwoSiteTests.Owners_stepping_down_at_once_through_the_unit_of_work_leave_one`
    (PP2.11b) failed in both full runs and passed in each of three runs of its class alone. It fails on the untouched commit before this prompt too: a full run of `8bfd0b4` in a separate worktree failed it the
    same way, beside PP2.9's intermittent `IdentityModelTests` and an admin-app start timeout. Under a full run the race
    can deadlock, and the harness's context has no retrying strategy, so SQL Server's deadlock surfaces as EF Core's
    `InvalidOperationException` rather than the `DbUpdateException` or `RetryLimitExceededException` the unit of work
    maps; production's context retries (`EnrichSqlServerDbContext`). Not changed here: it belongs with PP2.11b.

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default
outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1693 of 1694
(1540 before PP2.11b's note; the one failure is the race test above).

### PP2.13 Public site context and status - done

```text
SCOPE: Add GET site context on PantryPress.Site returning public identity and status with SITE-008 and SEO-007
semantics.
CONSTRAINT: SITE-008, SEO-007; add-public-endpoint.
RESTRICTION: No private settings or member data in the response.
BEHAVIOR: Plan, wait for approval, implement with a test per status.
```

*PP2.13 delivery note (done 2026-10-28):*

- **What shipped.**
  - `GET /api/public/v1/site`, the Site host's first route. A site open to readers answers 200 with its name, tagline,
    locale, canonical host, and whether the request used it, cached `public, max-age=60`. Nothing private: no site id,
    slug, time zone, status, setting, or member.
  - The status answers, owner-approved (DECIDE defaults, said out loud):

    | Status | Answer | Code | `Retry-After` |
    | --- | --- | --- | --- |
    | Live, ReadOnly | 200, identical | - | - |
    | Provisioning | 503 | `site-coming-soon` | 30 |
    | Suspended, Offline | 503, identical | `site-unavailable` | 3600 |
    | Deleted | 410 | `site-gone` | - |

    Each refusal is the neutral problem document, `no-store`, with nothing of the site's in it. An unknown path keeps the
    neutral 404 whatever the site's status.
  - Across the seam:
    - Sites Business: `PublicSiteStatus`, the status rule.
    - Sites Contracts: `IPublicSitesFacade`, `PublicSiteDetail`, `PublicSiteIdentity`, and three `SiteErrors`. `ErrorKind`
      gains `Unavailable` (503, with `Retry-After`) and `Gone` (410).
    - Sites Facades: `PublicSitesFacade`. It does no I/O and refuses a site the request did not resolve.
    - The host map entry is format version 2 and carries the identity, percent-encoded, so a warm request makes no
      query. A closed site's entry carries none (`PublicSiteIdentity.Withheld`). A version 1 entry reads as a miss.
  - The Site host:
    - MVC's core only. `SiteStatusFilter` is a global resource filter, so every public controller answers a closed
      site's status before it binds or reads anything.
    - `PublicSurfaceConvention` refuses a route outside `api/public/v1` and, until PP12, any bound request input.
      `EnsureControllersOnly` refuses a minimal endpoint. Both are checked at start.
    - Kebab-case enums. Every route declares 404, 410, 503, and 500. The `public-v1` OpenAPI document is served in
      Development only, behind host resolution.
- **Decided by default (in the approved plan).**
  - No 301 from this API: it reports the canonical host, and the page's 301 is PP7.13a's. This moves the PP2.12 note's
    "301 from `PublicSite`". A closed site's status comes before any redirect.
  - The 200's 60 seconds may show a closed site's name for up to a minute until PP9.5 purges on a status change.
    Refusals are never cached, so a restore is immediate.
- **Differs from the plan.**
  - `canonicalHost`, not `canonicalUrl`: the scheme and port are the edge's, and a local `{slug}.localhost` run's differ.
  - The response record is `PublicSiteDetail`, after the module's nouns (`SiteDetail`), not `SiteContextResponse`.
- **Tests (85 new; 1779 in all).**
  - Unit:
    - the status rule for every status;
    - the facade's answers and its site check;
    - the host map entry: any text and every value the columns allow round-trip, and damaged or old entries are misses;
    - the surface check: routes, bound input, and the cancellation token;
    - kebab-case enums.
  - Over SQL and Redis with the Site in memory:
    - a test per status, with its code, `Retry-After`, caching, and the problem document's fields;
    - live and read-only identical, suspended and offline indistinguishable;
    - a deleted site with no canonical host left;
    - a status change and a restore seen at once;
    - a rename seen at once after its refresh, and not without it;
    - a host that changes hands answering its new site, with no trace of the old one;
    - a closed site's name absent from its cache entry;
    - every host-header and forwarding trick, and a query or header naming a site;
    - a custom domain, its subdomain, and a closed site's alias;
    - a non-JSON `Accept` on a closed site;
    - an unknown path on a closed site;
    - no SQL warm, one query cold, and a row the create validator would refuse still served from the map;
    - 405 for writes, the document in Development only, and no cookie on the route.
  - The problem-code catalogue now reads the Site host and checks that a status has one code on both hosts.
  - **Checked by planting:**
    - Skipping the facade's status check leaves the integration answers right, because the global filter refuses. Only
      the facade's own unit tests fail.
    - Answering Offline as "coming soon" fails four tests, the indistinguishable pair among them.
- **Reviewers.** `public-site-reviewer`, `site-isolation-auditor`, and `api-contract-checker` found no blocker.
  - **Fixed:**
    - A non-JSON `Accept` on a closed site came back as a generic 503 with no code. For a controller's answer, the problem
      details service handed the document to MVC's writer, which rebuilt it. `SiteProblems` now writes the JSON itself.
    - The Site host's 5xx code was `server-error`, where ApiService and the gateway say `unexpected-error`. It is aligned
      now (pre-release), and the catalogue reads the Site host.
    - A row the create validator would refuse - an empty name, a line break, a locale out of shape - was read from SQL on
      every request, because the entry's reader refused it. The reader now checks only format and column lengths.
    - A closed site's name sat in the shared cache. It is withheld now.
    - A deleted site with no canonical host left reported `isCanonical: false` for the host standing in as canonical.
    - The Site host had no guard against binding a site id. It now binds nothing until PP12 brings ApiService's
      `SiteIdBindingConvention` with its first input.
    - A minimal endpoint would have escaped the status answers. The host now refuses one at start.
    - Missing pieces: kebab-case enums, declared 500s, the rename and host-hand-over tests, and the refresh duty for a
      rename in `tenancy.md`.
    - Each test class now shares one SQL counter. A new interceptor per test built EF Core a new internal service
      provider each time, and past twenty EF Core refuses (`ManyServiceProvidersCreatedWarning`). That is what failed
      `IdentityModelTests` in the first full run, and probably PP2.9's intermittent failure of it.
  - **Recorded, not changed:**
    - The name and tagline are the site record's. Once the theme snapshot carries the brand (PP11.4), a page takes its
      branding from the snapshot alone.
    - The SSR server does not call this route per page, since a page makes one page-data fetch. PP7.13's page data
      carries this context.
    - The 200 varies by Host alone, so every cache of it must key on Host or the site id (PP7.12, PP7.13a, PP9.4) -
      since PP2.14 the resolved host, never the inbound Host.
    - During a rolling deploy, old and new Site replicas read each other's entry as a miss. That costs SQL until the
      rollout ends and never crosses sites.
    - `HEAD` is 405.
- **Left for later.**
  - PP7.13 and PP7.13a: carry this context in page data, answer the page's 301, and send the reader's host to the Site
    (superseded at PP2.14: in `X-PP-Reader-Host` with the internal service token, not as the real `Host`).
  - PP8, PP10, and PP11: a change of a site's name, tagline, or locale calls `RefreshSiteAsync` (`tenancy.md`).
  - PP12: bring `SiteIdBindingConvention` and plain-language binding errors to the Site host with the first input, then
    lift the refusal. Refuse reader writes on a ReadOnly site.
  - PP14: the trial-expired answer (SEO-007, BILL-006) is its own decision, not `site-coming-soon` by default.
  - PP7 (G-01): a `Live` site with no page data answers "coming soon".
  - PP9.5: purge the edge on a status change.
  - PSEC-001: a rate limit on this read. It is served from Redis with no SQL once warm.
- **Not verified.** Nothing ran against Azure. No migration.
  - **The intermittent race test.** `SiteMembersTwoSiteTests.Owners_stepping_down_at_once_through_the_unit_of_work_leave_one`
    (PP2.11b) failed in the first and third full runs, the same way as recorded at PP2.12. The second run also failed at
    least 20 persistence schema tests (its listing was cut off there), which passed alone (84 of 84); that run shared
    the machine with another session's work.

Verification: `dotnet build PantryPress.slnx` (0 warnings, separate artifacts path while `aspire run` held the default
outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1778 of 1779
(1694 before this prompt; the one failure is the race test above).

### PP2.14 Tenancy audit - done

```text
SCOPE: Audit PP2 against SITE-001–005, 008–010, ARCH-003, ARCH-015, PSEC-004, and PSEC-007. Report only.
CONSTRAINT: Template L.
UTILIZATION: site-isolation-auditor, public-site-reviewer, architecture-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```

*PP2.14 delivery note (done 2026-10-28):* the audit (Template L; `site-isolation-auditor`, `public-site-reviewer`,
`architecture-reviewer`) found no blocker and no way for one site to reach another's data: 2 high, 6 medium, and about 20
low findings. The owner approved "fix all". As at PP1.12, the fix shipped as one change the constitution would have split
(the save fixes, a rate limit, a contract tweak, rules, and the deployment decision), recorded here as one because the
owner asked for one. The review of the fix (`architecture-reviewer`, `site-isolation-auditor`, `public-site-reviewer`,
`api-contract-checker`, then a second look by the isolation and public-tier reviewers) changed it again; what follows is
what shipped. Decision log, 2026-10-28 (PP2.14).

- **High, fixed: a site created under the unconfirmed-account cap could be answered 201 and never saved.** The save
  accepted its changes before its commit, so a commit that failed was retried as an empty transaction and called saved,
  and the idempotency store replayed the 201 for a day. Both saves that open their own transaction now accept changes
  only after commit (`SitesUnitOfWork`). From review: each also looks for its own row only once it holds its lock, so a
  retry racing its own in-flight commit meets its row instead of refusing the creator's own site (over the cap) or
  revoking its own invitation. `A_commit_that_failed_under_a_limit_is_saved_again_on_the_retry` fails without the fix
  (checked by reverting it) and passes with it; `An_invitation_whose_commit_failed_is_saved_again_on_the_retry` is its
  invitation twin.
- **High, decided by the owner: how the reader's host reaches the public tier when deployed.** The rules and the code
  read the connection's Host alone, while the Terraform and PP9.3 had Front Door rewrite it. Asked twice - the second time
  once review showed that the Front Door profile and the Container Apps environment are shared with CreatorPantry, so
  `X-Azure-FDID` and an address prove nothing - the owner chose **hardened forwarding**. Front Door keeps each origin's
  own Host. A rule set on PantryPress's sites routes overwrites `X-PP-Reader-Host` and adds the edge secret
  (`X-PP-Edge`). The SSR server and the Site believe that header only with the edge secret, and the Site also with the
  SSR server's internal service token, compared in constant time and by secret alone. `ForwardHost` stays refused for
  good, and caches key on the resolved host, never the inbound Host. The owner approved amending CLAUDE.md (site isolation
  and the first restriction), ARCH-003, PSEC-004, PP-D03's text, ADR 0008 and ADR 0013, `public-endpoints.md`,
  `tenancy.md`, `rendering.md`, the architecture, and PP7.2a, PP7.13, PP7.13a, PP9.2, PP9.3, and PP9.4. Superseded notes
  are marked where they stand. PP9.3 builds it, with the secret's place in Terraform state recorded as an exception,
  rotation overlap, and its spoofing tests; PP7.13 owns the SSR-to-Site hop. Until then a deployed blog answers the
  neutral 404, as before.
- **Medium, fixed:**
  - *ApiService had no Redis in the Terraform.* It has had Redis since PP2.12 (`locals.tf`, `keyvault.tf`), and the stale
    "no consumer" notes are corrected. Entra ID for Redis is PP19's.
  - *A signed-in caller's refused site lookups were never counted.* Every signed-in request to a `{siteSlug}` route is now
    counted per account before the site policy (`RateLimits:SiteLookupsPerAccountPerMinute`, 300). The 429 is the same
    for a real address and an unheld one. From contract review: the admin document's 429 now says so and declares
    `Retry-After`, and a 429 is a problem document whatever the caller accepts.
  - *Invitation links opened `/join`, outside PP-D19's routes, and read a key of their own.* They now open
    `/dashboard/join` and read `Accounts:AppBaseUrl`, the one key. From review, the account-security link moved to
    `/dashboard/account/security`, and `/forgot-password` joined `frontend.md`'s client-rendered list. PP3.9 now builds
    the join screen.
  - *No prompt owned provisioning or SITE-003's 60 seconds.* PP9.5a now does. A `Live` site with no page data answers
    coming soon (PP7.13, PP7.13a).
  - *The two-site race test was intermittent.* It now runs in contexts that retry, as every host's does. It passed in
    every full run here.
  - *The module's layering differed from `backend.md`.* The save outcomes moved to `Business/`, facades may name neither
    a repository nor a gateway (`ModuleBoundaryTests`), and `backend.md` describes the unit of work as built. A re-check
    under a lock is the same Business rule the facade asked first (`OwnedSiteLimit.Allows`,
    `SiteInvitationRules.HasRoomForAnother`).
- **Low, fixed:**
  - *Ordering and locks.* Invitations take turns under one lock per site (it was per address), named from the site
    context, with the cap counted again under it. The lock gives up after five seconds (51011) rather than carry on.
  - *Startup refusals.* The host refuses a route that names a site after `sites/` by anything but a required
    `{siteSlug}`. The public site refuses a top-level `AllowedHosts` other than `*`.
  - *Boundary tests.* The membership decision is asked only by the site policy's handler. The resolver allow-list names
    the kernel's tenancy files one by one. A site-owned type's key leads with `SiteId`. Hosts query nothing themselves,
    raw ADO.NET included.
  - *New tests.* A trusted proxy, one hop or two, is believed about the reader and never about the host, and an
    untrusted peer about nothing. `X-PP-Reader-Host` names nothing until PP9.3. B's invitations never wait on A's lock.
  - *Smaller changes.*
    - Sites asks `IAccountEmailConfirmation` rather than the publishing check.
    - Accepting an invitation is `SiteInvitationRules.Accept`, decided at one instant.
    - The 413's code and title are one set of constants on all three hosts.
    - The accept request's token is documented as percent-decoded.
    - `tenant-provisioning.md`, the register's SITE-004 row, and the infrastructure README are brought up to date.
    - Owners are named: PP9.8 for the random-host flood, PP12 for a 413 raised while binding a body (today it would be a
      500).
- **Accepted, not changed:** a site route's refusal takes two queries for a live slug and one for none, which tells only
  what availability and the site's own host already say (PP2.7 left the call here). The public site's host-filter check
  also accepts an empty list, which configuration cannot produce.
- **Declined, with reasons:** typed ids in outbox payloads, which are a stored wire format whose handler wraps them (now
  in `backend.md`). Storing an invitation's address once: one copy is the address it is sent to, the other the unique
  index, and PP19 purges closed invitations.
- **Checkpoint (PP2.14):** "Two sites cannot see each other; `demo.localhost` resolves through the site API; members have
  the right powers."
  - *Two sites:* met. The two-site suites pass, every obligation in `tenancy.md` has a named test, and three review
    passes found no isolation hole.
  - *`{slug}.localhost`:* met in process. `SiteHostTests.A_site_at_its_local_address_answers_there_with_any_port`
    creates a site through ApiService with the zone `localhost` and resolves it with any port, any case, and a trailing
    dot; `SiteContextTests` reads the real `/api/public/v1/site`. No `demo` site is seeded, and it was not shown on a
    live `aspire run` (none of PantryPress's was up).
  - *Member powers:* met. `SiteMembersTwoSiteTests` and the policy tests pass, the last-owner guard included.
- **Not verified:**
  - No live `aspire run` demo of `demo.localhost`.
  - Kestrel's own answer to a Host it cannot parse (the in-process test server skips Kestrel).
  - Azure: whether Front Door's rule set overwrites a client's header and can carry the edge secret, its cache key on a
    shared origin Host, and Azure Managed Redis 7.4 or later and its eviction policy.
  - `terraform fmt` and `validate`, with no CLI here.
- **Environment, not code:** one full run had `AdminAppTests.Gateway_serves_the_admin_app_and_keeps_its_own_health_endpoint`
  time out after 5 m 30 s while it started the admin dev server on the real AppHost. The final full run on the same tree
  passed it.

Verification: `dotnet build PantryPress.slnx` (0 warnings; built to a separate artifacts path, as `aspire run` may hold the
default outputs), `dotnet format PantryPress.slnx --verify-no-changes` (clean), and `dotnet test PantryPress.slnx` 1795 of
1795 (1779 before this prompt).

## PP3 — Design system and admin shell

### PP3.1 Design-system decisions - done

```text
SCOPE: Write src/web/PANTRYPRESS-DESIGN-SYSTEM.md: principles, token architecture, the two entry points
(@pantrypress/ui for admin and the platform's own public pages, @pantrypress/ui/themes for public themes),
accessibility rules, and naming. Leave a "The public page" heading for PPL.6 to fill (PP-D19).
CONSTRAINT: PP-D07; design-system.md.
RESTRICTION: Document only.
BEHAVIOR: Show the draft, wait for approval, write.
```

### PP3.2 Token foundation - done

```text
SCOPE: Implement the shared token foundation (color, type, space, radius, elevation, motion) with light and
dark modes, as CSS custom properties exported from @pantrypress/ui.
CONSTRAINT: PP3.1; design-system.md.
RESTRICTION: Tokens are the only place colors live. Self-hosted fonts only.
BEHAVIOR: Plan, wait for approval, implement with a contrast test.
```

*PP3.2 delivery note (done 2026-10-28):*

- **What shipped.**
  - `projects/pantrypress-ui/src/styles/tokens.css`, exported as `@pantrypress/ui/tokens.css` and loaded by
    `pantrypress-admin` ahead of its own styles. It holds every color as an `--L-*` / `--D-*` pair (the owner-approved,
    logo-led palette: teal accent, orange highlight and focus), the active tokens switched by `data-mode` (light, dark,
    and auto in CSS alone; no attribute is auto, and any element may set its own), and the type, space, radius,
    elevation, and motion families.
  - Fonts are system stacks (owner decision): nothing is fetched. PPL.6 brings self-hosted Fredoka and DM Sans and
    switches `--f-display` and `--f-body`.
  - `tokens.spec.ts`, 20 tests. It measures WCAG 2.x contrast for every pair that can meet, in both modes, and requires
    every role to be measured or named exempt. It checks that each role is switched in all three mode blocks and that
    those blocks stay in order. It refuses a literal color outside an `--L-*` or `--D-*` value, in the token file and
    in every other style source of the library and the admin app. It also checks that reduced motion makes every
    duration instant. Each rule was shown failing on a deliberate break. `contrast.ts` is the formula, kept out of the
    package for the specs and PPL.6's focus-ring spec.
- **Differs from the approved plan.**
  - `line-subtle`, a new admin-only role for decorative dividers, as approved. The design-system document records it,
    with `line` held to 3:1 because it outlines inputs.
  - After `design-review`:
    - Reduced motion is `0.01ms`, not `0s`, so `transitionend` still fires.
    - `sideEffects` is `["*.css"]`, so a script import of the tokens survives bundling.
    - `<meta name="color-scheme">` is in the admin page.
    - The literal-color check reaches beyond the token file, and the role-coverage and block-order checks were added.
  - PANTRYPRESS-DESIGN-SYSTEM.md now records:
    - where the tokens live;
    - `data-mode` on `<html>`, reserved from component inputs;
    - the focus ring as an offset `outline`;
    - fills that hold no focusable control, and notices and toasts on `surface`;
    - status icons and borders drawn in `-text`;
    - links underlined in running text;
    - `hl` only under `hl-ink`;
    - which type steps are body text;
    - the deliberate departure from the Studio mockup's names and indigo.
- **Open, for later prompts.**
  - **The `line` drift.** Spec 4.1's public `line` is decorative (about 1.3:1), so a public input border drawn in it
    would fail WCAG 1.4.11. PP7.4 and PP11 settle the public side.
  - **`hl` as a mark on `bg`.** Light `hl` measures about 2.3:1 on `bg`, so it is used only as a fill. A star or icon
    drawn in it on the platform home needs a new role or a darker value, with the owner's approval.
  - **Mode resolution.** It is checked by parsing, not in a browser. PP3.6's Playwright run should read computed
    styles for each mode, nested and under each system preference.
  - **How the spec reads `tokens.css`.** It reads the file from disk, relative to `src/web`. It needs another way if the
    library's tests move to Vitest browser mode.
- **Verification.**
  - Tests: `ng test pantrypress-ui` (20 of 20) and `npm test` (all three projects).
  - Lint and format: `npm run lint` and `npm run format:check`, both clean.
  - `ng build pantrypress-ui`: `styles/tokens.css` and its export are in the package.
  - `ng build pantrypress-admin`, built to a scratch path: the styles bundle is 1.04 kB compressed.
  - Not run: a live `aspire run` or a browser check of the modes.

### PP3.3 Admin primitives: actions and inputs - done

```text
SCOPE: Add admin primitives: button, icon button, text field, textarea, select, checkbox, radio group,
switch, and field wrapper with label, hint, and error.
CONSTRAINT: add-admin-component; design-system.md.
BEHAVIOR: Plan, wait for approval, implement with unit and axe tests.
```

*PP3.3 delivery note (done 2026-10-28):*

- **What shipped.** Nine primitives in `@pantrypress/ui` (`src/primitives/`), exported with a `Pp` prefix.
  - On the browser's own elements, so forms, `routerLink`, and the keyboard work natively:
    - `button[pp-button]`, `a[pp-button]`, `button[pp-icon-button]`, `a[pp-icon-button]`;
    - `input[pp-text-field]`, `textarea[pp-textarea]`, `select[pp-select]`.
  - Custom elements that work in reactive forms, over native inputs: `pp-checkbox`, `pp-switch`, `pp-radio-group`.
  - `pp-field` gives its one control a label, a hint, and an error through `PP_FIELD`.
  - Owner-approved choices:
    - the native-element approach, with the library's lint allowing kebab-case attribute selectors;
    - `disabled` and `disabled-ink` token pairs, exempt from contrast;
    - `axe-core` 4.14.0 as a new devDependency, its only addition;
    - `eslint.ssr-safety.js` over `primitives/`.
  - `@angular/forms` joins the library's peer dependencies.
- **Tests.** 72 library specs, up from 20. They cover:
  - every variant and state, with axe in each;
  - reactive-form read, write, disable, and touched;
  - a busy button or link that ignores a press;
  - caller `aria-*` merged with the field's;
  - `[ngValue]` options;
  - a value the form puts straight back;
  - a server render (`renderApplication`) that gives the same ids twice.

  These were shown failing on a deliberate break: the radio group's sync, the per-application id sequence, and axe
  itself (`axe.spec.ts`).
- **Differs from the approved plan.**
  - After `design-review`:
    - A text control keeps a caller's own `aria-describedby` and `aria-invalid`, joined with the field's. Those inputs
      are aliased to the native names, with a reasoned lint opt-out.
    - Ids come from `PpIdSequence`, one counter per application, so a prerendered page's ids do not depend on which
      worker rendered it and match the browser's.
    - Busy buttons drop hover and press styling.
    - A radio group is touched only when focus leaves the group.
  - The busy guard listens in the capture phase: the caller's `(click)` runs before a host listener, which the first
    run proved.
  - Checked state is written to the element by an effect as well as bound, so a value set and undone before the view
    refreshes still shows truly.
  - "Arrow keys move between radios" is the browser's own behavior over one radio name. jsdom cannot press arrows, so
    PP3.6's browser run proves it.
- **Open, for later prompts.**
  - **Busy is only heard as "unavailable".** The spinner has no words, so a task that must say its progress aloud
    uses PP3.4's live region.
  - **The checkbox has no `error` or `required`.** Sign-up's consent box (PP3.8) needs both.
  - **Forced colors.** A disabled switch looks like an enabled one there. `tokens.spec.ts` forbids system colors in
    library CSS, so a `forced-colors` block needs a decision first.
  - **The busy guard's gaps.** It does not stop an ancestor's capturing handler, a middle-click on a busy link, or
    `requestSubmit()`.
  - **"(optional)" and "Error:" are English.** The admin app's i18n decides how they are translated.
  - **Browser checks for PP3.6:**
    - the switch's `::before` in Firefox and Safari;
    - `:dir(rtl)`;
    - Safari's native select;
    - the unchecked box and radio borders, and `accent-hover`, `accent-active`, and `danger` against `bg` in both
      modes.
  - **The axe helper lives in `src/`,** which the themes entry point may not import, so PP7's reader specs need their
    own.
- **Verification.**
  - Tests: `ng test pantrypress-ui` (72 of 72) and `npm test` (all three projects).
  - Lint and format: `npm run lint` and `npm run format:check`, both clean.
  - Builds: `ng build pantrypress-ui`, and `ng build pantrypress-admin` to a scratch path.
  - Not run: a browser, `aspire run`, or a Playwright flow. There is no screen yet; PP3.6's showcase is the first.

### PP3.4 Admin primitives: layout and feedback - done

```text
SCOPE: Add card, page header, tabs, toolbar, dialog, drawer, toast region, notice, empty state, progress, and
status pill.
CONSTRAINT: add-admin-component.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP3.4 delivery note (done 2026-10-28):*

- **What shipped.** Eleven primitives in `@pantrypress/ui`, exported with a `Pp` prefix:
  - `pp-card` and `pp-page-header`;
  - `pp-tabs` and `pp-tab`, in the ARIA tabs pattern;
  - `pp-toolbar`, with roving focus;
  - `pp-dialog` and `pp-drawer`, on the native `<dialog>` with `showModal()`;
  - `pp-toast-region` and the `PpToaster` service;
  - `pp-notice`, `pp-empty-state`, `pp-progress` (on the native `<progress>`), and `pp-status-pill`.

  There are no new tokens. Owner-approved choices:
  - Toasts are `surface` panels.
  - A success or note with no action leaves after 8 seconds, held while hovered or focused. Anything else waits.
  - The toast timer is the library's one timer, with a reasoned per-line lint opt-out.
  - The dialog's focus order on opening.
- **Tests.** 125 library specs, up from 72.
  - Every primitive in each state it has, with axe in each.
  - The keyboard:
    - tabs and toolbar, right to left and with modifiers;
    - the toolbar's single tab stop as controls come, go, and enable;
    - its text fields keeping their own arrow keys.
  - Dialogs:
    - focus on opening and its return;
    - Escape;
    - the backdrop rules;
    - a stale `close`;
    - removal while open.
  - Toasts:
    - stay, hold, and eviction rules under fake timers;
    - focus when a toast goes;
    - timer cleanup.
  - Speech moving into an open dialog.
  - A server render of every primitive.

  Nine checks were shown failing on a deliberate break.
- **Differs from the approved plan.**
  - **The first-focus marker is `ppInitialFocus`.** The template lint refuses `autofocus`, which still works where
    present.
  - **Speaking, after `design-review`.** Everything the library says goes through one polite announcer, the shell's or
    the open dialog's, because a modal makes the page inert and so unheard. The toast list is not live, so toasts no
    longer read out their buttons. A note or success notice that announces is said through the announcer; a warning or
    error is an alert.
  - **Toasts, after `design-review`.**
    - The three-toast limit counts only those that leave by themselves, so one that waits is never dropped.
    - Hover and focus hold separately.
    - Focus moves on when a focused toast goes.
    - The region is a "Notifications" landmark.
  - **The toolbar, after `design-review`.**
    - It roves only between buttons and links.
    - It re-checks its tab stop after every render.
  - **Dialogs, after `design-review`.**
    - An alert dialog is described by its body and never closes on the backdrop.
    - A backdrop close needs the press to start there.
    - The body scrolls by itself.
    - First focus skips controls that cannot take it.
  - **Tabs and the toolbar ignore modified keys.**
  - **Progress fixes.** A max of zero or less shows the bar as indeterminate. Reduced motion holds the bar part-way,
    never full.
  - **`tokens.spec.ts` measures `accent` on `line-subtle`.** That is the progress fill on its track.
  - **Server renders have a spec file of their own.** A server render puts its DOM classes on the global object.
- **Open, for later prompts.**
  - **PP3.6's browser run:**
    - what screen readers actually say for toasts, notices, and speech inside a dialog;
    - the inert page, trapped focus, Escape's `cancel`, and `::backdrop` reading `--overlay`;
    - the dialog body's scrolling;
    - the progress pseudo-elements and the tab list's overflow;
    - `:dir(rtl)` on the drawer;
    - both modes as drawn.
  - **PP3.9: scroll padding.** The shell sets scroll padding for its fixed areas, so no toast or header covers a
    focused control (2.4.11).
  - **Unsaved changes.** Escape and Close have no veto yet. A form that must guard unsaved changes needs one added when
    the first such dialog arrives.
  - **Detection limits.** Right-to-left detection reads `dir`, not CSS `direction`. A `pp-tab` nested in a wrapper
    becomes an orphan panel; the doc says each is a direct child.
- **Verification.**
  - Tests: `ng test pantrypress-ui` (125 of 125) and `npm test` (all three projects).
  - Lint and format: `npm run lint` and `npm run format:check`, both clean.
  - Builds: `ng build pantrypress-ui`, and `ng build pantrypress-admin` to a scratch path.
  - Not run: a browser, `aspire run`, or a screen reader.

### PP3.5 Admin primitives: data - done

```text
SCOPE: Add list shell with paging and sorting, search field, chip group, and an uploader shell.
CONSTRAINT: add-admin-component.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP3.5 delivery note (done 2026-10-29):*

- **What shipped.** Four primitives in `@pantrypress/ui`, exported with a `Pp` prefix. They hold no data: each takes
  plain inputs and says what the reader did, and fetching, cursors, debouncing, and sending files stay the app's.
  - `pp-list`, the list shell, around rows the app draws.
    - It is a region named by its `label`, with slots for search, filters, and the empty state.
    - Sorting is a "Sort by" select over typed `sortOptions` with `[(sort)]`.
    - Paging is Previous, Next, and "Page n" (owner-approved: lists page by cursor and know no total, and the app keeps
      the cursors).
    - `status` is `loading`, `ready`, or `error`. The first load shows progress. A later one keeps the rows in view,
      marked busy. An error is an alert with Try again. Each answer after the first says `resultsText` once.
  - `pp-search-field`.
    - A search landmark around a labelled `<input type="search">`, with Clear and Search buttons.
    - `searched` fires on Enter or Search, and with `''` once the field is emptied.
    - Escape with words in the field clears them and goes no further.
    - No debounce (owner-approved), so the toast's stays the library's one timer.
  - `pp-chip-group`.
    - A `fieldset` over native checkboxes, giving an array in the options' order.
    - With `multiple="false"`, native radios instead.
    - A chosen chip has the accent fill and a check mark.
  - `pp-uploader`.
    - A visible button opens the browser's own picker; a drop is the extra.
    - `accept` and `maxBytes` are a courtesy check that names each refused file and why; the server still sniffs and
      scans (MED-001).
    - The app's `items` draw as progress, then Added or Not added, with Try again and Remove.

  There are no new tokens or dependencies. `PANTRYPRESS-DESIGN-SYSTEM.md` has a row for each primitive and a "Data
  primitives hold no data" rule.
- **Tests.** 165 library specs, up from 125. They cover:
  - every state, with axe in each;
  - focus: after paging, after Try again in the list and in the uploader, after Remove (next, previous, button, then
    the uploader itself), after dismissing refusals, and when rows hidden by an error held it;
  - announcements said once: results only after the first answer, and files chosen, refused, added, or failed, never
    progress or a first sight;
  - the courtesy checks (`acceptsFile`, `sizeInWords`), drops while enabled and disabled, and picker reset;
  - chip and search reactive forms;
  - a server render of all four.

  Thirteen rules were shown failing on a deliberate break.
- **Differs from the approved plan.**
  - **The search output is `searched`, not `search`.** `search` is a native event name.
  - **The search field is a `div` with the search role, not a `form`,** so it may sit inside a form.
  - **The chosen sort is bound as an attribute too.** A server render writes no DOM property, and its spec caught the
    first paint showing the wrong sort.
  - **The library's tests now run isolated (`isolate: true` in `angular.json`).**
    - The Angular builder leaves isolation off by default, so `server.spec.ts`'s comment that "Vitest isolates files"
      was never true.
    - A server render's DOM classes leaked into later specs. Toolbar specs failed 2 runs in 4 once the four new files
      changed the order.
    - HEAD was green 5 of 5 in a worktree; with isolation this change is green 5 of 5, at about 3.7 s.
    - The comment now names the setting.
  - **After `design-review`:**
    - **Focus never falls to the page.** Try again leaves focus on the list, or on that file's Remove button. Remove
      moves focus to the next file's Remove, else the previous one's, else the choose button, else the uploader.
      Dismissing refusals moves it to the choose button. Rows or an empty state hidden while holding focus hand it to
      the list.
    - **Paging focuses the rows, not the region.** That puts the reader past the search and filters; the list itself
      takes focus when no rows show.
    - **A choice is "chosen".** Only a finished file is "added", and refusals add "The reason is listed below."
    - **A drop on a disabled uploader is held,** so the browser never opens the file in place of the dashboard.
    - **New inputs and defaults.** The uploader has a `variant` input for a primary choose button. Only the pager button
      pressed shows busy. Loading says "Loading posts" from the label. The chip's check mark keeps its room, so no
      chip moves when chosen. The default `acceptText` is plainer.
- **Open, for later prompts.**
  - **PP3.6's browser run:**
    - a real drop, and `dropEffect`;
    - Escape in the search field inside a dialog (whether a cancelled keydown stops the dialog's close request);
    - Safari's and Firefox's search input with the browser's own clear mark hidden;
    - `:has()` chip states and the check mark in forced colors;
    - focus rings on the list and its rows;
    - both modes as drawn.
  - **The search field copies `control.css`'s look** rather than sharing it, because `control.css` is written for
    `:host`. A change there must be made in both until a shared stylesheet is split out.
  - **The chip group's value type** is `readonly T[] | T | null` for both modes, so a form typed for the other mode
    compiles. The doc says to match it.
  - **Sortable table headings** (`aria-sort`) are not built. Add them when a real table needs them.
  - **The uploader's words are English.** As at PP3.3, the admin app's i18n decides how they are translated.
- **Verification.**
  - Tests: `ng test pantrypress-ui` (165 of 165, isolated, green on five runs in a row) and `npm test` (all three
    projects).
  - Lint and format: `npm run lint` and `npm run format:check`, both clean.
  - Builds: `ng build pantrypress-ui`, and `ng build pantrypress-admin` to a scratch path.
  - Not run: a browser, `aspire run`, a Playwright flow (there is still no screen; PP3.6's showcase is the first), or a
    screen reader.

### PP3.6 Showcase - done

```text
SCOPE: Add a showcase route that renders every primitive in every state and both modes.
CONSTRAINT: design-system.md.
BEHAVIOR: Plan, wait for approval, implement with an accessibility smoke test.
```

*PP3.6 delivery note (done 2026-10-29):*

- **What shipped.**
  - `/showcase` in `pantrypress-admin`, in the development build only.
    - `dev-routes.ts` is empty. The development configuration swaps in `dev-routes.development.ts` through
      `fileReplacements`, and that file lazy-loads `features/showcase/`.
    - A production build carries none of it: a search of its output finds no trace. So the apex's closed list of public
      paths never meets it, and PP3.8's `/dashboard` guard never stands in front of it.
    - `app.routes.ts` spreads in `DEV_ROUTES` first, so PPL.2's not-found route goes after them.
  - Every one of the library's 24 components has a section (`ppa-specimen`).
    - Its states are drawn twice, in a `data-mode="light"` panel and a `data-mode="dark"` one, each a named group.
    - Each panel has its own live state (`ShowcasePanel`). A list page, a search, or an upload "answers" after 600 ms,
      the showcase's one wait, so the working states show.
    - A page-mode control (Follow this device, Light, Dark) sets `data-mode` on `<html>`, and removes it on leaving.
      The page around the panels and the toasts follow it.
  - The page holds the app's one toast region until PP3.9's shell takes it.
  - Owner-approved choices:
    - the development-only route rather than a separate showcase app;
    - both modes side by side;
    - `@playwright/test` ^1.64.1 and `@axe-core/playwright` ^4.14.0 as new devDependencies, run in Chromium,
      Firefox, and WebKit.
  - `npm run e2e` runs `playwright.config.ts`. It serves its own development build on port 4310, so it never meets
    the Aspire-hosted dev server. `e2e/tsconfig.json` type-checks the runs (`npx tsc -p e2e`). Playwright's output
    folders are in `.prettierignore`.
  - `PANTRYPRESS-DESIGN-SYSTEM.md` has a "The showcase" bullet, and the "Accessibility" row of "How the rules are
    kept" now names this run.
- **Tests.**
  - `showcase.spec.ts` (Vitest, 5 tests):
    - every component `@pantrypress/ui` exports is drawn in both panels, so a primitive with no section fails;
    - one toast region, outside the panels;
    - the page mode is set on `<html>` and cleared on leaving;
    - each panel's state is its own;
    - axe in jsdom, with contrast off.
  - `e2e/showcase.e2e.ts`: 25 tests in each of three browsers, 75 runs, green on three runs in a row.
    - axe with the same WCAG 2.x A and AA tags as the library's specs, **color contrast on**. It runs over:
      - the whole page in each page mode, and following a device set to each;
      - every dialog (`md`, `sm`, alert, `lg`) and the drawer, open in each panel;
      - the toasts;
      - the list's busy, narrowed-empty, empty, and error states;
      - the uploader's refusals and a chosen file.
      Contrast was measured on 414 elements, none left undecided.
    - Modes as drawn (PP3.2): each panel's `--bg`, background, and `color-scheme` against `--L-bg` and `--D-bg`, under
      every page mode and device preference, with the page's own body.
    - The native dialog (PP3.4):
      - Tab and Shift+Tab stay inside, and a script cannot focus anything behind it;
      - Escape closes it, and focus goes back to the opener;
      - `::backdrop` is `--overlay`;
      - an alert starts on Keep it and ignores the backdrop;
      - a dismissible dialog closes on a backdrop press.
    - The keyboard:
      - the radios' arrow keys (PP3.3);
      - the focus ring as an offset outline in `--focus`, in each panel;
      - focus kept when the tip is dismissed and brought back.
  - These were shown failing on a deliberate break:
    - a low-contrast `--muted` in the dark panels (47 contrast violations);
    - a backdrop not drawn in `--overlay`;
    - a dark panel drawn light;
    - outlines removed;
    - a section taken out (the coverage spec named the toolbar in both modes).
- **Differs from the approved plan.**
  - **The dialog focus-return test opens its dialog from the keyboard.** WebKit never focuses a button on a click, so
    a dialog opened by mouse there has no opener, and focus falls to the page on closing. That is a library finding
    (open, below), not a showcase one.
  - **After `design-review`:**
    - The list's pager shows only while it has rows. Before, the empty and error states drew an enabled Next.
    - The list's empty state has its one next step. Narrowed, it is "No recipes match" with Show every recipe, which
      clears the search and filter. Otherwise it is "No recipes yet" with Write a recipe.
    - The dismissible tip is there at load, so it no longer announces; only its return does. Dismissing it moves focus
      to Show the tip again, and bringing it back moves focus to its Dismiss button.
    - States added:
      - a `lg` dialog;
      - a field with a hint and an error together;
      - a finished progress bar;
      - the max-of-zero bar, renamed for what it shows.
    - Copy:
      - the alert dialog now moves the post to the bin, as the toast's Undo implies;
      - the Diet chips list diets;
      - the time zone reads "Central Time (Chicago)".
    - Each panel is a group named "Button, light" and so on. The headings take `--display-weight` and
      `--display-track`. The e2e asserts one toast region on the page.
- **Open, for later prompts.**
  - **WebKit and mouse-opened dialogs (PP3.10 to decide).** `PpModalBase` takes its opener from `activeElement`, which a
    click in Safari never sets. A keyboard or screen-reader user gets focus back; a mouse user in Safari does not. A fix
    would record the pressed control from the event, as a library change with its own spec.
  - **Rules the smoke test does not run.** axe runs the WCAG tags only, so the best-practice `heading-order` and
    `landmark-unique` do not run.
    - The showcase repeats each landmark name once per panel by design.
    - The page-header specimens add `h1`s under `h2`s, and the shell's `<h1>PantryPress</h1>` stays until PPL.2
      rewrites it.
    - PP3.9's shell is where a page's real structure gets those rules.
  - **Still for a person or a later run:**
    - what screen readers say;
    - a real drop and `dropEffect`;
    - forced colors;
    - `:dir(rtl)`;
    - real Safari (WebKit on Windows is the engine only);
    - the tab list's overflow;
    - Escape in a search field inside a dialog;
    - the switch's `::before` and Safari's native select as drawn.
  - **PP3.9:** the toast region moves to the shell, and the showcase's own region goes then.
  - **No CI yet.** There is no workflow in the repository, so `npm run e2e` is run by hand. `e2e/` is type-checked
    and formatted but not under ESLint, which lints the three projects only.
- **Verification.**
  - Tests:
    - `npm test`: 165 library, 6 admin, 1 site;
    - `npm run e2e`: 75 of 75 in Chromium, Firefox, and WebKit, three runs in a row;
    - `npx tsc -p e2e`.
  - Lint and format: `npm run lint` and `npm run format:check`, both clean.
  - Builds:
    - `ng build pantrypress-ui`;
    - `ng build pantrypress-admin`, development and production, to scratch paths. The production output has no
      showcase code.
  - Not run: `aspire run` (the e2e serves its own build), or a screen reader.

### PP3.7 Runtime configuration and typed API base - done

```text
SCOPE: Add runtime configuration and a typed API base service in pantrypress-admin.
CONSTRAINT: frontend.md.
RESTRICTION: Components never inject HttpClient.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP3.7 delivery note (done 2026-10-29):*

- **What shipped.** `core/` in `pantrypress-admin`. There are no new dependencies and no screens.
  - `core/api/`:
    - `api-constants.ts`: `API_BASE` (`/api/v1`) and the antiforgery names. These are constants, not runtime values,
      because the app and the gateway share one origin (PP-D19).
    - `api-problem.ts`: `ApiProblem` and `ApiResult<T>`. A failure is a value. The client reads the problem document's
      `code`, `title`, `errors`, `traceId`, and `Retry-After`, and takes the status from the answer itself. It adds two
      codes of its own: `unreachable` when no answer came, and `unexpected-error` when an answer came that is not one
      of ours.
    - `api-path.ts`: `ApiPath`, `toApiPath`, and the `apiPath` template. Each spliced value is encoded as exactly one
      segment. A leading or doubled slash, a query, a fragment, and a dot segment in any spelling are refused.
    - `api-client.ts`: `ApiClient`, the one class that injects `HttpClient`.
      - It has `get`, `post`, `put`, `patch`, and `delete`, each answering a `Promise<ApiResult<T>>`.
      - It sends `Idempotency-Key` only when its caller gives one, checked as `ApiIdempotency.TryParseKey` reads it.
      - It sends a write again once, only after the gateway's own 400 `antiforgery-failed`.
    - `provide-api.ts`: `withFetch()` and `withXsrfConfiguration` over `__Host-pp-xsrf` and `X-PP-Xsrf`.
  - `core/config/`:
    - `RuntimeConfig`, a typed document with no fields yet. PPL.13 adds `publicSignUp`, defaulting to `false`.
      (Since PP3.8 the app already reads the field, closed by default; PPL.13 adds the server side.)
    - `readRuntimeConfig`, which reads known fields only and defaults the rest.
    - `RuntimeConfigService`, with `config` and `status` signals. It reads once, in the browser only, and never holds
      up the app's start (`provideRuntimeConfig`).
  - **The owner-approved choice (option A).** The configuration is read from `GET /api/v1/client-configuration`, and
    PPL.13 adds that ApiService route with its first field. Until then the read gets a 404 and the defaults stay.
  - **The admin `eslint.config.js`.** Outside `core/api/`, no file may import `@angular/common/http` or its subpaths.
    No admin file may use `fetch`, `XMLHttpRequest`, `EventSource`, or `WebSocket`, bare or through `window`,
    `globalThis`, or `self`, or `navigator.sendBeacon`. The PP-D07 themes boundary is kept in both blocks.
- **Tests.** The admin project has 35 specs, up from 6.
  - `api-client.spec.ts`:
    - paths, queries, and a 204;
    - no `X-PP-*` header but the write token, and no cookie header;
    - the JSON body;
    - idempotency keys, refused and accepted as the server parses them;
    - the token echoed on a write and not on a read;
    - the one retry with the fresh token, giving up after it, and no retry for a read, another 400, or another
      status;
    - reading a problem: field errors, `Retry-After`, the trace id, the status from the answer, a code with no title,
      and an empty `errors`;
    - an unreadable body and no answer;
    - path shapes, encoded dots included.
  - `runtime-config.service.spec.ts`: defaults then the read, a 404 and no answer, a body that is not an object, one
    read for many callers, and no read on the server.
  - Shown failing on a deliberate break:
    - the retry turned off (2 failures);
    - `withXsrfConfiguration` removed (2 failures);
    - a component importing `HttpClient` and `HttpTestingController` and calling `fetch` (3 lint errors);
    - `window.fetch`, `navigator.sendBeacon`, `new WebSocket`, and `globalThis.XMLHttpRequest` (4 lint errors);
    - a themes import inside and outside `core/api/` (both refused).
- **Differs from the approved plan.**
  - **After `design-review`:**
    - Dot segments are refused when escaped too (`%2e%2e`, `.%2e`, `%2e.`).
    - The lint net is wider: property access, `EventSource`, `WebSocket`, and `sendBeacon`.
    - The service's doc says screens draw from `config()` alone. `status` stays `loading` on the server, so a waiting
      state drawn from it would prerender and then shift.
  - **After `api-contract-checker`:**
    - The key check matches the server's: one pair of wrapping quotes comes off, and `"`, `\`, and `,` are refused.
    - A problem with a `code` but no `title` keeps its code and takes a plain title. A trace id is kept whenever the
      body has one.
    - An empty `errors` reads as none.
    - The no-`X-PP-*` claim names the write token as its one exception, and its spec sets the cookie.
  - **Docs reconciled (CLAUDE.md: documents that disagree are reconciled before the code).** PPL.15 said
    `/api/v1/plans` would be the only anonymous route outside the account routes. It now names both. PPL.13 has an
    "Owed by PP3.7" note: the route's seam, record, `Cache-Control`, its own per-address limit (never
    `account-anonymous`), its pins and contract test, and a CTA drawn from `config()` that hydrates eagerly. The
    decision log has the entry.
- **Open, for later prompts.**
  - **Until PPL.13, every browser start logs a 404.** The read reaches ApiService on every page load, the landing page
    included, and shows in the console and the API's logs. This is accepted rather than hidden behind a build flag.
  - **The retry relies on `antiforgery-failed` being the gateway's alone.** It is today: ApiService names it only in
    OpenAPI prose. No catalogue test pins that ApiService and the Domain never declare it (or `cross-origin-blocked`).
    PP3.10, or the next prompt that touches `ProblemCodeCatalogueTests`, should add one.
  - **Over plain HTTP the retry is wasted.** The gateway refuses without re-minting there, so the second try fails the
    same way. Nobody meets the admin app over plain HTTP (PP1.8).
  - **Hydration (PPL.2, PPL.13).** Once the apex prerenders, the read usually lands after the first hydration. A switch
    must not sit in a lazily hydrated block.
  - **No cancellation.** A call answers a promise and cannot be cancelled. An opted-in write runs to its end anyway
    (PP1.9). Add an `AbortSignal` option when a screen needs to drop stale reads, such as a search.
- **Verification.**
  - Tests: `npm test` (165 library, 35 admin, 1 site) and `npm run e2e` (75 of 75 in Chromium, Firefox, and WebKit).
  - Lint and format: `npm run lint` and `npm run format:check`, both clean.
  - Builds: `ng build pantrypress-admin`, development and production, to scratch paths. The production initial total
    is 59.35 kB compressed.
  - Not run: `aspire run`, or a read through the real gateway, which has no route to answer yet.

### PP3.8 BFF auth client and guards - done

```text
SCOPE: Add the BFF session client, route guards, and the sign-in, sign-up, and verify-email screens at
/sign-in, /sign-up, and /verify-email on the platform home, with a guard that sends an anonymous visitor at
/dashboard/… to /sign-in and a signed-in one from those screens to /dashboard.
CONSTRAINT: ACCT-001, ACCT-002; PP-D19 (ADR 0019); the route table PPL.2 writes; Template H.
RESTRICTION: Runs after PPL.1 to PPL.3. Sign-up honours the PPL.13 gate (BIZ-009). No screen on another host.
BEHAVIOR: Plan, wait for approval, implement.
```

**Delivery note (2026-10-29).**

- **What shipped.**
  - **Clients** (`core/session/`):
    - `SessionClient` covers the gateway's four session routes. It keeps the last answer in a signal, and forgets it on a
      401, on `sign-in-expired`, and on a sign-out the gateway accepted. A refused sign-out keeps the session and
      returns the problem.
    - `AccountClient` covers register, verify, resend, forgot, and reset.
  - **Guards.**
    - `signedInGuard` sits on `/dashboard`. Every address under it now matches there, an unknown one as a child
      not-found page, so the guard runs for all of them.
    - It sends a refusal to `/sign-in?next=…`, where `next` is kept only under `/dashboard`. It adds a reason: `signed-out`
      for `session-ended`, `busy` for a 429, and `unavailable` for anything else. It never sends anyone to `/` or
      `/pricing`, so an API that is down cannot loop with the gateway's 302.
    - `signedOutGuard` sits on sign-in and sign-up and sends a complete session to `/dashboard`. If the gateway cannot
      say, the screen is shown.
  - **Screens** (`features/auth/`):
    - `/sign-in`: two steps; the code step accepts a recovery code.
    - `/sign-up`: closed until the server's `publicSignUp` says otherwise. The route waits for that read.
    - `/verify-email`.
    - `/forgot-password` and `/reset-password`: added at the owner's word, since no prompt owned them and reset emails
      already link there.
  - **How the screens behave.**
    - The server's plain-language titles are shown as they are, and field errors sit on their fields.
    - A field refusal moves focus to the first invalid field.
    - The heading takes focus on each step.
    - An emailed link leaves the address bar as the page opens.
  - **The app's one toast region is now in `app.html`,** so every page has the polite announcer. The showcase's copy is
    gone.
- **Differs from the prompt.**
  - Reset-password and forgot-password screens are included (above).
  - `/verify-email` confirms first, signed in or not. Sending a signed-in visitor straight on would lose the link.
  - Sign-up stays closed in every environment, local runs included, until PPL.13 publishes the switch (owner's
    choice). Locally an account is made through the API (`POST /api/v1/account/register`), and its email is read in
    the mail catcher.
- **From review.**
  - **Two bugs found in testing.**
    - An unknown `/dashboard/…` address skipped the guard.
    - A link token's `+` was read as a space, because the router had already decoded the fragment and
      `URLSearchParams` decoded it again.
  - **From `api-contract-checker`.**
    - The gateway's 401 `second-factor-required`, which every account route returns to a browser part-way through a
      sign-in, offers "Finish signing in" or "Start again".
    - A reset retried after a lost answer, then refused as a used link, says the password may already be changed and
      leads with Sign in, as `PasswordController.Reset` documents.
    - Malformed links (the empty account id, a token over 1,024 characters, or a refusal keyed `accountId` or `token`)
      read as links that do not work.
  - **From `design-review`.**
    - A field-only refusal is now heard, because focus moves to the field.
    - Success notices are now spoken.
    - The copy no longer claims a link was sent when the server may have sent none.
    - "Use a different address".
    - `required` on every field.
    - The code instructions are the field's hint.
    - The card primitive and the library's ring width.
    - Ways on from every state.
    - Sign-up is not offered while closed.
  - **Caught by `check:admin-build`.** With the toast region in the shell, every prerendered page had a listener, and
    Angular 22's incremental hydration, on by default, inlined its event-dispatch script, which the gateway would have
    refused to serve. Hydration now runs with `withNoIncrementalHydration()`.
  - **The password hint.** "At least 12 characters" restates `PasswordRules.MinLength`. `PasswordHintTests` reads
    every hint and fails if the number drifts.
- **Open, for later prompts.**
  - **PP3.9.**
    - Draw no second toast region in the shell.
    - Sign-out uses `SessionClient.signOut()` and shows its refusal.
    - Draw something while a guard waits on `GET /session`; a slow first load is blank.
    - Decide the dashboard's own not-found page.
  - **PPL.13.**
    - Publish `publicSignUp`.
    - Give sign-up a degraded state for a switch that cannot be read. Today a 404 is the normal closed answer.
    - Consider publishing the password minimum rather than repeating it.
  - **PP3.10, the contract fixture.** Nothing ties the TypeScript client to the server's shapes beyond review: the session
    routes have no OpenAPI document, and the e2e stands in for `/api/v1`. Add a shared fixture, or one flow against the
    real gateway, before admin v1 leaves pre-release.
  - **Server copy (PP1 owners).** The `invalid-code` title speaks only of the authenticator app, though the field also
    takes recovery codes.
  - **Page titles follow the route, not the state.** For example, the tab says "Create your account" while the page
    says sign-up opens at launch.
- **Verification.**
  - `npm test`: the admin app's 182 tests, with the library's and the site's.
  - `npm run lint`, `npm run format:check`, and `npm run build` (with `check:admin-build`): all clean.
  - `npm run e2e`: every test, in Chromium, Firefox, and WebKit. That includes the auth flows, axe with contrast in
    both modes over each screen's states, focus after a refusal, and the spoken resend.
  - `dotnet test`: all pass, `PasswordHintTests` included.
  - `api-contract-checker` and `design-review`: their blockers and should-fixes are resolved above, and the rest are
    recorded under "Open".

### PP3.9 Admin shell and site switcher - done

```text
SCOPE: Add the admin shell (navigation, header, account menu) under /dashboard and a site switcher that sets the
route's site (PP-D19), and the /dashboard/join screen an invitation's email links to: it reads the token from the
fragment, keeps it through sign-in or sign-up, and accepts it (PP2.11; path fixed at PP2.14).
CONSTRAINT: SITE-010; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

**Delivery note (2026-10-29).**

- **What shipped.**
  - **`pp-dropdown` and `pp-dropdown-item`** (`@pantrypress/ui`). A disclosure: a button with `aria-expanded` and
    `aria-controls`, over a `hidden` panel of ordinary links and buttons.
    - `prefix` and `label` are shown and form the button's name. `caption` describes the button.
    - Escape closes it and returns focus, from anywhere while it is open. So do choosing an item, a press outside, and
      Tab leaving it.
    - It has its own spec, a server render, a showcase section, and a row in the design system doc.
  - **The shell** (`features/dashboard/`):
    - a skip link, then a header with the product name, the site switcher, and the account menu;
    - the navigation, which lists only screens that exist (`site-sections.ts`);
    - the one `<main>`.
    - After each move inside the dashboard, focus goes to the new screen's `h1`. While a site loads, focus waits on
      `<main>`.
    - Nothing in it is fixed or sticky, so no scroll padding is owed (the PP3.6 note).
  - **Sites by route.**
    - A site's screens live under `/dashboard/sites/{siteSlug}/…`.
    - `DashboardSites` hands the slug to the API. 404 is one answer, "We couldn't find that site", for no such site
      and no membership alike.
    - The switcher links to each site and keeps the section the reader is in.
    - `/dashboard` lists "Your sites" a page at a time, by cursor.
    - `SiteHome` shows the site's name, address, role, and status until PP10.2 takes it over.
  - **The account menu** shows who is signed in. It signs out with `SessionClient.signOut()` and then loads `/` as a new
    document. A refusal is shown as a toast.
  - **Joining** (`/dashboard/join`).
    - `keepInvitationLink`, on the parent of the dashboard route, keeps the token in `PendingInvitation` (local
      storage) before `signedInGuard` can send the visitor to sign in.
    - The screen takes the token out of the address bar and accepts it as it opens. Each answer has its own state, and
      only refusals that can never work forget the link.
    - The sign-in screen says to use the invited address. "Your sites" offers a waiting invitation.
  - **Waiting.** `app.html` shows a progress bar while the router waits (a PP3.8 open item).
    - It is drawn only after the first render in the browser, so prerendered pages hydrate unchanged.
    - It fades in after 400 ms, in CSS, and sits in the page's flow.
  - **The dashboard's own not-found page**, inside the shell (a PP3.8 open item).
- **Found and fixed on the way.**
  - **A sign-in's `next` carried the fragment.** An invitation opened while signed out put its token in
    `/sign-in?next=…%23token%3D…`, where a reload would send it to the gateway. `signInFor` now drops fragments; the
    route spec failed before the fix.
- **From review.**
  - **`api-contract-checker`.**
    - **Blocker:** ApiService stores a 403 against its idempotency key, so "Try again" after confirming the address
      would have replayed the refusal for a day. After `email-not-verified`, `invitation-other-address`, or
      `idempotency-key-reused`, the link now takes a new key.
    - Only `invitation-invalid` and `validation-failed` forget the link. A gateway 400 keeps it.
    - The list retries the page that was asked for, and a refused cursor goes back to page 1.
    - The sites list is refreshed only after the move to the joined site.
  - **`design-review`.**
    - Focus is restored after Try again on a site.
    - A repeated refusal is spoken, and so is "Signing you out…".
    - The dropdown's caption describes its button.
    - The waiting bar is no longer fixed.
    - The empty state is honest that starting a site is coming.
    - Each button shows its own busy state.
    - Refused sites get their own tab titles.
    - The design system doc's scroll-padding line is corrected.
  - **Found in browsers.**
    - At 320 px a long site name widened the page. The switcher now shrinks with an ellipsis.
    - In WebKit a pressed button takes no focus, so Escape never reached the dropdown. It now listens on the document
      while open.
    - Each fix has a test.
- **Differs from the prompt.** "Keeps it through sign-in or sign-up": sign-up stays closed until PPL.13, so the
  sign-up path is covered by local storage and the "Your sites" offer, not by a flow test.
- **Open, for later prompts.**
  - **The library ships as one module.** Every primitive the dashboard uses (`pp-dropdown`, `pp-list`) lands in the
    landing page's first load. The admin initial total went from 91.67 kB to 97.34 kB compressed. PPL's budget work, or
    PP3.10, should split the entry point or lazy-load the shell's primitives.
  - **Local test accounts (PP3.9a).** There is no seeded account yet, so trying the dashboard locally means registering
    through the API and confirming in Mailpit. PP3.9a seeds two confirmed accounts and two sites, in Development only.
  - **No create-site screen.** No prompt owns one, though PP2.10's API exists. The empty state says it is coming.
  - **`/dashboard/account/security` is still unbuilt.** Security emails link there and meet the dashboard's not-found
    page.
  - **A waiting invitation outlives a session that ends on its own.** The next person to sign in on that browser is
    offered it. It names no site, and the API refuses it to another address. Clearing it at the guard would erase it
    exactly when a signed-out invitee arrives.
  - **`idempotency-key-in-use` and 429 are not retried after `Retry-After`.** The server's words say to wait, and Try
    again is offered.
  - **Plain explanations of non-live statuses** (Suspended, Read only, Offline) belong with PP14 (billing.md). Today
    `SiteHome` shows a pill.
  - **Two one-off e2e timing misses under full-suite load.** These were the PP3.8 two-step focus test and one WebKit axe
    test. Both passed on repeat, and the final run was clean.
- **Verification.**
  - Tests: `npm test`, with 176 library, 259 admin, and 1 site test. `npm run e2e`: 180 of 180 in Chromium, Firefox,
    and WebKit.
  - Lint and format: `npm run lint` and `npm run format:check`, both clean.
  - Build: `npm run build`, with `check:admin-build`: 7 documents, no inline script.
  - Not run: `aspire run`, and a flow against the real gateway (PP3.10's contract fixture).

### PP3.9a Local development seed accounts and sites - done

Owner request after PP3.9: sign-up stays closed until PPL.13, so trying the dashboard locally meant registering through
the browser console, confirming in Mailpit, and creating sites by hand. This seeds that starting point, in local
Development only.

```text
SCOPE: Add a development seed that the migration job runs after migrations and the PlatformAdmin list
(PP1.11, PP1.12):
- two accounts with confirmed email addresses, an owner and a second one for trying invitations, which belongs to
  no site;
- two sites the owner owns, created through ISitesFacade exactly as PP2.10 creates them (site, Owner membership,
  canonical subdomain).
Both passwords come from one secret AppHost parameter.
CONSTRAINT: CLAUDE.md; backend.md, tenancy.md, auth.md, aspire.md; Template A; add-aspire-resource for the parameter.
Follow the PlatformAdminReconciler precedent: operator code in Modules/Platform/ behind a contract, run once by the
migration job, throwing to fail the job.
RESTRICTION: Development only, three ways:
- the AppHost declares the parameter only when the environment is Development, like the developer tools, so it is
  never in the manifest or the IaC;
- the seed does nothing unless the host environment is Development;
- a host outside Development that finds seed configuration refuses to start.
Tests pin all three.
Never a password, a token, or an address in code, appsettings, logs, or telemetry. The password comes from the
AppHost's user-secrets (DevSeed:Password). With no password set, the seed logs one line saying how to set it and
does nothing.
Idempotent: a second run changes nothing. An existing account keeps its password and state, and a slug already held
is left alone.
Confirming an address goes through the Accounts module's own contract (a new facade operation, development-only by
the same guard), never by writing Identity tables. No email is sent and no outbox message is staged.
Each site is created in its own DI scope, because one scope may enter only one site (tenancy.md rule 2). No
IgnoreQueryFilters, no raw SQL, no new site-id path.
Audit entries as the facades record them, with an actor that says it was the development seed. No new route, no UI,
no change to sign-up, and no change to what production runs.
DECIDE defaults (say so):
- addresses owner@pantrypress.test and editor@pantrypress.test, or another the address validators and the
  disposable-email check accept;
- slugs apple-pie and plum-tart, so the sites answer at {slug}.localhost;
- both accounts share the one password.
UTILIZATION: add-aspire-resource; architecture-reviewer and site-isolation-auditor after.
BEHAVIOR: Inspect PlatformAdminReconciler, MigrationWorker, the AppHost's platform-admins parameter, and
ISitesFacade.CreateAsync. Show the contract, the files, the three Development guards, and the test plan. Wait for
approval.
Then implement, with tests for:
- the first run creating everything;
- the second run changing nothing;
- no password meaning nothing happens;
- outside Development refusing to start;
- no secret in the logs;
- the tenant root unchanged for the other seeded site (TwoSiteChecks.AssertTenantRootUnchangedAsync).
Update CLAUDE.md's Usage and aspire.md with how to set DevSeed:Password and which accounts and sites to expect, run the
reviewers, and report.
```

- **What shipped.**
  - **The seed** (`Modules/Platform/`, the `PlatformAdminReconciler` precedent): `IDevelopmentSeeder` in `Contracts/`,
    run by `MigrationWorker` after the PlatformAdmin list. `DevelopmentSeedData` in `Business/` holds the fixed values;
    the facade orchestrates and throws only on what it cannot explain.
  - **The accounts** come from a new Accounts contract, `IDevelopmentAccounts.EnsureAsync`, which creates through the
    same store and unit of work as sign-up and confirms the address in the same save. No email, no outbox message, no
    link token. Audited `account.development-seeded` with a new actor kind, `development-seed`, which needs no migration
    (`ActorKind` is a plain code column).
  - **The sites** go through `ISitesFacade.CreateAsync` unchanged, each in its own DI scope (tenancy.md rule 2), so the
    site, its Owner membership, and its canonical subdomain are written exactly as PP2.10 writes them - `site.created`
    audited with the owner as its actor, like every other site creation.
  - **Three Development guards.** The AppHost declares `dev-seed-password` inside its local-Development branch, so it is
    in no manifest; outside Development the job binds `DisabledDevelopmentSeeder` and none of what seeding needs; and the
    job refuses to start if it finds `DevSeed` configuration outside Development.
  - **Idempotent.** A second run creates nothing. An existing account keeps its password and state, and a slug already
    held is left alone.
- **DECIDE defaults taken.** `owner@pantrypress.test` and `editor@pantrypress.test` (both accepted by sign-up's own
  validator and the disposable-domain check, pinned by a test); slugs `apple-pie` and `plum-tart`; one password for both.
- **Delivery notes.**
  - **The addresses are constants in `Business/`.** The prompt said no address in code. `.test` resolves nowhere
    (RFC 2606), so neither can be a person's mailbox; no real address is in code, settings, logs, or telemetry, and a
    test proves the password and both addresses appear in no log line, exception, or structured state. Moving them to
    `DevSeed:OwnerEmail`/`DevSeed:EditorEmail` is a one-line change if the owner prefers it.
  - **"A host outside Development refuses to start" is the migration job.** It is the only host the setting is given to
    and the only one that binds it. Making every host refuse would mean a string check in `ServiceDefaults`, which has no
    Domain reference; the guard was left where it can matter, and `aspire.md` says so in those words.
  - **The seed's sites are audited as the owner's doing**, not the seed's, because they are created through the
    unchanged production facade. Giving that facade an actor of its own would change a production path for a
    development one.
  - **`CLAUDE.md` and `.claude/rules/aspire.md` were edited** (the Usage block and an aspire bullet), as the prompt asked.
  - **`AddAccountsIdentity` is now idempotent.** The job calls both `AddAccountRoles` and the seed's registration, and
    both start there; a second call returns the builder rather than registering Identity twice.
  - **`EphemeralAppHost` now decides the seed password** (empty unless a test asks), so an integration test's database
    never depends on the developer's own user-secrets.
  - **Two pre-existing tests were made independent of the test process.** Both `IdentityModelTests` cases that ask EF
    Core for their own internal services (`Context_refuses_a_host_that_did_not_pin_the_identity_schema`,
    `Host_identity_settings_cannot_change_the_pinned_schema`) now ignore EF's `ManyServiceProvidersCreatedWarning`. EF
    counts those providers across the whole process, and past twenty it raises the warning as an error - which replaced
    the refusal under test once this change added test hosts. The count says nothing about the schema pin.
  - **The job's end-to-end seed check went into `MigrationServiceTests`**, not a class of its own. A class of its own
    started a third live AppHost beside that test's and the shared fixture's, and the resource contention failed about
    twenty unrelated integration tests - the very thing `MigratedDatabase`'s own comment warns about. The existing
    migration-run test now seeds and asserts the accounts and hosts, at no extra cost.
- **From review.**
  - **`site-isolation-auditor`:** no blockers. Fixed: `CreateAsync` can also answer `email-not-verified` - an existing
    unconfirmed owner at its site limit - which would have thrown and failed the whole migration job, leaving a local
    run unstarted. It is now an expected, logged outcome, with a unit test. Also strengthened: the tenant-root check now
    wraps the run that writes, with two look-alike harness sites beside the seed's.
  - **`architecture-reviewer`:** no blockers. Fixed: the third guard's wording in five places (above); a declared
    file list in `DomainBoundaryTests` for the three Domain files that may make a DI scope, since a scope of its own is a
    site context of its own; `DevelopmentSeedData.Sites` renamed `SiteRequests`, because a member access after `Sites`
    reads as a module-edge violation to the source scan; and `NotConfigured` now documents that a refused password lands
    there too.
- **Known limitations.**
  - **The job does not wait for Redis** (aspire.md: the cache is never waited for), so a site created while the local
    cache is down leaves its host-map entry unrefreshed for up to ten minutes. The refresh logs when it skips. Waiting
    would let an unhealthy local Redis block migrations, which is worse.
  - **No test drives a seeded host through the public pipeline.** The seed calls the same facade PP2.12 and
    `SiteHostTests` already cover over the two-site harness; the coverage is inherited, not its own.
  - **A deployed job told `DOTNET_ENVIRONMENT=Development`** would want the local zone and the cache and refuse to start.
    The IaC sets `Production` or `Staging` only; the dependency is now said out loud in the registration's comment.
- **Verification.**
  - `dotnet build PantryPress.slnx`: clean, no warnings. `dotnet format PantryPress.slnx --verify-no-changes`: clean.
  - `dotnet test PantryPress.slnx`: 2009 passed, 2 failed, 2011 total.
  - Both failures are in `MigrationWorkerTests` (`Transient_errors_are_retried_then_fail_when_retries_run_out`,
    `Stopping_mid_run_exits_with_failure_and_logs_a_cancellation_not_an_error`) and reproduce on a pristine `HEAD`
    worktree with nothing else running, so they are pre-existing and untouched by this change. Both drive the fake SQL
    endpoint (`ResettingSqlEndpoint`) rather than any seed code.
  - New tests: `DevelopmentSeedTests` (the first run, the second run, no password, no secret or address in any log, the
    tenant root of two look-alike sites unchanged across the run that writes), `DevelopmentSeederTests` (each answer the
    seed can get, and which ones fail the job), `DevelopmentSeedGuardTests` (the two host-side guards, that configuration
    cannot turn the seed on, and that both addresses pass sign-up's validator), `DevelopmentSeedWiringTests` (the
    parameter is secret, reaches the job alone, and is absent from a publish), and the seeded accounts and hosts in
    `MigrationServiceTests`' real job run.
  - Not run: `aspire run` by hand. `MigrationServiceTests` runs the real job through the test AppHost instead.
  - The suite is sensitive to how many live AppHosts run at once; a run alongside other container work failed unrelated
    integration tests, and each of those passed on its own.

### PP3.10 Front-end foundation audit

```text
SCOPE: Audit PP3 for design-system compliance and accessibility. Report only.
CONSTRAINT: Template L.
UTILIZATION: design-review.
BEHAVIOR: Return findings and checkpoint evidence.
```

*PP3.10 delivery note (2026-10-29):* the audit (Template L; `design-review` twice, once over `@pantrypress/ui` with its
showcase and once over `pantrypress-admin`) found no blocker: 4 high, 8 medium, and about a dozen low findings, and it
answers the three questions PP3 left to this prompt. Nothing was fixed and no file changed - Template L holds the fix
for the owner's approval - so the heading stays unmarked. Every finding carries a file and line, a test, or a run.

- **Blockers.** None. PP3 holds no site-owned, public, or reader data. No literal color, no `outline: none` on a
  control, no `any`, no per-element styling hatch (`[style]`, `ngClass`, `::ng-deep`, `::part`), and
  `ChangeDetectionStrategy.OnPush` on every component in scope.
- **High.**
  - **A dialog or drawer opened with the mouse in WebKit never gives focus back.** `PpModalBase` takes its opener from
    `document.activeElement` and keeps `null` when that is the body (`modal-base.ts:53`), so `returnFocus` restores
    nothing (`:108`) and focus lands on `<body>`. Safari focuses no clicked button. Against the design system's own
    "back to the opener on closing" (`PANTRYPRESS-DESIGN-SYSTEM.md:161`) and WCAG 2.4.3; the browser test opens from the
    keyboard on purpose to step around it (`showcase.e2e.ts:219`). PP3.6 left the decision here; see below.
  - **The router's waiting bar is a status message nothing announces, and no test covers it.** `app.html:1` draws
    `<pp-progress label="Loading" />`, and `pp-progress` renders a label and `<progress>` with no `role="status"`,
    `aria-live`, or `aria-busy` (`progress.ts:18`), so a screen reader says nothing while `signedInGuard` waits on
    `GET /session`. WCAG 4.1.3 (AA) and the document's "async results speak through a polite live region" (:237);
    `pp-list` marks its own loading state, so the library already knows how. No spec names the bar - `app.spec.ts:14`
    checks the outlet and the toast region only. Related: `waiting()` needs `drawn()`, set in `afterNextRender`
    (`app.ts:40`), so the bar probably cannot appear during the first navigation, which is the case PP3.8 logged and
    PP3.9's note claims to have closed.
  - **`npm run e2e` does not pass on the engines PP3.6 and PP3.9 recorded.** Run on 2026-10-29: Chromium 60 of 60;
    WebKit 58 of 60, failing the same two every time; Firefox none at all. WebKit fails `the focus ring is an offset
    outline in --focus`, light and dark, at `showcase.e2e.ts:309`: the test focuses Publish and presses Tab expecting
    Save draft, and macOS WebKit tabs to no button unless full keyboard access is on. The test stops there, so the ring
    assertions themselves never run in that engine. Firefox fails `browserType.launch` for every test with "Could not
    find profile folder", and survives `npx playwright install --force firefox` (Playwright 1.64.1, firefox-1555,
    macOS 27.2): the machine, not the product, but the suite is the only cross-browser and drawn-contrast evidence PP3
    has. The fix is to skip the tab-order half on WebKit with a comment naming the macOS preference while still
    asserting the ring, and to pin the browser builds so the gate repeats.
  - **The dashboard's primitives ship on every landing-page load.** `PpDropdown`, `PpDropdownItem`, and `PpList` are
    compiled into the initial `main-*.js` though only lazy dashboard routes import them (`site-switcher.ts`,
    `account-menu.ts`, `dashboard-home.ts`): three lazy chunks share them, so they are hoisted to the common parent,
    and both `index.html` and `pricing/index.html` load it. Angular reports 97.34 kB initial transfer; `gzip -9` over
    the four initial files measures 107.5 kB, so whether the page sits inside the platform's 100 kB yardstick depends on
    the content encoding. No requirement caps the apex today - RND-007 is written for site pages and PPL-010 budgets
    Lighthouse metrics - which is the point: nothing measures the one page every visitor loads. PP3.9 left this here or
    to PPL.
- **Medium.**
  - **The showcase has three `h1`s, two of them under an `h2`.** `showcase.html:2` is the page's, and `:270` draws
    `pp-page-header` again inside each panel of a `<section><h2>` (`specimen.ts:37`). Against frontend.md's one `h1` a
    page, and invisible to both axe runs, which carry the WCAG tags only (`showcase.e2e.ts:11`). PP3.6 disclosed it, so
    a decision is owed: a `level` input on `PpPageHeader`, as `PpEmptyState` already has, used `[level]="3"` in the
    showcase alone, or `heading-order` with a named exception.
  - **The "no literal color" guard does not read inline `styles:`.** `tokens.spec.ts:253` applies `namesAColor` only to
    a `.css` file. Hex and `rgb()` are caught everywhere, but `color: teal` in a component's inline styles is not, and
    seven primitives carry inline styles (`status-pill.ts:13`, `page-header.ts:19`, `empty-state.ts:27`, `tabs.ts:98`,
    `toolbar.ts:31`, `status/tone.ts:48,69`). The rule holds by hand, not by test.
  - **`server.spec.ts` does not render every primitive, though the document says it does.**
    `PANTRYPRESS-DESIGN-SYSTEM.md:200` claims every one is rendered twice; `server.spec.ts:33` omits `PpIconButton`,
    `PpSelect`, and `PpTextarea` - the controls PPL.6's prerendered pages will use. Fix the spec or narrow the claim.
  - **Five shipped admin states have no accessibility run.** The dashboard's own not-found page, the "No sites yet"
    empty state (`dashboard-home.ts:67`), the list's error state, `site-area`'s failed state, and the apex 404 appear in
    no axe loop (`dashboard.e2e.ts:260`); the jsdom run turns `color-contrast` off and covers one route
    (`dashboard.spec.ts:217`). Auth is thorough beside them.
  - **Signing out is silent to a sighted person.** The menu closes, so the pressed button is gone, and the only
    feedback is `toaster.announce('Signing you out…')`, which draws nothing; `busy()` is never bound in the template
    (`account-menu.ts:28`). Against PP3.9's own "each button shows its own busy state". Either `toaster.show`, which
    announces as well, or keep the panel open and bind `[busy]`.
  - **The catalogue test PP3.7 left here is still missing.** `api-client.ts` re-sends a write once on
    `antiforgery-failed`, which rests on that code being the gateway's alone. It is declared in
    `GatewayAntiforgery.cs:36` and in OpenAPI prose (`ApiOpenApi.cs:232`); `ProblemCodeCatalogueTests` has four facts,
    none of them this one. A future ApiService or Domain code of that name would turn into a silent duplicate `POST`.
  - **No CI exists, so every gate is run by hand.** There is no `.github/` in the repository; `ng lint` covers the three
    projects, so `e2e/` and `scripts/` are unlinted (PP3.6's open item, still true); and `npm run budget` is in
    CLAUDE.md's Usage block but is no script in `src/web/package.json` (PP7.2 owns it). RND-007's "CI fails on a breach"
    has nothing to fail.
  - **One-off surfaces where `pp-card` exists.** `dashboard-home.css:18` and `app.css:1` each rebuild the card's border,
    radius, and surface with a padding of their own. A padding input on `PpCard`, or the card around those two, keeps
    one definition.
- **Low.**
  - The library: three `pp-list` booleans skip `booleanAttribute` (`list.ts:129,141,142`); two durations sit outside the
    `--dur-*` family (`button.css:101`, `progress.css:53`, both correctly instant under reduced motion); a one-off
    `36rem` where `var(--measure)` is the token (`empty-state.ts:48`); `pp-search-field` has no invalid state, and its
    copied styles have already lost `[aria-invalid]`, `::placeholder`, and `[readonly]` from `control.css`; `pp-field`'s
    `for` can point at nothing with no development-mode check (`field.ts:23`); the checkbox and the switch still have no
    `error` or `required`, which PP3.3 raised for a consent box that never shipped; `toast-region.ts:62` builds a
    selector from an `aria-label` without `CSS.escape`.
  - The admin app: a 3 px focus ring in `auth-form.css:37` where everything else uses 2 px; `.main:focus { outline:
    none }` with no replacement (`dashboard-shell.css:119`); the apex 404 is unstyled and token-free
    (`not-found.ts:10`); the waiting bar and the toast region sit outside any landmark; `verify-email.ts:132` moves
    focus only when the state changes, so the same refusal twice says nothing, where `join-site.ts:186` speaks; and
    `tabIndex = -1` is set by hand in two places, which wants one helper.
- **The three questions PP3 left to this prompt.**
  - **WebKit and mouse-opened dialogs (PP3.6):** fix it. It is a focus-order failure for most Safari readers, and the
    change is a capture listener and a spec in the library.
  - **The contract fixture (PP3.8):** add the catalogue assertion now, which closes the one unsafe assumption, and keep
    the shared fixture or the flow against the real gateway for the prompt that takes admin v1 out of pre-release.
  - **The library as one module (PP3.9):** split it. Nothing else in PP3 sits on a page every visitor loads, and the
    leak grows with each primitive the shell adopts.
- **Traceability.**
  - **PP3.1** (PP-D07): the document, with both entry-point names pinned by `public-api.spec.ts:5`. Pass, less the claim
    under Medium.
  - **PP3.2:** `tokens.css` and `tokens.spec.ts`' 20 facts - contrast measured in both modes, every role switched in all
    three mode blocks, literal colors refused across the library and the admin app. Pass, less the inline-styles gap.
  - **PP3.3 to PP3.5:** 176 library tests, axe per primitive in jsdom, the field and control wiring at
    `control.ts:30`, 40 and 32 px targets, and a drop that is always the extra path. Pass, with the low findings.
  - **PP3.6:** `showcase.spec.ts:32` fails on any export the showcase does not exhibit, but `npm run e2e` is red.
    Conditional.
  - **PP3.7** (frontend.md): `HttpClient` only in `core/api`, by lint; `refuse-on-server.ts:11`. Pass, less the
    catalogue test.
  - **PP3.8** (ACCT-001, ACCT-002, PP-D19): `app.routes.spec.ts:228` for the prerender split, no token in the browser,
    axe over every auth screen in both modes. Pass, less the waiting bar.
  - **PP3.9** (SITE-010, PP-D19): `dashboard.spec.ts:234` (one `main`, one `h1`, focus to the heading),
    `dashboard.e2e.ts:187` (the skip link), `:214` (an invitation's token in no address), `:239` (320 px). Pass, with
    the four findings above.
  - **THM-003 for the admin side:** contrast is measured in jsdom and drawn in Chromium alone. Partial.
- **Not verified.** Firefox at all, and WebKit's focus ring in either mode (the test stops first). Forced colors: no
  `forced-colors` block exists anywhere and nothing tests it, and a disabled switch is believed to look enabled there.
  Native widget internals as drawn (the unchecked checkbox and radio, Safari's own `<select>`). `:dir(rtl)` as drawn,
  since `shared/keys.ts` reads the `dir` attribute rather than CSS `direction`. WCAG 2.4.11 against the fixed toast
  region. 200% zoom, and reflow above 320 px. What a screen reader says for toasts, notices, speech inside a dialog, and
  the parked `main` focus. Escape in a search field inside a dialog. Whether the waiting bar is drawn during the first
  navigation, which needs a throttled browser run. A flow through the real gateway, and `aspire run`.
- **Verification.** `npm run lint` and `npm run format:check`: clean. `npm test`: 436 pass (176 library, 259 admin, 1
  site). `npm run build` with `check:admin-build`: clean, 6 prerendered routes, no inline script, admin initial total
  97.34 kB. `npm run e2e`: Chromium 60 of 60, WebKit 58 of 60, Firefox 0 (see High). Playwright's Firefox and WebKit
  builds were installed into the user's own cache to try that run; the repository tree is unchanged.

## PP4 — Recipes and calculations

### PP4.1 Reference vocabulary - done

```text
SCOPE: Add platform reference data for units (with aliases and systems), courses, cuisines, diets, and
allergens, plus a seed set.
CONSTRAINT: PP-D06; recipes.md.
RESTRICTION: Reference data has no SiteId and is read-only to bloggers.
BEHAVIOR: Plan, wait for approval, implement with seed tests.
```

*PP4.1 delivery note (done 2026-10-30):*

- **What shipped.**
  - `Modules/Recipes/`, opened early for the vocabulary (PP4.3 adds the recipe to it). Platform reference data (PP-D06,
    ADR 0006): no `SiteId`, no filter, not `ISiteOwned`. Versioned lists in `Business/` are the one source, as
    `ReservedSlugs` is:
    - `Units` - 30 units, each with a `UnitSystem` (US customary, metric, neutral) and a `UnitDimension` (volume,
      weight, temperature, count), singular, plural, and abbreviation - and its 153 spellings (`Units.Aliases`). A
      case-insensitive alias is stored lower-case; `T` (tablespoon) and `t` (teaspoon) are the one case-sensitive
      pair. No bare `C` or `F` temperature.
    - `Courses` (12), `Cuisines` (25), `Diets` (15, each with its schema.org `RestrictedDiet` member where one exists),
      and `Allergens` (15: the US FDA's nine and the EU's fourteen together).
  - Six tables from migration `RecipeVocabulary` (Template K reviewed by `architecture-reviewer`: additive, new tables
    only, no backfill, `Restrict` only). Each code is `varchar(40)` under a binary collation with the kebab-case shape
    checked. Also checked: the enums, an alias's case and trimming, its unit (foreign key), and the schema.org member
    (binary, so `vegandiet` is refused). Names are unique.
  - `IReferenceData` in `Managers/Persistence`, with `ReferenceDataGuard`. The context refuses a save that adds,
    changes, or removes a reference row, and a bulk update or delete of one, so the vocabulary is read-only to the app
    and to every blogger. `ReservedSlug` is opted in too (owner-approved).
- **Owner-approved choices.**
  - The module is created here.
  - No database triggers for read-only: seeds arrive as migration inserts. Raw SQL inside the owning module can still
    write the tables. That gap is accepted: nothing outside the module may name them (`DomainBoundaryTests`).
  - Conversion factors and densities are PP4.8's.
  - No imperial or length units, and names are English only.
- **What differs from the plan.**
  - EF Core compares string keys without regard to case, so the alias key has an ordinal comparer: otherwise `T` and
    `t` are one seed row.
  - `AddRecipes()` exists empty because every module owes its registration at its root; no host calls it yet.
  - `ReservedSlugSchemaTests` now reserves through a plain insert, the way a migration does, since the context refuses
    the write.
  - From review: a spelling added to an existing unit later goes in `Units.AddedAliases` with its own version.
- **Tests.**
  - Lists: code shape, uniqueness, versions, the alias collision rule, spellings, the enums' stored numbers, the
    schema.org members written out, the allergen union, and every code version 1 seeded kept (append-only).
  - Model: zone, keys, collations, constraints, and each seed equal to its list. Every seeded table is reference data.
  - Migrated database: rows equal the lists, and each check refuses its bad row.
  - Guard: refuses add, change, remove, and bulk writes, sync and async, for every type, and lets an unchanged tracked
    row and other types' bulk writes by.
  - Boundary scan, including bare `DELETE` and `MERGE` and `Find<`/`Entry<`.
  - Two-site test: not owed, since nothing here is site-owned, public, or reader data.
- **Hand-offs.**
  - PP4.3 holds codes by foreign key and gives a recipe no navigation to a vocabulary type, which the guard would
    refuse once tracked as changed. Its rollback plan notes that this migration's `Down()` fails once recipe tables
    point here.
  - PP4.5 owns what the parser forgives beyond the exact spellings.
  - PP4.8 stores any factor or density as an exact rational.
  - Import (WordPress) needs a mapping and a fallback for a course or cuisine the lists lack.
  - The tenant-root scan has the same bare `DELETE`/`MERGE` gap the vocabulary scan closed; it is left for the next
    tenancy change.
- **Not verified or left.**
  - The trimmed check sees spaces only, the one blank SQL Server equality ignores. The .NET list test refuses any
    whitespace.
  - `dotnet format` reports three whitespace findings in `IdentityModelTests.cs` lines this prompt did not touch;
    HEAD has the same three.
  - `aspire run` was not restarted: the user's own run is up, and its migration job will apply `RecipeVocabulary`
    when it next runs.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet test PantryPress.slnx`: 2,167 passed, 0 failed (unit, integration, two-site).
  - Reviewers: `architecture-reviewer` (no blockers, no majors) and `test-gap-analyzer` (four majors, all fixed above).

### PP4.2 Quantity value objects - done

```text
SCOPE: Add Quantity (exact rationals, fractions, ranges, "to taste") and display formatting.
CONSTRAINT: RCP-002, RCP-004; recipes.md.
RESTRICTION: No floating-point arithmetic for quantities.
BEHAVIOR: Plan, wait for approval, implement with property-based tests.
```

*PP4.2 delivery note (done 2026-10-30):*

- **What shipped.** Pure code in `Modules/Recipes/Business/`, no migration, endpoint, or UI.
  - `Rational`: an exact fraction, always in lowest terms with a positive denominator, so equality, hashing, and storage
    agree; `default` is 0/1. Arithmetic is worked in 128 bits, reduced, and checked back into 64, so it throws
    `OverflowException` only when the answer's lowest terms cannot fit - never wraps or rounds. No conversion to or from
    any floating-point type.
  - `Quantity`: an `Amount` above zero, a `Range` with 0 < low < high, or `ToTaste` (no amount, `HasAmount` false).
    `MultiplyBy` is exact and leaves `ToTaste` as it is. `Low` and `High` are nullable, set by kind, which PP4.3 maps to
    columns.
  - `QuantityText`: exact display text, no rounding, no culture read, for every value a `Rational` holds (the most
    negative included). Fraction style is a mixed number with one-character halves, thirds, quarters, and eighths (`1½`)
    and ASCII for any other remainder (`1 5/16`); decimal style is used only where the decimal ends within three places
    and falls back to a fraction otherwise, a range only when both ends can be; ranges use an en dash (`2–3`).
  - `QuantityKind` and `QuantityStyle`, stored numbers pinned, in `Contracts/`.
  - CsCheck 4.9.1, test-only, for the property tests.
- **Owner-approved choices.** Business, not Contracts, for the value types; formatting never rounds (PP4.7 snaps);
  glyphs only for the denominators 2, 3, 4, 8; `.` as the decimal point whatever the site's locale; no storage caps here.
- **What differs from the plan.**
  - From `architecture-reviewer`: the two enums moved to `Contracts/`, where every stored enum in the repo lives, so
    PP4.6's response record can name them. `IsScalable` became `HasAmount`, because whether a line scales (one egg at
    half) is PP4.7's question. `to taste` is documented as the structured line's label, never reader copy.
  - From `test-gap-analyzer`: decimal formatting overflowed above about 9.2e15 and `long.MinValue` could not be negated.
    Formatting now works on the magnitude in 128 bits and scales only the remainder. The floating-point scan now reads
    every file in Recipes' `Business/` (so PP4.7 and PP4.8 are held to it) and also catches `NFloat` and `*BitsToDouble`.
  - A table of RCP-004's named factors (½×, 1×, 2×, 3×) over a small corpus, exact. The golden scaling tables with
    rounding belong to PP4.7.
- **Tests (in `PantryPress.Tests/Recipes/`).**
  - Examples: normal form, overflow edges, 128-bit intermediates that reduce, every display rule, the largest values in
    both styles, refusals with their parameter names, and the stored numbers.
  - Properties: 10,000 samples each, a fresh seed per run, and the replay seed printed on failure.
    - Arithmetic laws, and equal values hashing alike (for quantities too).
    - Scaling by k then 1/k returns the original, and scaling twice is scaling by the product.
    - Display text reads back exactly in both styles, and keeps its shape.
    - Text is the same in five cultures against an invariant baseline.
    - A BigInteger cross-check over the whole 64-bit range: every result is exact, or throws exactly when it cannot fit.
  - Two mutations confirmed caught: the decimal trailing-zero trim removed, and the 64-bit narrowing made unchecked.
  - Two-site test: not owed (nothing site-owned, public, or reader data).
- **Hand-offs.**
  - PP4.3 builds a stored quantity through `Rational.Create`, `Quantity.Amount`, and `Quantity.Range`, never by binding EF
    to the private constructors. It adds check constraints: denominator above zero, low above zero, high above low, and
    the kind deciding which columns are null. Caps on stored values are PP4.3's too.
  - PP4.5 and PP4.7 keep the blogger's own quantity style (`1 1/2`, `1½`, or `1.5`) when a scaled span replaces the
    original; `QuantityStyle` covers two of them.
  - PP4.7 owns rounding to friendly fractions and line scalability.
  - The font registry (PP7, THM) must include ⅓ ⅔ ⅛ ⅜ ⅝ ⅞ (U+2153 to U+215E), which are outside Latin-1.
- **Not verified or left.** Locale-aware decimal separators. `dotnet format` still reports the three
  `IdentityModelTests.cs` whitespace findings PP4.1 recorded; none are in this prompt's files.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet test PantryPress.slnx`: 2,327 passed, 0 failed.
  - Reviewers: `architecture-reviewer` (no blockers, one major, fixed) and `test-gap-analyzer` (two majors, both
    fixed, and every minor addressed).

### PP4.3 Recipes module and recipe entity - done

```text
SCOPE: In Modules/Recipes/ (PP4.1 started it with the vocabulary), add Recipe with ingredient groups and lines,
step groups and steps, equipment, notes, times, yield, taxonomy, keywords, video, and optional nutrition per RCP-001.
Units, course, cuisine, diets, and allergens are PP4.1's vocabulary codes, held by foreign key.
CONSTRAINT: RCP-001, RCP-006; Template C; add-site-entity and add-recipe-feature.
RESTRICTION: Each ingredient line keeps the original text alongside parsed fields.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

*PP4.3 delivery note (done 2026-10-30):*

- **What shipped.** Twelve site-owned, private tables in `Modules/Recipes/` (PP-D06): the live editing tables, which page
  data never reads (ARCH-004).
  - `Recipe`:
    - title and summary;
    - yield, an exact amount or range, with the blogger's own unit word;
    - prep, cook, and additional minutes, with a label for the additional time;
    - an HTTPS video URL;
    - nutrition per serving: schema.org's 11 nutrients as `decimal(9,2)`, plus a serving-size label;
    - created and updated times, and one `rowversion`.
  - Ingredient groups and lines, and step groups and steps, each with its own strongly typed id. Their non-unique
    position indexes leave reordering to the facade.
  - Equipment, notes, and keywords, keyed `(SiteId, RecipeId, Position)`.
  - Courses, cuisines, diets, and allergens: explicit join rows `(SiteId, RecipeId, Code)` with a position. Each code is
    held by a `Restrict` foreign key to PP4.1's vocabulary, with no navigation, under the same binary ASCII collation.
  - Every key and index leads with `SiteId`. Each part refers to its parent by `(SiteId, id)` and cascades with it.
  - The ingredient line (the prompt's restriction):
    - `OriginalText` is `nvarchar(500)`, stored exactly and never trimmed;
    - beside it: `ParseStatus` (Parsed | Unparsed), the quantity, the unit code, the item, and the note;
    - the quantity and unit spans, in UTF-16 code units.
  - The table checks that:
    - an unparsed line has no parts, and a parsed one has an item;
    - a unit goes only with an amount or a range, and always with its span;
    - an amount or a range always has its span;
    - spans lie inside the text and apart from each other.
  - `StoredQuantity` (Business) is the one way a quantity's five columns become a `Quantity`, through `Rational.Create`,
    `Quantity.Amount`, and `Quantity.Range`. The entity maps them as private fields, so EF Core never builds one past
    those rules (PP4.2's hand-off). Each term is from 1 to 1,000,000.
  - The quantity checks:
    - the kind decides which columns are null, with each branch naming the kind not null, since an unknown check passes;
    - every term is in range;
    - a range's high end is above its low end, compared by cross-multiplying in `decimal(38,0)`.
  - `RecipeLimits` and `IngredientParseStatus` are in `Contracts/`.
  - Migration `Recipes` adds twelve tables and eight indexes, nothing else. Its rollback refuses while any recipe exists
    (`THROW 51012`, under `TABLOCKX, HOLDLOCK`).
- **Owner-approved choices.**
  - No foreign key to `Sites`, since a module never names another's entities and a site is only marked deleted.
    `tenancy.md` now records what follows:
    - a site-owned table outside the Sites module relies on the resolver-entered stamp alone;
    - the first prompt that writes site-owned rows while creating a site owes a test that a refused create leaves none;
    - cross-site erasure must list these tables itself.
  - No repository until PP4.4 or PP4.11.
  - Step images (RCP-001) wait for the media module. This is a gap against RCP-001.
  - Total time is not stored; PP4.9 computes it.
  - Course, cuisine, diet, and allergen are sets.
  - A yield may be a range.
  - Nutrition is `decimal(9,2)` columns.
  - Spans are stored now, so PP4.5 needs no migration.
  - The 1,000,000 cap.
- **What differs from the plan.**
  - **Kernel change.** EF Core's foreign-key index convention re-adds any index removed in configuration, so it is
    replaced by `SiteForeignKeyIndexConvention` (`Managers/Tenancy`).
    - A site-owned table's non-unique reference to `IReferenceData` gets no index by the code alone.
    - Every other index is exactly as EF Core makes it. The snapshot diff only adds; Identity and `UnitAliases` keep
      theirs.
    - `backend.md` records it.
  - **From Template K review** (`architecture-reviewer`):
    - the quantity shape check let a null kind beside an amount's columns through, and now guards each branch;
    - span checks compare by subtraction, and the spans-apart check adds in `bigint`, so a huge start is a check
      refusal, not an overflow;
    - the convention was narrowed to reference-data principals, so a future reference to an account keeps its index and
      the site-led index test catches it;
    - the rollback guard locks.
    - The migration was regenerated under its first id, `20261030112534`.
  - **From `site-isolation-auditor`** (no blockers, no majors):
    - the attach tests name the parent key that refuses;
    - moving B's part under A's parent is now tested;
    - the no-key-to-`Sites` consequences are written down.
  - **From `test-gap-analyzer`** (no blockers): refusal rows for:
    - the unparsed line's item and kind;
    - zero and negative denominators, and a range with no low end;
    - equal ends written two ways;
    - every time column at both ends, and every nutrient;
    - a span one past the text.
  - Further tests from the same review:
    - an accept-side test at every limit: the barest recipe, the term cap in SQL, times at 0 and the most, `https://a`,
      touching spans in either order, "to taste", and a range with a unit;
    - text one past its column refused, never cut, through EF Core and raw SQL;
    - quantity and yield changes rewriting their columns;
    - a stale save refused;
    - the rollback guard run in a transaction;
    - the module scanner pinned.
  - **Existing tests changed by necessity:**
    - `ModuleBoundaryTests`' root-type scan took `where T : class` for a declaration of a type named `where`; it now
      ignores a keyword after `:` or `,`, pinned by cases.
    - A private constant named `UnitCode` was read as a problem code, so it is now `UnitCodeColumn`.
    - `SiteOwnershipModelTests` and `SiteOwnershipDatabaseTests` ignore EF Core's process-wide provider count for their
      planted models, as `IdentityModelTests` does. Each now plants one shared probe model, not two.
    - The expected-migration list and the declared model types gained `Recipes`.
- **Tests.**
  - `Recipes/RecipeModelTests`: tables, keys, every check by name, parents and deletes, vocabulary references (collation,
    no navigation, no code-led index), field-mapped quantity columns, text sizes, nutrition, row version, ids never
    generated, and the parse-status numbers.
  - `Recipes/StoredQuantityTests`: exact round trips, the cap, malformed columns, and a yield never "to taste".
  - `Persistence/RecipeSchemaTests` against the migrated schema:
    - every part read back exactly;
    - a wording corpus byte for byte: Unicode fractions and dashes, composed and decomposed accents, emoji including a
      joined sequence, full-width digits, tabs, line breaks, edge spaces, and 500 units;
    - one refusal per check, accept-side limits, vocabulary foreign keys (case included), a course named twice, the
      cascade, over-long text, changes, staleness, and rollback.
  - `TwoSite/RecipesTwoSiteTests`:
    - `AssertSiteOwnedIsolatedAsync` for all twelve types;
    - a part refused under, or moved under, another site's recipe or group;
    - two sites with the very same ids, where a delete on one leaves the other's rows;
    - bulk deletes reaching only the entered site.
  - `SiteOwnershipModelTests`: the product's site-owned list, and the convention's four branches.
- **Hand-offs.**
  - PP4.4 owes the floor and the two-site tests for each revision table.
  - PP4.11 owes:
    - the recipe routes' two-site tests (list, read, update, archive, duplicate, the cross accounts, unknown ids answered
      alike, a body naming another site's group or line ids answered 404 or validation, not a 500);
    - moving `UpdatedAt` on every part's change, so `Version` guards the whole recipe;
    - the validators: counts, video hosts, blank text that is only tabs or line breaks (the table refuses spaces only),
      and a third decimal place in nutrition, which `decimal(9,2)` would otherwise round.
  - PP4.12 owes a read-path check for the library's filters on the `(SiteId, Code)` indexes.
  - PP4.5 keeps the blogger's quantity style; it may add a column.
  - The media module adds step images (RCP-001).
  - PP11 adds badges and the chef note (RCP-010).
- **Not verified or left.**
  - `aspire run` was not restarted, because the user's own run is up. The migration was applied by the test AppHost's
    migration service, not to the local database.
    - If the local run's migration job ran while the first version existed, the local database holds the earlier
      quantity-shape and span check text under the same id. A fresh local database gets the reviewed one.
  - `dotnet format` reports the three `IdentityModelTests.cs` whitespace findings PP4.1 recorded, and nothing else.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet test PantryPress.slnx`: 2,564 passed, 0 failed (unit, integration, two-site; 2,327 before).
  - Reviewers:
    - `architecture-reviewer` (Template K): no blockers; two majors and three minors, fixed and re-checked clean.
    - `site-isolation-auditor`: no blockers or majors; three minors, fixed.
    - `test-gap-analyzer`: no blockers; five majors and seven minors, all addressed.

### PP4.4 Recipe revisions - done

```text
SCOPE: Add draft and published recipe revisions; published revisions are immutable.
CONSTRAINT: RCP-007; Template D.
BEHAVIOR: Plan, wait for approval, migrate, test immutability.
```

*PP4.4 delivery note (done 2026-10-30):*

- **What shipped.**
  - The PP4.3 recipe tables are the working copy, the draft a blogger edits. `RecipeRevision` (site-owned, private, table
    `RecipeRevisions`) freezes it at one moment, as Draft (a save point) or Published (what readers will see). Both kinds
    are written once and never changed or removed (RCP-007).
    - Columns: key `(SiteId, Id)`, `RecipeId` under a `Restrict` foreign key `(SiteId, RecipeId)`, `Number` (unique per
      recipe, both kinds counted together), `Kind`, `SnapshotVersion`, `Snapshot` (`nvarchar(max)`, checked `ISJSON`), and
      `ContentHash` (`binary(32)`).
    - Indexes `(SiteId, RecipeId, Number)` unique, and `(SiteId, RecipeId, Kind, Number)`.
  - **Kernel:** `IAppendOnly` and `AppendOnlyGuard` (`Managers/Persistence`). The context refuses a tracked change or removal
    of a marked row, and a bulk update or delete of a marked type as its query compiles. The table's trigger,
    `TR_RecipeRevisions_Immutable`, refuses every update and delete (51013), raw SQL included.
  - **The snapshot** (`Business/`):
    - `RecipeSnapshot` and its records; `RecipeWorkingCopy.ToSnapshot()`, which orders parts by position, then id or code;
      and `RecipeSnapshotJson`, the one canonical writer and strict reader, with format 1 and SHA-256.
    - Nutrition is held in hundredths, converted from its `decimal(9,2)` columns in the repository, because Recipes'
      Business names no fractional type.
    - A lone surrogate is refused, never written as U+FFFD.
  - **The mutation** (Template D): `IRecipeRevisionsFacade.CreateRevisionAsync(RecipeId, Kind, ExpectedVersion)`.
    - The facade decides inside `RecipesUnitOfWork.RunLockedAsync`, which owns the retry strategy, one transaction, the
      commit, and tracker hygiene (each attempt starts clear; a refusal or repeat stages nothing).
    - `RecipeRepository.FindLockedAsync` reads the recipe under `UPDLOCK, ROWLOCK`, naming the site in the raw query.
    - The answers: `recipe-not-found` (404; an unknown and another site's recipe alike); a landed retry; `recipe-changed`
      (409) for a stale version; a repeat of the latest revision of the kind (`Created: false`, nothing added); or a new
      revision under the next number.
    - A FluentValidation validator sits at the edge. `RecipeErrors` holds the two codes.
  - Migration `RecipeRevisions`: one table, two indexes, the trigger, and a rollback that refuses while any revision exists
    (51014, under `TABLOCKX, HOLDLOCK`). Template K was reviewed by `architecture-reviewer`: additive, no backfill, no
    destructive operation, and the earlier `Recipes` rollback still holds.
- **Owner-approved choices.**
  - The working copy is the draft; revisions are immutable snapshots of either kind.
  - One JSON document per revision, not a relational copy.
  - The kernel marker, not a Recipes-local guard.
  - `Restrict` to the recipe, so a recipe with a revision is archived, never deleted.
- **What differs from the plan.**
  - **From `architecture-reviewer`** (no blockers; two majors, fixed):
    - The decisions moved from the unit of work into the facade. The unit of work now only runs an attempt under one
      transaction, so PP5.14 can stage audit and outbox entries beside the row, and record nothing on a repeat.
    - `HOLDLOCK` was dropped; see the auditor's major below. The trigger comment now says a `THROW` rolls back the whole
      transaction.
    - The snapshot records are `internal`.
  - **From `site-isolation-auditor`** (no blockers; one major, fixed): on a miss, `HOLDLOCK`'s key-range lock reached the next
    key in `(SiteId, Id)`, which can be another site's recipe. A probe could then stall that site's edits and time them. The
    lock is now `UPDLOCK, ROWLOCK`. A test reads `sys.dm_tran_locks` and proves one U key lock on a hit (with a same-id twin
    on the other site) and none on a miss. The append-only floor gained "B's row passed off as A's".
  - **From `test-gap-analyzer`** (no blockers; six majors and seven minors). Tests added for:
    - a commit that landed but lost its answer;
    - every nutrient under its own name, in the JSON and through the database;
    - a sibling recipe on the same site;
    - a pinned list of every working-copy column, frozen or left out on purpose;
    - a golden of how every character class is escaped;
    - the clock dating a revision (the harness gained a `domainServices` hook);
    - every text field through the database;
    - the lone surrogate refused at every text field;
    - a content-neutral edit as a repeat;
    - cancellation;
    - an attempt failing after staging, and an attempt staging nothing;
    - the revision reads' isolation, and the retry check against another site's same id.
  - **Found while testing:** SqlClient reads a lone surrogate stored in a column back as U+FFFD. So the snapshot's refusal
    guards only text that never passed through the database, and keeping the words exactly is the input's job (hand-off).
  - `RecipeRows.New` builds a recipe's rows without a context, and `Add` uses it.
  - `TwoSiteChecks` gained `AssertAppendOnlySiteOwnedIsolatedAsync`, and the reads and checks it shares with the standard
    floor were extracted, unweakened.
- **Tests.**
  - `Recipes/RecipeSnapshotTests`:
    - goldens for the whole recipe, the barest recipe, and the escaping of every character class;
    - a CsCheck property that any well-formed text round-trips and rewrites to the same bytes;
    - order independence, five cultures, and every quantity kind;
    - nutrition by name, lone surrogates at every text field, and the strict reader's refusals;
    - the rules.
  - `Recipes/RecipeRevisionModelTests` and `RecipeModelTests`' shared cases: site-led key and indexes, the trigger, the hash
    column, nothing generated, the kind numbers, and the column-coverage list.
  - `Persistence/AppendOnlyGuardTests`: every marked type declares its trigger, and the guard refuses modify, mark-modified,
    remove, and bulk writes, sync and async. Adds and other types' writes go through.
  - `Persistence/RecipeRevisionSchemaTests`: the trigger against every column, a delete, and a bulk delete; each check and
    NOT NULL; the unique number; another site's recipe; `Restrict` through raw SQL and EF Core; the rollback guard.
  - `Recipes/RecipeRevisionsFacadeTests`:
    - success; the repeat; kinds numbered together; editing after publishing, which leaves the published revision byte for
      byte;
    - putting a recipe back as a new revision; stale versions, including a stale repeat; not found; validation; no site;
    - wording; retry; a landed retry; rollback; a failed attempt; cancellation;
    - six freezes at once; a freeze waiting for an edit; never half an edit;
    - nutrition, sibling recipes, the clock, and every text field.
  - `TwoSite/RecipeRevisionsTwoSiteTests`:
    - the append-only floor;
    - the locked read's isolation, its twin, and its locks;
    - the revision reads; the parts joins; another site's recipe answered like an unknown one;
    - twin ids numbered per site; a repeat never of another site's revision.
  - Mutations confirmed caught: `HOLDLOCK` restored, two nutrients swapped, the sibling join loosened, the landed check
    removed, and the lock taken away entirely.
- **Hand-offs.**
  - PP4.11:
    - every edit of a part takes `FindLockedAsync` (or moves the recipe row) in the same transaction, which the freeze's
      consistency rests on;
    - validators refuse ill-formed UTF-16 with a field error;
    - the route-level `AssertIndistinguishableAsync`, the cross accounts, and the site-id binding check for any revision
      route.
  - Every later writer of a part (PP4.5 re-parse, PP18, PP20, step images) keeps the same rule, and PP18 and PP20 refuse
    ill-formed text too.
  - PP5.14:
    - publishes recipes through this facade (a repeat makes a retried publish safe) and pins the revision ids;
    - asks `IAccountPublishingEligibility` (ACCT-001);
    - stages its audit and outbox entries inside the same attempt.
  - PP5.4 and autosave write only the working copy; a draft revision is an explicit save point, since revisions are never
    pruned.
  - Erasure (ADR 0003, PP19.11a) lists `RecipeRevisions` and changes its trigger on purpose.
  - If the snapshot goldens ever move, `SnapshotVersion` moves too.
- **Not verified or left.**
  - Dropping the explicit `[SiteId] = {site}` from the lock query is not caught. The site filter EF Core composes around the
    raw query is pushed into the same key seek, so only the entered site's row is locked either way. The explicit predicate
    stays as a second guard.
  - The rollback guard's accept side (dropping an empty table) is not tested, since the shared database always holds
    revisions.
  - The append-only floor has no negative self-test of its own.
  - A retry after an edit landed between attempts is not tested apart from the stale-version cases.
  - Nits left: `IX_RecipeRevisions_Kind` has no `INCLUDE (ContentHash)`, to avoid regenerating a migration your local run
    may already hold. `AppendOnlyGuard`'s bulk-write visitor duplicates `ReferenceDataGuard`'s.
  - `aspire run` was not restarted, because the user's own run is up. Its migration job applies `RecipeRevisions` when it
    next runs.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet format PantryPress.slnx --verify-no-changes`: clean.
  - `dotnet test PantryPress.slnx`: 2,718 passed, 0 failed (unit, integration, two-site; 2,564 before).
  - Reviewers:
    - `architecture-reviewer` (Template K): no blockers; two majors, fixed, and minors addressed or recorded above.
    - `site-isolation-auditor`: no blockers; one major and five minors, fixed or recorded.
    - `test-gap-analyzer`: no blockers; six majors, fixed, and seven minors, fixed or recorded.

### PP4.5 Ingredient-line tokenizer and parser - done

```text
SCOPE: Implement a deterministic ingredient-line parser (quantity, unit, item, note) that flags unparseable
lines.
CONSTRAINT: RCP-002; recipes.md.
RESTRICTION: Never rewrites the original text. No AI.
BEHAVIOR: Plan, wait for approval, implement with a large fixture corpus.
```

*PP4.5 delivery note (done 2026-11-10):*

- **What shipped.**
  - `IngredientLineParser.Parse` (Recipes `Business/`): pure, deterministic, no model, culture, clock, or regular
    expression. It reads one line into exactly the parts PP4.3 stores, as `IngredientLineParse`: status, quantity and its
    span, unit code and its span, item, and note, plus `Style` (below) and, for a flagged line, an `IngredientParseProblem`.
  - `IngredientLineTokenizer`: one linear pass into tokens that cover the line end to end in UTF-16 code units.
    - Invisible format characters (byte-order mark, zero-width space, direction marks, soft hyphen) read as whitespace.
    - Lone surrogates, controls, and unassigned code points are invalid.
  - `UnitSpellings`: units from `Units.Aliases`, the one list. It forgives only these:
    - ASCII case folding for the case-insensitive spellings;
    - whitespace runs;
    - longest match;
    - a word-boundary end.
    The vocabulary is unchanged, so no migration.
  - `IngredientParseProblem` in `Contracts/`, never stored. Its names become a wire contract when PP4.6 returns it.
  - The line is never rewritten. Spans index it as written; the item and each note piece are verbatim cuts, joined by
    `; `, with only spaces, format characters, and `, ; : .` left off their edges.
- **Owner-approved choices.**
  - Note pieces are joined by `; `.
  - Compound or ambiguous measures are flagged, not guessed: `1 cup + 2 tbsp`, `1 cup to 1½ cups`, `2 x 400g`, `1,5`,
    `1 / 2`, and a number joined to a non-unit word.
  - Adjectives before a unit stay in the item (`1 heaping tablespoon`).
  - No change to the unit list.
- **What differs from the plan.**
  - `Style` was added (from review): `Decimal` when the amount is written with a decimal point, `Fraction` otherwise. It
    closes the PP4.2 and PP4.3 hand-off that PP4.5 keeps the blogger's quantity style, with no column, since reading the
    stored line again gives it again. `QuantityStyle` has no member for `1 1/2` against `1½`; PP4.7 reads that difference
    at the quantity's span.
  - The item must start before the first comma (`1 cup, sifted` is `no-item`, not item `sifted`).
  - A leading period is trimmed from a piece (`1 T. honey`), except one that starts a decimal (`(.25 oz)`).
  - `to taste` as a parenthesis' whole text counts (`kosher salt (to taste)`).
  - From review:
    - `1-½` reads as a mixed number, as `1-1/2` does;
    - a spaced slash (`1 / 2`) is ambiguous rather than read as 1;
    - an over-long mixed-number fraction is `quantity-out-of-range`, as a plain one is.
- **Tests.**
  - Golden corpus `PantryPress.Tests/Recipes/Corpus/ingredient-lines.txt`: 502 lines, each read and approved by hand.
    - It covers US, metric, and non-English lines, fractions, every vulgar fraction, decimals, ranges, number words and
      articles, sizes, notes, to-taste lines, bullets and pasted recipe cards, every kind of whitespace and format
      character, temperatures, emoji, and every way a line is flagged.
    - Every unit is read at least once, and every quantity kind and problem appears.
    - There is no rewrite mode: a mismatch lists every moved line.
  - Unit tests:
    - the tokenizer's kinds and coverage;
    - every spelling reads as its unit in both cases;
    - longest match and look-alikes;
    - all twelve number words;
    - the length limits;
    - style;
    - problem precedence;
    - the corpus under `tr-TR`, `ar-SA`, and the invariant culture.
  - A scan finds no regular expression in Recipes' `Business/`. The floating-point scan covers the new files.
  - CsCheck properties at 20,000 lines each:
    - the parser never throws and answers the same twice;
    - every parse keeps `IngredientParseInvariants` (it fits the table's checks, every part is cut from the line, the
      quantity's span reads back as the same quantity, and the style matches the span);
    - leading spaces only move the spans.
  - Integration (`IngredientParseStorageTests`): every corpus parse is saved to `RecipeIngredients` and read back exactly.
    Empty and ill-formed lines are left out, since the table and SqlClient refuse or alter them and the routes refuse
    them first.
  - Two-site test: not owed. The parser is pure, and no new site data path exists. PP4.6 and PP4.11 owe one for the
    routes that store a parse.
- **Hand-offs.**
  - PP4.6 returns `IngredientParseProblem` as kebab-case. It owes the step-list split and heading detection: a line like
    `For the crust:` parses as item `For the crust`.
  - PP4.7:
    - decides whether a line with digits outside its quantity span scales (`Juice of 2 lemons`, `1 cup (120 g)` in the
      note);
    - handles plural agreement (`2 pinch`);
    - writes a scaled amount in `Style`, and keeps glyph against ASCII from the span.
  - PP4.11 and every other writer of a line store the parse as `IngredientParseStorageTests` does, and refuse ill-formed
    text first.
- **Not verified or left.**
  - Odd lines are pinned, not fixed:
    - `2 to taste` reads as 2 with the item `to taste`;
    - `1 tsp 5-spice powder` is ambiguous;
    - `• • 2 cups` skips one bullet only.
  - Two dotted spellings are not in the vocabulary: `T.` and `t.` read as the unit with the period trimmed from the
    item. Adding them would be a list bump and a migration.
  - Classification follows the runtime's Unicode tables, so a .NET upgrade could move a line; the corpus is the tripwire.
  - `aspire run` was not restarted, because the user's own run is up. Nothing here changes a resource or the schema.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet format PantryPress.slnx --verify-no-changes`: clean.
  - `dotnet test PantryPress.slnx`: 2,835 passed, 0 failed (2,718 before).
  - Reviewers:
    - `architecture-reviewer`: no blockers; two majors (the quantity-style hand-off, invisible characters hiding a
      quantity) and five minors, all fixed.
    - `test-gap-analyzer`: no blockers; eight majors (`1-½` contradicting the doc, a spaced slash read as 1, number words,
      culture, unreached branches, multiple sizes, text after a parenthesis, size glyphs) fixed with code or corpus lines.
      Its minors were added, apart from the items pinned above.

### PP4.6 Paste-to-parse endpoint - done

```text
SCOPE: Add an endpoint that parses a pasted ingredient or step list into proposed structured lines without saving.
CONSTRAINT: RCP-003; Template B.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP4.6 delivery note (done 2026-11-10):*

- **What shipped.**
  - `POST /api/v1/sites/{siteSlug}/recipes/paste/ingredients` and `…/steps` (`RecipePasteController`, `SiteAuthor`,
    rate limit `recipes-paste`, 30 per account per minute). They save nothing, read no site data, and are not
    `[Idempotent]`. ApiService now calls `AddRecipes()` for the first time.
  - The seam is Controller → `IRecipePasteFacade` → `PastedListReader` (Business). There is no data layer, because
    nothing is read or stored; the facade's remarks say so.
  - Contracts: `PasteListRequest`, `PastedIngredientList` and `PastedStepList`, and their groups, lines, `PastedQuantity`,
    `PastedFraction` (exact), `PastedSpan` (UTF-16 code units), and `StepPasteProblem`. `IngredientParseProblem`'s
    kebab-case names are now a wire contract, as PP4.5 handed off.
  - Limits: `RecipeLimits.MaxPastedTextLength` (30,000) and `MaxPastedLines` (200 non-blank lines).
  - `PastedListReader` is pure and keeps every line exactly as pasted. Its rules are in `recipes.md`, "Paste-to-parse
    (PP4.6)". It closes PP4.5's hand-offs: it splits step lists and reads `For the crust:` as a heading.
- **Owner-approved choices.**
  - Two routes rather than one with a discriminator.
  - Three heading rules: a trailing colon, a Markdown `#`, and `For …` in ingredient lists only.
  - A leading step marker is cut into `text`, while `originalText` keeps the whole line.
  - The limits and the rate.
- **What differs from the plan.**
  - From review, each group also carries `headingOriginalText` and `headingSpan`. A line misread as a heading can then be
    turned back into a line in the blogger's own words, instead of losing its colon, `#` marks, or bullet.
  - In an ingredient list, a heading may carry a bullet (`• For the crust:`); in a step list, a marked line is always a
    step (`Step 2: make the glaze:`).
  - `Step N` may take its punctuation after one space (`STEP 4 - Add`).
  - `For` and `Step` fold ASCII letters only, so `ſtep 1` is not a marker.
  - A lone surrogate never reaches the reader: the API's JSON reading refuses it as `validation-failed` on `text`. Over
    the API, `ill-formed-text` therefore means a control character.
- **Tests.**
  - `PastedListReaderTests`:
    - every line break and blank-line kind;
    - each heading rule, and lines that look like headings but are not;
    - every step marker form, and look-alikes that are not markers;
    - marker-only, too-long, and ill-formed steps.
  - Golden pastes in `Recipes/Corpus/paste/`, each approved by reading:
    - a copied recipe card;
    - plain text with tabs and bullets;
    - numbered steps;
    - steps as paragraphs.

    They read alike under `tr-TR`, `ar-SA`, and the invariant culture.
  - CsCheck properties (5,000 pastes per list): walking the groups gives back every non-blank line in order, exactly as
    pasted. Headings and step text are cuts at their spans, and the answer is deterministic.
  - `RecipePasteFacadeTests`: validation, and the mapping into the contracts with exact fractions.
  - `RecipePasteApiContractTests`: declared statuses, descriptions checked against the limit constants, every enum's wire
    names pinned, and every field named.
  - Two-site (`RecipePasteTwoSiteTests`):
    - **Members:** every active member gets byte-identical answers on both sites. The answers hold no slug, id, name,
      tagline, account, or recipe text of either site.
    - **Refused callers:** non-members, suspended members, and the other site's members are answered exactly as for no
      site, for every body. That includes invalid and unreadable bodies, so a validation answer never tells a real site
      from none.
    - **Nothing saved:** recipe tables, audit entries, and outbox messages are unchanged on both sites.
    - **Allowance:** the paste allowance is one bucket per account across its sites. A refused request is not counted,
      and other routes and accounts are untouched.
    - **On the wire:** the shapes are pinned, and a lone surrogate gets 400 while a control character is flagged.
  - The harness raises `RecipePastesPerAccountPerMinute` like every other limit.
  - Fixed on the way: PP4.5's `IngredientParseInvariants` split "to taste" on whitespace only. A random line
    (`Salt & pepper to` U+200B `taste`, seed `epd4HOJTM_vb`) failed it, although the parser was right to read the
    zero-width space as a separator. The invariant now separates words as the parser does.
- **Hand-offs.**
  - **PP4.11:**
    - The save routes parse each line again on the server and never trust a client's parts.
    - Decide whether an empty group (a heading followed by a heading, or a trailing heading) is stored or refused.
    - If its per-recipe line or group caps are below 200, a paste can propose more than can be saved, so say so in the
      editor.
    - Give `{recipeId}` routes a `:guid` constraint, so `recipes/paste` can never be read as an id.
  - **PP4.14 and PP7:**
    - Ingredient `originalText` keeps pasted bullets and tabs (`▢ 2 ½ cups…`), per RCP-002, while steps have their
      marker cut.
    - Label lines are proposed unflagged (`Ingredients` as an ingredient, `Instructions` as a step), and so is a short
      step ending in a colon read as a heading (`Whisk the powdered sugar and milk:`). The review screen must make
      removing a line and un-heading a group obvious; `headingOriginalText` holds the words for that.
- **Not verified or left.**
  - A step written across several lines is several steps, and all-caps headings without `For` (`FILLING`) are lines.
  - `aspire run` was not restarted, because the user's own run is up. Nothing here changes a resource or the schema.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet format PantryPress.slnx --verify-no-changes`: clean.
  - `dotnet test PantryPress.slnx`: 2,960 passed, 0 failed (2,835 before).
  - Reviewers:
    - `api-contract-checker`: no blockers. One major (no test of the paste allowance) and five minors (retry and 400
      descriptions, the `ill-formed-text` docs, the request's required field, limits read from the constants), all
      fixed. A sixth, the `{recipeId:guid}` constraint, is handed to PP4.11.
    - `site-isolation-auditor`: no blockers or majors. Four minors (looking for site values in answers, refusals with
      invalid bodies, the allowance, audit and outbox rows), all fixed.
    - `architecture-reviewer`: no blockers. One major (a heading's line was not returned) and five minors (hand-offs,
      ASCII folding, counting lines once, the culture run, the harness limit), all fixed or recorded above.

### PP4.7 Scaling service - done

```text
SCOPE: Implement deterministic scaling for servings multipliers with rounding and fraction display rules.
CONSTRAINT: RCP-004; recipes.md.
BEHAVIOR: Plan, wait for approval, implement with tests for ranges, fractions, and unscalable lines.
```

*PP4.7 delivery note (done 2026-11-10):*

- **What shipped.** Pure code in Recipes' `Business/`, plus one enum in `Contracts/`. No endpoint, facade, migration, or page
  data. The rules are in `recipes.md`, "Scaling (PP4.7)".
  - `RecipeScaler`:
    - `ScaleLine(ScalableIngredientLine, ScaleFactor)` returns a `ScaledIngredientLine`: the text, the amount shown, its
      span in the text, `IsRounded`, and an `UnscaledReason` flag.
    - `ScaleYield` scales the yield.
    - `ScalableIngredientLine.From` builds the input from a parse. Its fields are the stored parts, so a snapshot line maps
      onto it directly.
  - `ScaleFactor`: the exact factors ½×, 1×, 2×, and 3×, and `ForServings`, which offers custom servings only for a yield
    of one whole number. A factor's terms are at most `MaxQuantityTerm`.
  - `FriendlyRounding` and `RoundingGrid`: the banded nearest-friendly-amount rounding (kitchen, kitchen for decimal
    writers, metric, whole). A tie goes up, and nothing rounds to zero.
  - `UnitInflections`: singular and plural agreement for spelled-out unit words. Each unit's own words come from `Units`;
    eight other spellings are listed.
  - `UnscaledReason` (`Contracts/`): `unparsed` and `other-amounts`.
  - `QuantityText` gains an `asciiFractions` option, so a blogger who writes `1 1/2` gets `3/4`, not `¾`.
  - `IngredientLineParser.ParseAnyLength` (internal) is the parser without the stored length cap, for the read-back below.
- **Owner-approved choices.**
  - Only the quantity span is written anew. The unit span changes only to agree in number, and abbreviations and the
    item's words never change.
  - The blogger's style is kept. Metric is always decimal. A range keeps its `to`, and a dash becomes an en dash.
  - The rounding bands. Pinch, dash, drop, and handful round to a whole number, at least one.
  - What is flagged and what is not:
    - an unparsed line is flagged `unparsed`;
    - another number outside the quantity is flagged `other-amounts`;
    - no amount, "to taste", a temperature, and 1× are shown as written, unflagged;
    - an amount that rounds back to the blogger's own is shown as written.
  - Custom servings only for a whole single yield. Steps are never scaled.
- **What differs from the plan.**
  - **Percentages and temperatures** (`2% milk`, `110 °F`, `105-115°F`) do not count as other amounts. The approved rule
    exempted only sizes, but these describe the item and cannot be made wrong by scaling. `architecture-reviewer` agreed.
  - **The read-back guard.** The property tests found that `a ½-inch piece` doubled writes `2 ½-inch`, which reads as 2½.
    The scaler now reads its own line again with the parser. If the new amount does not read back at its span, the line is
    shown as written, flagged `other-amounts`.
    - The read-back ignores the length cap, since a 500-character line can grow when `cup` becomes `cups`.
    - An amount past `MaxQuantityTerm` is display only and is not checked (a known, contrived gap).
  - **From `architecture-reviewer`** (no blockers, no majors):
    - `Validate` refuses quantity terms past the cap, and `FriendlyRounding.Round` refuses terms past `MaxTerm` (10^12).
    - The unit pairs are built from `Units`.
    - Two doc comments and two older `recipes.md` passages were corrected.
  - **From `test-gap-analyzer`** (no blockers; five majors, all fixed):
    - `Validate` also refuses a line that cannot happen: an unparsed line with parts, or a span without a quantity.
    - `IsRounded`'s doc now says a line shown as written is never "rounded".
- **Tests (in `PantryPress.Tests/Recipes/`).**
  - Golden table `Corpus/scaling.txt`: 221 real lines at ½×, 2×, 3×, ¾×, and 5⁄4×.
    - Each line was read and approved by hand; the hand-checked rows include ties, range collapses, and the read-back cases.
    - The table reads alike under `tr-TR`, `ar-SA`, and the invariant culture.
    - There is no rewrite mode.
  - At 1×, every line of both corpora is exactly as written.
  - `RecipeScalerTests`: each rule and its edges.
    - Flags and their absence; sizes, percentages, and temperatures; the read-back guard.
    - Styles and grids; range joiners and collapses on every grid.
    - Unit agreement and case; yields.
    - A line that grows past 500 characters; an amount past the cap.
    - Every refusal.
  - `RecipeScalerPropertyTests` (CsCheck, 20,000 cases each, over both corpora). Every scaled line:
    - is deterministic, and stays so at the extreme factors (10^6 and 10^-6) without overflowing;
    - keeps every word outside the replaced spans;
    - reads back as exactly the amount, unit, item, and note it shows;
    - shows each end equal to the exact end rounded on the grid, which the test works out on its own;
    - is shown as written unflagged only when it had nothing to scale;
    - flags only as described;
    - when not rounded, scaled back by 1/k, is the original. This is how recipes.md's k-then-1/k property reads once
      rounding is the one inexact step; PP4.2's property covers the exact arithmetic.
  - `FriendlyRoundingTests`: an example table with every band edge and tie. Properties (nothing below the smallest step,
    idempotent, monotone, half-step bound, measurable denominators) run with terms out to 10^12.
  - `ScaleFactorTests`, `UnitInflectionsTests` (pairs kept on the vocabulary, no abbreviation or temperature), the
    `QuantityText` ASCII cases, and `ParseAnyLength` agreeing with `Parse` within the cap.
  - Mutations confirmed caught: the read-back guard removed, the read-back through the capped parser, and the cap check
    removed.
  - Two-site test: not owed. The code is pure and adds no site data path (both reviewers agree).
- **Hand-offs.**
  - **PP4.8:** convert the *exact* scaled quantity before rounding, so a converted variant is rounded once. That means
    splitting `RecipeScaler`'s private steps (exact multiply, then grid and round, then write in the span's style) into
    shared internals.
  - **PP7.11:**
    - Map `ScaledIngredientLine` and `ScaledYield` to new contract records, since Contracts may not name `Quantity` or
      `TextSpan`; don't reuse PP4.6's `Pasted*` types. `RecipeSnapshotIngredient` has every field `ScalableIngredientLine`
      needs.
    - Pin `UnscaledReason`'s kebab-case wire names in a contract test.
    - Choose the closed set of custom servings to precompute (suggested: 1 up to the larger of 12 and three times the
      yield), since `ForServings` takes any number up to the cap.
    - Decide whether a stored line that fails `Validate` fails the build or is caught per line.
    - Owe the two-site test and the golden public output.
  - **PP4.15:** preview the same variants.
  - **Any later parser change:** the scaler reads lines with the current parser (other-amounts, read-back), so a parser
    change can move flags on published revisions, always toward showing as written. The scaling table and the parser
    corpus are the tripwire.
- **Not verified or left.**
  - Pinned limitations, documented in the table's header:
    - an item's words never agree in number (`1 eggs`, `2 onion`);
    - an abbreviation is never inflected (`1 lbs`);
    - a size written after the unit (`1 can (15 oz) black beans`) is flagged as another amount;
    - a line whose amount the parser does not read (`a large egg`, `pinch of salt`, `Juice of half a lemon`) is shown as
      written unflagged;
    - a whole number is shown with fraction characters even when the blogger wrote no fraction;
    - a tiny kitchen amount or yield shows `1/16`, which has no fraction character.
  - The scaling table has no thirds-producing factor (⅔×) or large custom servings (6×, 12×); the properties cover them.
  - `aspire run` was not restarted, because the user's own run is up. Nothing here changes a resource or the schema.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet format PantryPress.slnx --verify-no-changes`: clean.
  - `dotnet test PantryPress.slnx`: 3,240 passed, 0 failed (2,960 before).
  - Reviewers:
    - `architecture-reviewer`: no blockers or majors. Eight minors: six fixed, and the PP4.8 split and the PP7.11 notes are
      recorded above as hand-offs.
    - `test-gap-analyzer`: no blockers. Five majors, all fixed. Of eleven minors, most were added; the rest are recorded
      above.

### PP4.8 Unit and temperature conversion - done

```text
SCOPE: Implement US and metric conversion for volume, weight, and temperature, with a small density table
used only when known.
CONSTRAINT: RCP-005; recipes.md.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP4.8 delivery note (done 2026-11-10):*

- **What shipped.** Pure code in Recipes' `Business/`. No endpoint, facade, migration, or page data. The rules are in
  `recipes.md`, "Conversion (PP4.8)".
  - `RecipeConverter`:
    - `ConvertLine(line, factor, target)` gives a line in US or metric measures at any scale. It returns the same
      `ScaledIngredientLine` the scaler does, which gained `IsConverted`.
    - `ConvertStep(text, target)` converts a step's temperatures.
    - `RoundTemperature` rounds a converted temperature.
  - `UnitConversions`: each US and metric volume and weight unit's exact size in ml or g, from its legal definition.
  - `IngredientDensities`: twelve ingredients in grams per US cup, from King Arthur Baking's ingredient weight chart, every
    row read word for word on 2026-11-10. Butter is the exact half pound.
  - `TemperatureMentions` (internal): finds the temperatures in a text in one pass over the parser's tokens.
  - `ExactValue` (internal): an exact `BigInteger` fraction for the step between a scaled amount and its rounding, where a
    term times a unit's factor can pass 64 bits. `FriendlyRounding` gained an internal overload over it, and the public
    `Round` delegates to it, with the same results.
  - `RecipeScaler`'s private steps are now `internal` and shared: the PP4.7 hand-off. `UnitInflections` gained `IsWord`.
- **Owner-approved choices** (decision log, 2026-11-10):
  - The lists are code only, with no table or migration.
  - Volume and weight cross only through a density, matched on the folded item alone.
  - Teaspoons and tablespoons stay as written in metric.
  - PP4.7's rounding grids are reused unchanged.
  - Temperatures round to whole degrees, then to fives.
- **What differs from the plan.**
  - **The Fahrenheit threshold is 215, not 212.** 212 is not a multiple of five, so 212.4 °F would round to 210 while
    211.9 rounded to 212. A threshold on a multiple of five keeps rounding monotone, and 100 °C still shows 212 °F. The plan's
    example "238 °F is 114 °C" was wrong under the approved rule: 114.4 is past 100, so it rounds to 115.
  - **Temperatures in the rest of a line convert too** (`1 cup water, heated to 110°F` reads `235 milliliters water, heated
    to 43°C`), including on lines whose measure does not convert (`butter, softened to 65°F`). The plan named only the
    quantity and unit spans. Leaving them would have mixed systems in one line.
  - **A text's temperatures convert together or not at all.** One already in the target system, one joined to another
    number (`110°F/43°C`), one after a minus or a joined dash, or a range that would start below zero keeps them all as
    written. A single temperature below zero is written with a minus sign (`0°F` is `-18°C`). The property tests found the
    range case: `4-6°F` would have read `-16–-14°C`.
  - **An unparsed line is flagged in every converted variant, 1× included**, so a reader's toggle says which lines it could
    not convert. A line whose measure would convert but has another number is flagged too. Every other line not converted is
    exactly what `ScaleLine` shows.
  - **A size between the amount and a convertible unit** (`1 (8 oz) cup yogurt`) is flagged `other-amounts`.
  - **From `architecture-reviewer`** (no blockers; one major, fixed; seven minors, six fixed):
    - The major: code-only lists were called reference data, which `backend.md` defined as stored. `backend.md` now has the
      written exception, beside the `recipes.md` section and the decision-log row.
    - `UnscaledReason`'s doc now covers converted variants and the size case.
    - `IsRounded` is defined as being about the line's own amount only, which all three paths already did.
    - The shared unit map is now a `FrozenDictionary`, and `TemperatureMentions` reuses it.
    - A malformed `paramref` was fixed.
    - `FriendlyRounding`'s comment now says the term cap is an input contract.
    - The lists' docs say how a correction moves the version and when it reaches published pages.
    - Left by choice: unparsed lines are flagged at 1× in a converted variant (see above).
  - **From `test-gap-analyzer`** (no blockers; four majors, all fixed; twelve minors, ten fixed):
    - Temperatures after a measure whose scaled text changes length: new golden rows and a theory.
    - A property that a line's temperatures convert together or not at all.
    - `ExactValueTests`, worked by hand.
    - The read-back guards turned out to be unreachable; see "Not verified or left".
    - Minors added: the edges of temperature lines, ranges in steps (spaced dash, capital `To`, starting at exactly zero, the
      joined-dash pair), a temperature below zero in a line's tail, other amounts in the US direction, `IsWord`, a no-break
      space before the unit, stronger extreme-factor checks with a cap-sized line, `BigInteger.Log`/`Log10`/`Exp` in the
      floating-point scan, and the refusals of the internal helpers. The `MinusBefore` comment was corrected.
    - Not added: a line exactly on a unit threshold. No stored quantity can sit on one, because the factors' terms pass the
      stored cap (453.59237 g is past it), so `<` against `<=` cannot be observed.
- **Tests (in `PantryPress.Tests/Recipes/`).**
  - Golden table `Corpus/conversion.txt`: 109 real lines at metric 1×, metric 2×, US 1×, and US ½×, and 34 real steps in
    metric and US.
    - Every row was read and approved by hand before it was written; nothing rewrites the file.
    - The table reads alike under `tr-TR`, `ar-SA`, `fr-FR`, and the invariant culture.
    - It covers every target unit, both directions of a density, ranges with `to` and with a dash, the kept spoons,
      temperatures in lines and steps, and every reason to stay as written.
  - `RecipeConverterTests`:
    - unit choice either side of each threshold;
    - density hits and misses, and word and abbreviation styles;
    - ranges sharing one unit, and ranges collapsing;
    - converting before rounding (100 g butter halved is 3½ tbsp; rounding first would give ¼ cup);
    - spoons, lines that are the scaler's, other amounts, sizes, and unparsed lines;
    - temperature lines, temperatures within a line, and steps;
    - the rounding table, its monotonicity across both thresholds, and every spelling's counterpart;
    - refusals.
  - `RecipeConverterPropertyTests` (CsCheck, 20,000 cases each, over all three corpora, with generated steps):
    - deterministic, including at the extreme factors (10^6 and 10^-6) in both systems;
    - a line not converted is the scaler's, or is flagged as written;
    - a converted line reads back as what it shows, with no measure left in the other system but a metric spoon;
    - the blogger's words around the measure are kept;
    - each end is the exact conversion rounded once, worked out independently from the definitions;
    - temperature lines ignore the scale;
    - steps change only their temperatures, all of them, and converting them again changes nothing.
  - `ExactValueTests`: lowest terms, default zero, floors of negatives, arithmetic and comparison past 64 bits, the overflow
    and divide-by-zero refusals, and the wide rounding overload, with every answer worked by hand.
  - `UnitInflectionsTests`: `IsWord` for words and abbreviations, and every word alias of a convertible unit agrees in number.
  - `ConversionReferenceTests`:
    - each factor equals its definition, and exactly the convertible units have one;
    - each density is pinned;
    - spellings are folded, ASCII, unique, and never a unit spelling;
    - the folding rules.
  - Existing suites pass unchanged, so the scaler's refactor moved nothing: `scaling.txt`, the scaler's properties,
    `FriendlyRoundingTests`, and the floating-point scan, which now covers the new files.
  - Mutations confirmed caught: the 212 threshold, a range below zero allowed, a range starting at zero refused, spoons
    converting in metric, and temperatures after a measure dropped. A density read from the note cannot be written, since a
    stored line has no note.
  - Two-site test: not owed. The code is pure and adds no site data path.
- **Hand-offs.**
  - **PP7.11:**
    - Precompute three settings × the scale variants.
    - Map `IsConverted` beside PP4.7's fields into the new contract records.
    - Pin `UnscaledReason`'s names. They now also say why a line was not converted.
    - Convert steps with `ConvertStep`.
    - Decide whether page data records `UnitConversions.Version` and `IngredientDensities.Version`. The lists are not stored,
      so a correction reaches published recipes when their page data is next built, which is intended.
    - Decide whether to flag unparsed lines in the reader's own system at 1×; they are flagged in every converted variant
      today.
  - **PP4.15:** preview the same variants.
  - **A density table in SQL** comes with the first thing that stores a density's code, for example a blogger choosing the
    ingredient for a line.
- **Not verified or left.** Pinned limitations, in the table's header:
  - grams of an item with no density become ounces in US, however small (`5 g salt` is ⅛ oz, half of it 1/16 oz);
  - a size in a count line stays in its system (`1 (14 oz) can` in metric);
  - a temperature with no scale (`350 degrees`, `350F`) is no temperature;
  - a unit straight before a hyphen (`110°F-115°F`) does not end a word for the parser, so that step stays as written;
  - item words never change number (`1 cup flour` is `120 grams flour`).

  Also:
  - The three read-back guards (measure, temperature line, temperatures after a measure) are defensive. Deleting each one
    fails no test: nothing in the corpora or in 20,000 property cases each reaches them, because the converter writes the
    unit's spelling itself. The net is the property that every converted line reads back as exactly what it shows.
  - Every scaled line now rounds through `BigInteger` arithmetic. Results are unchanged; PP7.11 may want to measure the cost
    when it precomputes every variant.
  - `aspire run` was not restarted, because the user's own run is up; nothing here changes a resource or the schema.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet format PantryPress.slnx --verify-no-changes`: clean.
  - `dotnet test PantryPress.slnx`: 3,477 passed, 0 failed (3,240 before).
  - Reviewers: `architecture-reviewer` and `test-gap-analyzer`, as above.

### PP4.9 Time totals and nutrition arithmetic

```text
SCOPE: Compute total time and per-serving nutrition display from creator-entered values.
CONSTRAINT: RCP-001, RCP-006.
RESTRICTION: Never estimates nutrition.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP4.9 delivery note (2026-11-11):*

- **What shipped.** Pure code in Recipes' `Business/`. No endpoint, facade, migration, or page data. The rules are in
  `recipes.md`, "Times and nutrition (PP4.9)".
  - `RecipeTimes.From(prep, cook, additional)`: each time as entered, and the total as their sum. Never stored (PP4.3).
  - `RecipeDuration`: whole minutes up to `MaxTotalMinutes` (three times at the cap). It gives the parts (days, hours,
    minutes), the reader's text (`2 hr 20 min`, `1 day 3 hr`), and an ISO 8601 form in hours and minutes (`PT27H`).
  - `NutritionFacts.From(RecipeSnapshotNutrition)`: the serving size and only the nutrients entered, in label order. Each
    `NutritionFact` keeps the nutrient, its hundredths, the exact amount text, and the unit (`kcal`, `g`, `mg`).
  - `Nutrient` in `Contracts/`: the eleven nutrients in US label order, a future wire enum.
  - Both types are made only by their `From`: no public constructor, no setter, so a total cannot disagree with its times and
    facts cannot be out of order. `NutritionFacts` is equal by value, facts compared in order.
- **Owner-approved choices** (decision log, 2026-11-11):
  - A time entered as zero is entered: shown (`0 min`) and counted. None entered means no total.
  - Days from 24 hours (`1 day 3 hr`). ISO durations are hours and minutes only, because an ISO day is a calendar day.
  - No thousands separator in nutrition (`2300 mg`).
  - Display text is English in Business, as the scaler's unit words are.
- **What never happens** (RCP-006): nothing derived (no calories from macronutrients, no unsaturated fat from total fat),
  rounded, totalled for the recipe, or scaled. Nothing takes a yield or a factor, so every scaled variant shows the same facts.
- **What differs from the plan.**
  - **From `architecture-reviewer`** (no blockers; one major, fixed; six minors, five fixed, one recorded):
    - The major: both types were positional records, so a caller could build a total that is not the sum, or copy one with
      `with` and keep a stale total. Each now has a private constructor and get-only properties.
    - `NutritionFacts` compared its list by reference; it is now equal by value.
    - `RecipeDuration.MaxMinutes` was renamed `MaxTotalMinutes`, since `RecipeLimits.MaxMinutes` is per time.
    - A refusal's message is formatted with the invariant culture, so "no culture" holds on the bug path too.
    - Hand-offs recorded below.
    - Left: `RecipeTimes.From` is public over its stored minutes, and `NutritionFacts.From` is internal, because its input,
      `RecipeSnapshotNutrition`, is. Its callers (PP4.10, PP7.11, PP4.15) sit inside Recipes.
  - **From `test-gap-analyzer`** (no blockers; one major, fixed; four minors, three added, one owed):
    - The major was the same as the architecture major; tests now pin that neither type has a public constructor or setter.
    - `RecipeSnapshotTests.A_frozen_recipe_reads_its_times_and_nutrition`: a revision's times and nutrition read through the
      JSON round trip, and a time entered as zero stays entered through the freeze.
    - Value equality is pinned, including as a property.
    - A new scan, `Recipe_business_code_reads_no_clock_or_current_culture`, with its own self-tests, keeps Recipes' Business
      from reading a clock or the current culture. A time passed in as a value (`RecipeRevisionRules`' `now`) is allowed.
    - Owed by PP7.11: pin `Nutrient`'s kebab-case wire names.
- **Tests (in `PantryPress.Tests/Recipes/`).**
  - `RecipeTimesTests`: every mix of empty, zero, and entered times; the edges where a part appears or carries (0, 1, 59, 60,
    61, 1,439, 1,440, 1,441, 2,880, and the largest total); ISO forms; refusals with their parameter names; five cultures.
  - `RecipeTimesPropertyTests` (CsCheck, 20,000 cases each): the total is the sum of what was entered; the parts add back; the
    text, read by its own grammar, is the length; the ISO form, read by `XmlConvert`, is the length.
  - `NutritionFactsTests`: label order, each column to its own nutrient, zero shown and empty left out, nothing derived,
    serving size alone is no panel, the serving size passed on unchanged, every amount edge up to 9,999,999.99, refusals,
    five cultures, the enum pinned, and the enum tied to the snapshot's columns and their units.
  - `NutritionFactsPropertyTests` (CsCheck, 20,000 cases each): the facts are exactly the values entered; each amount reads
    back exactly with the framework's own decimal reader; the same nutrition gives equal facts.
  - Mutations confirmed caught: a time dropped from the total, zero read as empty, days never shown, ISO carrying days, a
    trailing zero kept, a zero nutrient dropped, two fat columns swapped, and a wrong unit.
  - Two-site test: not owed. The code is pure and adds no site data path (both reviewers agree). The first consumer that reads
    a revision for a site owes it.
- **Hand-offs.**
  - **PP4.10:**
    - Write `calories` in schema.org's form (Google's examples say `270 calories`) from the nutrient and its amount. Don't
      reuse `NutritionFact.Text`, which is the card's `kcal`.
    - Decide whether a time entered as zero is emitted (`cookTime: PT0M`) or left out.
    - A total can come from the additional time alone. Google wants `totalTime`, or both `prepTime` and `cookTime`, so the
      missing-fields report should say which is missing.
  - **PP7.11:** carry `Nutrient` as kebab-case and pin the names in a contract test; carry the facts and times as contract
    records, since Contracts may not name Business types.
  - **PP7.7:** the labels ("Prep", "Total", the blogger's additional-time label, each nutrient's name), the panel's heading, and
    the disclaimer copy. Show the panel only when `HasNutrition`, and always with the disclaimer.
  - **PP4.15:** preview the same times and facts.
- **Not verified or left.**
  - The 31 `RecipeRevisionsFacadeTests`, and every other test that needs the SQL container, could not run: Docker Desktop was
    not running. Nothing in this change reaches them.
  - `aspire run` was not restarted, because the user's own run is up; nothing here changes a resource or the schema.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors.
  - `dotnet format PantryPress.slnx --verify-no-changes`: clean.
  - `dotnet test` over every test that runs without a container: passing.
  - Reviewers: `architecture-reviewer` and `test-gap-analyzer`, as above.

### PP4.10 Recipe JSON-LD generator - done

```text
SCOPE: Implement deterministic schema.org Recipe JSON-LD from a published recipe revision, with a
missing-required-fields report.
CONSTRAINT: RCP-008; recipes.md.
RESTRICTION: No inferred facts, ratings, or nutrition.
BEHAVIOR: Verify the current schema vocabulary, plan, wait for approval, implement with golden tests.
```

*PP4.10 delivery note (2026-11-14):*

- **Vocabulary verified (2026-11-14).**
  - schema.org V30.1 (2026-09-16): every `Recipe` property used is current, and `recipeIngredient` supersedes
    `ingredients`. `NutritionInformation`'s names match `Nutrient`. `RestrictedDiet` still has exactly the 11 members
    `Diets` maps to.
  - Google's recipe guidance: required `name` and `image`; nutrition needs `recipeYield`; `totalTime` or both `prepTime`
    and `cookTime`; no keyword repeating a category or cuisine.
  - Google's video guidance: a `VideoObject` requires `name`, `thumbnailUrl`, and `uploadDate`.
- **What shipped.** Pure code in Recipes' `Business/` and one contract. No endpoint, facade, migration, or page data. The
  rules are in `recipes.md`, "JSON-LD (PP4.10)".
  - `RecipeJsonLd.Write(snapshot, context)` gives the compact JSON-LD and the issues, in enum order.
  - `RecipeJsonLdContext` and `RecipeJsonLdAuthor` carry what a revision does not hold: page address, images, author,
    and publish date. Each address must be lower-case `https://` with RFC 3986 characters only and no user-info. The
    date must be UTC.
  - `Contracts/RecipeJsonLdIssue.cs`: 16 issues with pinned kebab-case names, and `RecipeJsonLdSeverity`
    (`Required`, `Recommended`) through `RecipeJsonLdIssues.SeverityOf`. Severity is part of the contract, because the
    preview and the readiness check outside this module will rank by it.
- **Owner-approved choices** (decision log, 2026-11-14):
  - A time entered as zero is written (`PT0M`).
  - A video address alone is left out and reported (`video-not-described`).
  - A keyword repeating the recipe's course or cuisine is left out (ASCII letters folded, white space at the ends
    ignored).
  - No step `url` or `name`.
- **What differs from the plan.**
  - Golden inputs are C# cases (`RecipeJsonLdCases`) whose lines go through the real parser, not hand-written snapshot
    JSON. The generator reads only a line's text.
  - A property test instead runs every generated recipe through `RecipeSnapshotJson` write and read, and requires
    identical bytes.
  - Each case is one `<case>.approved.txt`: the report, then the JSON-LD indented to be read. A test proves the compact
    bytes are that JSON with its layout removed.
  - The planned `prep-or-cook-time-missing` is two issues, `prep-time-missing` and `cook-time-missing`, so the report
    says which is missing (the PP4.9 hand-off).
  - The keyword comparison also ignores white space at the ends, after `"Italian "` slipped past it.
- **From `public-site-reviewer`** (no blockers):
  - One major, fixed: nutrition with no yield was written. Google requires the yield beside nutrition, so the whole
    recipe would lose its rich result. Nutrition is now withheld until a yield exists, and
    `yield-missing-for-nutrition` asks for one. The `nutrition-without-yield` golden was edited by hand.
  - Minors fixed:
    - the encoder is named (`JavaScriptEncoder.Default`);
    - a blank title throws, since the table refuses one;
    - the address check refuses user-info and non-RFC 3986 characters, replacing a check that did nothing;
    - the ratings wording now matches PP12.8, which adds `aggregateRating` inside the Recipe.
  - Minors recorded:
    - The yield is the card's fraction text (`1½`, `2–3 loaves`), not a bare number. Whether Google reads it is for
      RND-005's Rich Results test.
    - A comma inside a keyword reads as two keywords, and repeats are kept. Both are written exactly, and both are pinned
      by a test.
    - There is no `@id` for PP7.10's graph. PP7.10 decides whether to add `{url}#recipe` or a graph-member form.
    - Mixed `HowToStep` and `HowToSection` lists are valid schema.org. RND-005's Rich Results test should confirm Google
      reads them.
- **From `architecture-reviewer`** (no blockers or majors):
  - Fixed: the weak determinism property (it compared shared lists) is replaced by the stored-revision round trip.
  - Recorded: severity stays in `Contracts/`, as above.
  - Recorded: the yield text and the recipe card (PP7.7) must share one formatter, with a test pinning them.
  - Recorded: wire names are pinned with the tests' kebab helper. PP7.11 pins them through the API's serializer when
    page data carries them.
- **From `test-gap-analyzer`** (no blockers): four majors fixed.
  - Every issue is now a property law, and so is issue order.
  - Zero calories is written and not reported.
  - The context is generated too: an author named in any words, and every part optional. `>` is asserted absent.
  - A stored-revision round trip.
  - Minors fixed:
    - address edge cases;
    - a null image;
    - the images list is copied;
    - groups with no lines;
    - headings appear nowhere;
    - no internal id is written (property);
    - out-of-range enums;
    - diet members unique;
    - keyword commas, repeats, and Unicode white space.
  - Not changed: steps and lines are written as stored, because the tables refuse blank ones (`CK_RecipeSteps_Text`,
    `CK_RecipeIngredients_OriginalText`).
- **Two-site test:** not owed. The code is pure and adds no site data path (all three reviewers agree).
- **Hand-offs.**
  - **PP7.11:**
    - Reach the generator through a Recipes contract that answers a contract record (JSON plus issues).
    - Build only from published revisions (PP-D04); the generator cannot tell them from drafts.
    - Fill the context from the post, its media (16x9, 4x3, 1x1), and the site.
    - Owes a two-site test that every address in the JSON-LD is on the site being built.
  - **PP7.10:** Rich Results validation (RND-005), the `@id` and graph decision, and a test that every card style gives the
    same JSON-LD (THM-009).
  - **PP12.8:** add `aggregateRating` through a typed context input, from approved ratings only.
  - **PP4.15 and POST-006:** word the issues in plain language, and rank them by severity.
- **Not verified or left.**
  - **Restore failure:** NuGet now reports a high-severity advisory against `Aspire.Hosting` 13.6.4
    (GHSA-f7vh-h5g3-7jrh). With warnings as errors, restore fails. Every build and test here ran with
    `-p:WarningsNotAsErrors=NU1903`, a command-line switch only; nothing committed changes it. Upgrading Aspire is a
    separate decision.
  - **Four whole-system hosting tests failed:** `AdminAppTests`, `DataResourceTests`, `ProjectHealthTests`, and
    `AccountEmailEndToEndTests`. Each timed out waiting for the Angular `admin` resource to start. Nothing here touches a
    resource, a host, or the front end.
  - **Rich Results Test:** not run. It is RND-005's, at page level (PP7.10).
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 errors. The only warnings are the 8 NU1903 advisories.
  - `dotnet format PantryPress.slnx --verify-no-changes`: clean.
  - `dotnet test PantryPress.slnx`: 3,727 passed, and 4 failed (the hosting tests above).
    - The SQL container tests ran and passed.
    - The 141 JSON-LD tests all pass: 18 golden cases, unit tests, five cultures, and seven CsCheck properties at 5,000
      cases each.
  - Reviewers: `architecture-reviewer`, `public-site-reviewer`, and `test-gap-analyzer`, as above.

### PP4.11a Recipe library columns - done

```text
SCOPE: Add the archived state and the recipe's maker to Recipes, and the library's index, for PP4.11.
CONSTRAINT: RCP-001, RCP-007, SITE-010; Templates C and K.
BEHAVIOR: Split from PP4.11 (owner-approved, 2026-11-14): archive had no state to hold, and one seam per prompt.
```

*PP4.11a delivery note (done 2026-11-14):*

- **What shipped.** Migration `RecipeLibrary` (`20261114110414`). It is additive only and fills in nothing.
  - `Recipes.ArchivedAt`: a nullable `datetimeoffset`. A recipe with a revision is never deleted (PP4.4), so archiving is
    how one leaves the library. A check keeps it no earlier than `CreatedAt`.
  - `Recipes.CreatedByAccountId`: a nullable `uniqueidentifier`, with no foreign key, since a module never names another
    module's entities. Null means no person made the recipe (the publishing API, an import).
  - `IX_Recipes_Library (SiteId, UpdatedAt, Id)`.
  - Neither column is frozen into a revision. The snapshot's not-frozen list says so.
  - The rollback refuses (51015, under `TABLOCKX, HOLDLOCK`) while any recipe is archived or has a maker.
  - Module edge Recipes → Accounts, Sites (`ModuleBoundaryTests`), with its reason.
- **Tests.** Model tests for the index and the two columns. Schema tests for the check and for each of the rollback
  guard's three cases. The migration list.
- **From Template K review** (`architecture-reviewer`; no blockers):
  - The major is fixed: account erasure now owes clearing `CreatedByAccountId`, a hand-off written under PP19.11a.
  - Recorded rather than changed:
    - No `INCLUDE` on the library index, because Domain does not reference the SQL Server provider.
    - "Set once" for the maker is enforced by the facade, and PP4.11's tests pin it; no trigger.
    - Archiving does not move `UpdatedAt` (PP4.11), so there is no `ArchivedAt <= UpdatedAt` check.
- **Verification.** Build clean; 288 focused tests passed, SQL included. The full suite ran with PP4.11, below.

### PP4.11 Recipe CRUD endpoints - done

```text
SCOPE: Add create, read, update draft, list, archive, and duplicate recipe endpoints.
CONSTRAINT: RCP-001, RCP-007; Template B.
BEHAVIOR: Plan, wait for approval, implement with two-site tests.
```

*PP4.11 delivery note (done 2026-11-14):*

- **What shipped.** Seven routes under `/api/v1/sites/{siteSlug}/recipes`, all `SiteAuthor`. The rules are in
  `recipes.md`, "Recipe routes (PP4.11)".
  - The routes:
    - create (`POST`, 201) and list (`GET`);
    - `/{recipeId:guid}`: read, save the working copy (`PUT`), archive, restore, and duplicate (201);
    - every write is `[Idempotent]`.
  - The seam: Controller → `IRecipesFacade` → `RecipeEditor` and `RecipeDetails` (Business) → `RecipesDataLayer` →
    `RecipeRepository`.
  - New in Business: `RecipeText`, `RecipeVideoHosts`, `RecipeListCursor`, `RecipeVersion`.
  - New codes: `recipe-not-yours` (403) and `recipe-archived` (409).
  - Rate limits per account: recipe reads 120, saves 120, and creates 30 a minute. `SiteLookupsPerAccountPerMinute` went
    from 300 to 600.
- **Owner-approved choices** (2026-11-14):
  - The split into PP4.11a.
  - An Author changes only recipes they made; any member reads, lists, and duplicates.
  - The video hosts: YouTube and Vimeo.
  - Restore as well as archive.
  - Empty groups are stored (the PP4.6 hand-off).
  - The caps: 20 groups and 200 lines; 20 groups and 100 steps; 30, 20, and 20 for equipment, notes, and keywords;
    5 courses and 5 cuisines.
- **Hand-offs closed:**
  - PP4.3:
    - two-site tests;
    - `UpdatedAt` moves on every change to a part;
    - validators for counts, video hosts, text that is only tabs or line breaks, and a third decimal place.
  - PP4.4:
    - every write takes `FindLockedAsync`;
    - ill-formed UTF-16 is a field error;
    - indistinguishable answers, the cross accounts, and the site-id binding check (no route binds one).
  - PP4.5: lines stored as the parser reads them.
  - PP4.6:
    - lines read again on the server;
    - the empty-group decision;
    - the paste versus cap note (to PP4.14);
    - `{recipeId:guid}`.
- **What differs from the plan.**
  - The save body is `{version, content}`. A field named `recipe` read as the root type to the boundary scan.
  - `RecipeIngredient.GroupId` and `RecipeStep.GroupId` became settable, so a line or step keeps its id when it moves
    between groups of the same recipe.
  - Nutrition is answered in its shortest form (`410.5`, never the column's `410.50`). The tests found that a save and a
    read disagreed.
  - The nutrition mapping moved to `Repositories/RecipeNutritionColumns`. It is the written exception: no EF Core, but it
    is about the columns.
  - **From review** (no blockers from any reviewer):
    - All four reviewers found the same bug: create took part ids from its caller as keys. Posting back a recipe read on
      the site gave a 500, and another site's ids gave twin ids. Create now refuses any part id at its path.
    - `api-contract-checker`:
      - The PUT description promised retries were safe without a key, but a save that added a part is not. It now says
        to send a key; a test pins the replay and the 409.
      - A huge nutrition amount overflowed into a 500. The range is now checked first.
      - Minors fixed:
        - `auth.md` now says 600;
        - the rate-limit sum comment;
        - the list's and the PUT's 400 descriptions.
    - `site-isolation-auditor` and `architecture-reviewer`:
      - The read-path check for the list's raw query was missing. It is added, with and without a cursor, library and
        archived, and with a same-id twin on the other site.
      - Staging is closed to the working copy's rows, so a revision is never staged past its own repository.
      - The version's encoding and decoding are now one Business type.
      - The rule that Business mutates untracked rows only is written down.
    - `test-gap-analyzer`, all added:
      - a commit that landed but lost its answer (create, duplicate, save);
      - keyset ties under a fixed clock;
      - a 22-case theory showing that each field alone moves the version, is kept, and refuses a stale freeze;
      - duplicate fidelity;
      - each nutrient in its own column;
      - empty groups;
      - the order of the checks;
      - an Author archiving and restoring their own recipe;
      - the archived list across sites;
      - one rate-limit bucket per account across sites;
      - broken text at every field;
      - acceptance at every limit;
      - the remaining caps.
- **Not verified or left.**
  - A read takes the recipe's update lock, so two reads of one recipe wait for each other. A lock-free consistent read
    needs `ALLOW_SNAPSHOT_ISOLATION`, a MigrationService change, if it ever matters.
  - The convention's 422 `idempotency-key-reused` has no description on any route. This predates PP4.11, so it is left
    for the contract work.
  - A recipe at every limit, in text that is all non-ASCII, can exceed the gateway's 1 MiB body cap. That save is
    refused whole (413).
  - Nothing checks whether a published post still uses a recipe before it is archived. That belongs with posts (PP5).
  - `aspire run` was not restarted, because the user's own run is up. The migration job applies `RecipeLibrary` when it
    next runs.
- **Hand-offs.**
  - **PP4.12 and PP4.13:**
    - send an `Idempotency-Key` with every save, and renew it after a refusal the person can fix;
    - send back `version` from each answer;
    - show `canEdit`;
    - library filters owe a read-path check on the `(SiteId, Code)` indexes (the PP4.3 hand-off).
  - **PP4.14:** a pasted step list can propose up to 200 steps, but a recipe holds 100, so say so; a new part's id comes
    from the answer.
  - **PP5:** decide what archiving a recipe that a published post shows means (RCP-009).
  - **PP19.11a:** clear `CreatedByAccountId` on erasure (written under that prompt).
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 errors.
  - `dotnet format --verify-no-changes --no-restore`: clean. Restore still needs `-p:WarningsNotAsErrors=NU1903` (the
    PP4.10 note).
  - `dotnet test PantryPress.slnx`: 3,932 passed and 1 failed, of 3,933 (2,960 before PP4.7; 3,727 at PP4.10).
    - The SQL container tests ran and passed.
    - The one failure is `AdminAppTests`, the whole-system hosting test that times out waiting for the Angular `admin`
      resource (the PP4.10 note). Nothing here touches a resource or the front end.
    - One earlier run failed every SQL-backed test in 1 ms, because the shared database fixture did not start. Those
      tests passed when run again.
  - Reviewers: `api-contract-checker`, `site-isolation-auditor`, `test-gap-analyzer`, and `architecture-reviewer`, as above.

### PP4.12 Recipe API service and library screen - done

Split at planning (owner decision, one seam per prompt): the list had no search or filters and no route named the
vocabulary, so the server work is PP4.12a and the client and screen PP4.12b.

#### PP4.12a Recipe library search, filters, and vocabulary - done

```text
SCOPE: Add title search and course, cuisine, and diet filters to the recipe list, with a cursor bound to its
filters, and a read-only route for the recipe vocabulary.
CONSTRAINT: RCP-001; Template B; api-contract.md, tenancy.md.
UTILIZATION: add-endpoint; api-contract-checker, site-isolation-auditor, architecture-reviewer.
BEHAVIOR: Implement with two-site read-path tests (the PP4.11 hand-off on the (SiteId, Code) indexes).
```

*PP4.12a delivery note (done 2026-11-14):*

- **What shipped.** No migration: the `(SiteId, Code)` indexes and keys were already there (PP4.3).
  - `GET …/recipes` takes `search`, `course`, `cuisine`, and `diet`, combined (`RecipeListFilter` in Business).
    - The search is text the title contains, as typed, under `Latin1_General_100_CI_AI` whatever the database default,
      with LIKE's wildcards escaped (`RecipeRepository.ContainsPattern`). It is at most 100 characters once trimmed;
      blank is none.
    - Each code is one vocabulary code, exactly, as an `EXISTS` on its join table, correlated on the site and the recipe.
  - The cursor carries an eight-byte fingerprint of the filter, so one used under another list is `validation-failed`
    at `cursor`. Cursors issued before this read as invalid too (decision log; admin v1 is pre-release).
  - `GET …/recipes/vocabulary` (`SiteAuthor`, the read limit) answers every course, cuisine, diet, and allergen as
    `{code, name}` from the code lists (`RecipeDetails.Vocabulary`).
  - `ListRecipesQuery` names its codes `CourseCode`, `CuisineCode`, and `DietCode`, because `ModuleBoundaryTests` reads
    `Course` in a contract as the root entity; the wire names stay `course`, `cuisine`, and `diet`.
- **Reviews, all resolved:**
  - `architecture-reviewer`: LIKE syntax moved from Business to the repository; the vocabulary mapping moved from the
    facade to `RecipeDetails`; the facade now throws on a cursor the validator should have refused.
  - `site-isolation-auditor`: added a twin test (B holds A's very recipe id filed under other codes; as A each of B's
    codes finds nothing), and the refusal loop now sends a foreign cursor and a 101-character search as a stranger, a
    member suspended on A, A's suspended member, and B's Owner. The index comment was corrected: the `EXISTS` seeks the
    join table's key.
  - `api-contract-checker`: the search is described as text as typed, not words; the decision-log row and `recipes.md`
    were added.
- **Left, as reviewed.**
  - The cursor binds the search as sent, so changing only its case between pages restarts the list. That is safe and
    matches the description.
  - The vocabulary carries no cache headers.
  - Search is one run of text; full-text search is later work.
- **Hand-offs.**
  - **PP4.13 and PP4.14:** the vocabulary route names the words the editor's course, cuisine, diet, and allergen pickers
    offer.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 errors. Restore still needs `-p:WarningsNotAsErrors=NU1903` (the PP4.10 note).
  - `dotnet format --verify-no-changes --no-restore`: clean.
  - `dotnet test PantryPress.slnx`: 3,966 passed and 2 failed, of 3,968.
    - `ApiServiceHostTests`' pinned path list lacked the vocabulary route. It was added, and that class then passed (9
      of 9).
    - The other failure is the known `AdminAppTests` timeout (the PP4.10 note).
  - The focused recipe, contract, and boundary suites were run again after the review fixes and passed (399).

#### PP4.12b Recipe API client and library screen - done

```text
SCOPE: Add the typed recipes API client and a recipe library screen with search, filters, archive, and restore.
CONSTRAINT: Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP4.12b delivery note (done 2026-11-14):*

- **What shipped.**
  - `core/recipes/recipes-client.ts`: one typed method per recipe route (list, vocabulary, get, create, update, archive,
    restore, duplicate). Every answer is checked field by field, the parse-problem codes and timestamps included. Every
    write takes the caller's `Idempotency-Key`. The list sends its seven named parameters only.
  - `features/recipes/recipe-library.ts` at `/dashboard/sites/{siteSlug}/recipes`, and "Recipes" in `SITE_SECTIONS`.
    - Library and Archived tabs, a title search, and course, cuisine, and diet selects. All of them live in the address
      (`?q=&course=&cuisine=&diet=&archived=true`); the page does not.
    - Each row shows its title and "Edited" date in the site's locale and time zone. A row the caller may change has an
      Archive or Restore button (quiet); one they may only read says "View only".
    - Archiving offers Undo, and each press gets its own key.
    - States: loading, three empty states, error with Try again, filters unavailable (search still works), and a refused
      search or filter shown in the API's words with Clear.
    - A refused cursor restarts at page one, and a 401 goes to sign in with `next`.
  - `dashboard-shell.ts`: a navigation that changes only the query no longer moves focus to the `h1`.
- **Reviews.**
  - `design-review`. One blocker, B1: focus jumped to the `h1` on every search, filter, or tab change, which broke the
    tabs pattern and made a select navigate (2.4.3, 3.2.2). It is fixed in the shell, and both specs and Playwright now
    check that focus stays put. Also fixed:
    - M1: the reload after an archive says no count, so it never talks over the toast and its Undo.
    - M2 and M3: Try again on the filters notice, and Clear, now move focus to the list first.
    - M4: a later page that empties steps back a page.
    - m1: the route has no static title, so the title keeps the site's name.
    - m2: rows use `--line-subtle`.
    - m3: the row actions are quiet buttons.
    - m6: the search hint now says "Searches recipe titles."
  - `api-contract-checker`. No blockers. Fixed: the list's parameters are allow-listed, `IngredientParseProblem` is a closed
    union, timestamps are checked, and the `get` comment now says a non-GUID id is the plain 404 `not-found`.
- **Not done, as reviewed.**
  - No "New recipe" action, and titles are plain text, until the editor exists (PP4.13, design m4).
  - A refused filter's message is not tied to its control (m5), because the search field has no error slot.
  - "View only" says no reason (m6).
  - Switching tabs does not announce the new count (m7).
  - The readers do not check that a line's status and parsed parts agree, that a range rises, or that amounts are in
    bounds (contract minors 2 to 4): the server guarantees each.
- **Hand-offs.**
  - **PP4.13:** add "New recipe" to the page header and the empty library, link each title to the editor, and treat
    `recipe-not-found` and `not-found` alike when an address names a recipe.
- **Verification.**
  - `npm run lint`: clean.
  - `npm test`: ui 176, admin 308 (after the review fixes), site 1, all passed.
  - `ng build pantrypress-admin` and `check:admin-build`: 7 documents, no inline script.
  - `npx playwright test`:
    - Before the review fixes, all 192 passed.
    - After them, 189 passed and 3 failed: this flow's toast locator also matched the announcer once M1 stopped the count
      from replacing it. With the locator scoped to the Notifications region, this flow passed 12 of 12 in Chromium,
      Firefox, and WebKit. The other suites were not run again after that one-line change.
  - The local `node_modules` was damaged (`@angular-devkit/core` had lost its `.js` files) and was restored with `npm ci`.
    Playwright's browsers were installed for this version.

### PP4.13 Recipe editor: details, times, and yield - done

```text
SCOPE: Add the recipe editor shell with autosave and the details, times, and yield sections.
CONSTRAINT: RCP-001, PNFR-007; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP4.13 delivery note (done 2026-11-14):*

- **Owner-approved choices** (2026-11-14):
  - **Details** holds title, summary, and the course, cuisine, and diet chips. Allergens, keywords (separated by commas),
    and video are behind a "More details" disclosure.
  - Equipment, notes, and nutrition wait for a later slice, called PP4.13a here.
  - Unsaved text is kept in local storage, and signing out clears it.
  - A read-only "Total time" line is shown.
- **What shipped.** There are no server changes; the routes and contracts are PP4.11's.
  - **The screen.** `features/recipes/recipe-editor.*` serves `/dashboard/sites/{siteSlug}/recipes/{id}`, and `…/new` too.
    - Both use one route, so the screen stays the same when a new recipe gets its id.
    - The sections are Details, Times, and Yield, each a card with an `h2`.
  - **Saving.** There is no Save button; the header's `pp-save-status` says where saving stands.
  - **Times.** Each time is hours and minutes inside a `pp-fieldset`, with one error for both boxes. A box left empty is
    "not entered"; `0` counts as entered.
  - **Yield.** "Makes", "Up to", and "Of what".
    - `recipe-amount.ts` reads `8`, `1.5`, `1 1/2`, `1½`, and `½` into exact fractions. It is a format only: ranges and
      bounds are the server's to judge.
  - **Autosave (PNFR-007), `recipe-autosave.ts`.**
    - It saves 1.5 s after a pause, with one save in flight at a time.
    - Every edit goes to `RecipeDrafts` at once. A draft is filed by account, site slug, and recipe (or `new`), and is
      cleared when the server has it.
    - A save that got no answer is sent again exactly (key, version, and body) before anything newer. "No answer" means
      status 0, 408, 5xx, 429 with `Retry-After`, or `idempotency-key-in-use`. The backoff is 2, 4, 8, 15, then 30 s,
      and the save goes at once when the browser comes back online.
    - A save that still has no answer survives a reload. One older than 23 hours is let go, and the person is told,
      because the server's memory of its key is 24 hours.
    - Every other answer ends that key; the next save gets a new one.
    - `recipe-changed`, and a 400 naming only parts the recipe no longer has, stop saving. The person then chooses "Keep
      my changes" (their edited groups over the newer copy) or "Use the newer copy", which can be undone.
    - `recipe-archived` offers Restore.
    - `recipe-not-yours` makes the screen read-only. The text is kept on screen so the person can copy it, and "Show the
      recipe as it is" sets it aside (also undoable).
    - A new recipe is created by its first save that has a title, under a key kept in its draft. Its address then
      changes with `SAME_SCREEN_STATE`, so focus stays where the person is typing. "Start a blank recipe" drops the
      answer to any create already on its way, and can be undone.
  - **Library (the PP4.12b hand-off).** "New recipe" is in the header and in the empty library, and every title links to
    the editor. `recipe-not-found`, `not-found`, and `site-not-found` are one "We couldn't find that recipe".
  - **`@pantrypress/ui`.**
    - New: `PpSaveStatus`. It is not a live region; it speaks through the announcer only when trouble starts and when it
      ends.
    - New: `PpFieldset`.
    - `PpChipGroup` takes an `error` (the `PpRadioGroup` pattern).
    - All three are in the showcase.
  - **Shell and account menu.** The shell leaves focus alone on a `SAME_SCREEN_STATE` navigation. Signing out clears
    every draft, and no draft is written after that.
  - **Rule.** `frontend.md` has a new "Autosave" paragraph.
- **Reviews.** There were no blockers; everything below was fixed.
  - `design-review`:
    - M1: "More details" no longer closes when its error clears.
    - M2: read-only and "gone" now say the text can't be saved and keep it on screen to copy. M3: they use `readonly`,
      not `disabled`; only the chips are disabled.
    - M4: one error per time, linked to both boxes. m4: each box is named "Prep time, hours" and so on.
    - M5: chip errors now sit inside their group.
    - M6: every discard can be undone.
    - M7: Start over during a create.
    - m1: no draft is written after sign-out. m2: the two lines are spoken as separate sentences. m3: the "We kept…"
      offer appears only when nothing sends by itself.
    - m5: wording for errors this screen can't fix. m6: "Changes not saved yet". m7: no account means no editor.
    - m8: axe now checks the error, retrying, conflict, and read-only states.
  - `api-contract-checker`:
    - Major 1: same as M7.
    - Major 2: what counts as edited is now measured against the server's answer, not the form at sending time.
    - Minors 1–7: stale saves, a late create after leaving, a missing part treated as a change, 408, keywords that
      contain commas kept as one, Start over status, and `site-not-found` on load.
- **Not done, as reviewed.**
  - Signing out with a save still waiting asks nothing. The draft is cleared as approved; a warning would need the menu
    to know about the editor.
  - A replayed answer after another tab moved the recipe shows the older copy until the next save gets 409. The
    `Idempotent-Replayed` header is not read.
  - A draft for a recipe that is gone at load is removed, since it can never be shown or saved.
  - Equipment, notes, and nutrition belong to PP4.13a. Until PP4.14, an error about a part this screen doesn't show can
    only be fixed by reloading.
- **Hand-offs.**
  - **PP4.14:** add the ingredient and step sections to this page and this autosave. Add their groups to
    `RecipeFieldGroup`, and their error paths to `placeErrors`.
  - **PP4.13a:** equipment, notes, and nutrition, the same way.
  - **PP5 and PP10:** reuse `RecipeAutosave`'s shape for posts and the studio.
- **Verification.**
  - `npm run lint`: clean.
  - `npm test`: ui 184 and admin 442 passed. The site suite was not run, because nothing in it changed.
  - `ng build pantrypress-ui`, `ng build pantrypress-admin`, `check:admin-build` (7 documents, no inline script), and
    `ng build pantrypress-site` all succeeded.
  - `npx playwright test`:
    - First run, before the review fixes: 213 of 213 passed.
    - After the fixes: the editor flow passed 27 of 27 in Chromium, Firefox, and WebKit.
    - First full run after the fixes: 218 passed and 1 failed. The failure was the showcase's axe pass over "the list's
      other states", dark panel, in Chromium; the reason was not captured. It passed 6 of 6 run alone. The showcase
      suite then passed 81 of 81, and a second full run passed 219 of 219. It is recorded as a flake under full
      parallel load, likely its time limit, since the showcase gained two specimens.
  - There was no .NET change, so `dotnet build` and `dotnet test` were not run.

### PP4.13a Recipe editor: equipment, notes, and nutrition - done

```text
SCOPE: Add the equipment, notes, and nutrition-per-serving sections to the recipe editor, on its autosave.
CONSTRAINT: RCP-001, RCP-006, PNFR-007; Template H; frontend.md "Autosave". Named by PP4.13; owed by the PP4.16 audit.
RESTRICTION: No server change: the routes, limits, and refusals are PP4.11's. Nutrition is only what the blogger types:
nothing estimated, derived, totalled, or rounded on screen (RCP-006). The screen reads a number's form only; ranges,
decimal places, lengths, and counts are the server's to judge.
UTILIZATION: add-admin-component; design-review and api-contract-checker.
BEHAVIOR: Implement with component, form, autosave, and Playwright tests, axe in both modes; review and report.
```

*PP4.13a delivery note (done 2026-11-26):* written from the PP4.16 audit's high finding 3, on the owner's request to
write the prompt and implement it in one go. There was no separate plan-and-approval stop, so the choices below are the
defaults this prompt took, open for the owner to change.

- **Choices taken** (owner to confirm):
  - Equipment is one box, a piece on each line, as keywords are one box separated by commas.
  - Notes are a box each, because a note may run to several lines, with the same Move up, Move down, Remove, Alt+Up and
    Alt+Down, and Undo as an ingredient line (PP4.14).
  - Nutrition per serving sits behind a disclosure ("Enter it per serving") under its own heading. It opens on a recipe
    that has nutrition or when an error lands inside, and only the person closes it, as "More details" (PP4.13) works.
    The copy: "Readers see only what you enter here, for one serving. PantryPress never works out nutrition for you."
  - Order: Ingredients, Steps, Equipment and notes, Nutrition, then the preview.
- **What shipped.** There are no server changes; the routes, limits, and refusals are PP4.11's.
  - **`recipe-form.ts`:**
    - `RecipeFields` gains `equipment` (text), `notes` (one string per box), and `nutrition` (`NutritionText`: the
      serving size and 11 amounts, each as typed).
    - `RecipeFieldGroup` gains `equipment`, `notes`, and `nutrition`, each kept or given up whole for "Keep my changes".
    - `readFields` sends every part as the form holds it: a save from this screen no longer echoes the server's
      equipment, notes, and nutrition unseen.
      - Text is sent as typed. An empty line or note box (white space or format characters only, as `RecipeText`
        counts them) is none.
      - An amount is read for its form only: a plain number, with a minus sign let through so the server states its
        range. Otherwise it is "Enter a number, like 12 or 4.5."
      - An amount whose digits a JavaScript number cannot keep (past about 16 significant digits) is refused rather than
        sent rounded.
      - Every box empty is no nutrition, as the server answers.
    - `restoreFields` reads a draft kept before PP4.13a with the recipe's own three parts.
    - `placeErrors(errors, fields)` places each error where it belongs:
      - `notes[i]` on the box it names among those with words in;
      - `equipment[i]` on the box, quoting the line;
      - `nutrition.<name>` on its own box.
      - None reaches the "Something else needs fixing" notice.
  - **`RecipeNotes`** (`recipe-notes.ts`), new:
    - Add a note, up to `NOTE_LIMITS` (20 notes of 2,000 characters), with focus in the new box.
    - Moves and removals follow PP4.14's focus and announcement rules. The shortcuts are named on screen once there are
      two notes.
    - An Undo belongs to its recipe (the editor's autosave, `scope`). It is taken down on leaving the recipe or the
      page, and at the limit it stays offered rather than lose the note.
  - **The editor:** the form's `equipment`, `notes` (`setNotes`), and `nutrition` group. The 11 amount boxes are labelled
    with their units ("Fat (g)") inside one fieldset, "Amounts per serving, in numbers only".
  - **Docs:** the frontend spec's "Equipment, notes, and nutrition" item, and the recipes spec says nutrition with nothing
    entered is answered as `null`.
- **Reviews.** No blockers.
  - `design-review`. One major: a note's Undo outlived its recipe, so going Back to another recipe and pressing it would
    have put the note there. Fixed and tested. Minors fixed:
    - the notes' hint and list error are tied to the group;
    - the amounts' hint is carried by their fieldset's legend;
    - a typed amount is never rounded (as contract minor 1);
    - an equipment error quotes its line, since a number would not match a wrapped line at 320 px.
    - Nits fixed: focus after a button move at an end matches PP4.14, the Alt check skips Ctrl, Cmd, and composing, the
      shortcuts are shown, Undo at the limit, "(optional)" on Notes, the whole-nutrition error as a field message, and
      "how to store it".
  - `api-contract-checker`. No majors. Fixed:
    - minor 1: digits kept exactly;
    - minor 2: format characters are blank, as on the server;
    - nits 4 to 6: negatives reach the server, a stale comment, a comment on restoring nutrition;
    - both doc items.
    - Minor 3 is recorded below.
- **Tests.**
  - `recipe-form.spec.ts`:
    - equipment lines exact, empty lines dropped;
    - notes exact, with line breaks, and empty boxes dropped;
    - nutrition exact, none when empty, serving size alone;
    - range and decimal places left to the server; unreadable amounts; digits a number cannot keep; minus signs;
    - format characters; the same amount two ways; groups; old drafts and bad shapes;
    - error placement past empty boxes, and a quoted long line.
  - `recipe-autosave.spec.ts` (the audit's low finding): "Keep my changes" keeps edited notes and nutrition and takes
    the newer equipment; "Use the newer copy" takes all three.
  - `recipe-editor.spec.ts`, PP4.13a block:
    - shown as saved; nutrition closed when empty, and saved exactly;
    - add with focus; Alt and button moves, with focus at the ends; remove with Undo;
    - Undo taken down on going to another recipe, and kept at the limit;
    - an unreadable amount sends nothing; server errors on the note, the line, and the amount, opening nutrition;
    - read-only; axe.
  - `e2e/recipe-editor.e2e.ts`:
    - the whole flow by keyboard, through a reload;
    - an unreadable amount, then saved;
    - axe with contrast in both modes, in Chromium, Firefox, and WebKit.
  - Mutations confirmed caught: an amount rounded before sending, and nutrition not opened by its error (5 tests failed).
- **Not done, as reviewed.**
  - Contract minor 3: a note's or line's error is placed by the form as it is now, not as sent. Until the next answer,
    about one autosave later, filling an empty box above a refused note can show its error one box off. Notes have no
    server id to key on; the frontend spec says so.
  - The same Undo gap exists in PP4.14's `RecipePartsCard` (`recipe-parts-card.ts:494`): its Undo is not taken down on
    leaving a recipe. It is a defect for its own repair (Template I), not changed here.
  - No test runs at 320 px; the nutrition grid falls to one column by its own rule.
- **Verification.**
  - `npm run lint`: clean. Prettier: the changed files are clean once line endings are ignored. With
    `core.autocrlf=true`, every file checked out on this machine has CRLF endings, so `format:check` lists untouched
    files too.
  - `npm test` (admin): 547 passed (519 before).
  - `npm run build`, including `check:admin-build` (7 documents, no inline script): succeeded.
  - `npx playwright test`: the full suite, 252 of 252, in Chromium, Firefox, and WebKit.
    - One earlier full run of the editor's file had one failure in Chromium, "makes a recipe by keyboard". The same test
      then passed 15 of 15 alone, and the file passed 60 of 60 twice.
  - There was no .NET change.

### PP4.14 Recipe editor: ingredients and steps - done

```text
SCOPE: Add grouped ingredient and step editing with paste-to-parse review, keyboard reorder, and flags for
unparsed lines.
CONSTRAINT: RCP-002, RCP-003; Template H.
RESTRICTION: No drag-only reordering.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP4.14 delivery note (done 2026-11-25):*

- **Owner-approved choices** (2026-11-25):
  - A pasted list is added after what is there, with Undo. There is no "replace".
  - "Read as" (amount, unit, ingredient, note, each cut from the line itself) shows in the paste review only. The editor
    flags only the lines the server could not read.
  - Every row has Move up, Move down, and Remove buttons, and Alt+Up and Alt+Down work in its box.
- **What shipped.** There are no server changes; the routes are PP4.6's and PP4.11's.
  - **`RecipePartsCard`** (`features/recipes/recipe-parts-card.*`): the Ingredients and Steps cards after Yield, one
    component for both.
    - Groups have an optional heading, asked for once there is more than one group.
    - Each line or step has its own box, named "Ingredient 3", or "Step 2 in For the filling" once there are groups.
    - Enter in an ingredient box starts a new line.
    - Moving past a group's end goes into the next group. Focus stays with what moved, put back in the same task, and
      the announcer says where it went. At either end the keys say "Already first."
    - Removing anything with words in it offers Undo, one Undo toast per list at a time.
    - Adding stops at the server's limits (`RecipeLimits`), and the card says so.
    - An empty list, including one emptied by removing every line, shows one primary action and "Paste a list".
    - A multi-line paste into an ingredient box opens the review.
  - **Flags (RCP-002).** A line the server could not read shows a warning under its box (`PpFieldMessage`). It is linked
    by `aria-describedby`, in plain words for each `IngredientParseProblem` (`recipe-parse-problems.ts`), for as long as
    the box holds the words that were read. The card counts them, and a save that finds new ones says so aloud. A line
    the save would refuse anyway (`too-long`, `ill-formed-text`) says how to fix it, not that it is kept.
  - **Paste-to-parse (RCP-003)** (`recipe-paste.*`, `recipe-paste-review.ts`).
    - The dialog takes the paste, reads it through the paste route, and shows what was read, each line exactly as
      pasted.
    - Everything is ticked except a step that is only a number, which can't be ticked.
    - A heading can be turned back into a line in its pasted words. Its checkbox names it ("“For the filling:” is an
      ingredient, not a heading").
    - The review says before adding when the paste would go over a limit; this is where the 100-step limit is told.
    - Focus goes to the first line added.
    - Undo removes only the added lines not edited since.
    - Refusals: the API's words at the box (focus moves there), a plain notice for 429, 5xx, or no connection, and sign
      in on a 401. A read answered after Cancel is dropped.
  - **Client.**
    - `RecipesClient.pasteIngredients` and `pasteSteps`, with readers checked field by field. A step's span may be empty.
      No `Idempotency-Key` is sent: the routes save nothing.
    - `QuantityStyle` and `StepPasteProblem` are closed unions.
  - **Form and autosave.**
    - `RecipeFields` holds the two lists as typed FormArrays, and `RecipeFieldGroup` gains `ingredients` and `steps`
      (the PP4.13 hand-off).
    - Each part keeps a screen key beside the server's id. A save records which key went in which slot
      (`OutstandingSave.keys`, kept in the draft).
    - The answer gives new parts their ids, and a part the save left out (blank) loses its id, since its row was
      removed.
    - Ids come only from the autosave, by key.
    - A field error is placed on its part by key wherever it has moved (`placePartErrors`, the PP4.13 hand-off).
    - "Keep my changes", and a draft naming rows the recipe no longer has, save such parts as new.
    - A new recipe's part-id refusal shows as field errors, not as "changed".
    - A draft kept before PP4.14 reads back with the recipe's own lists.
  - **`@pantrypress/ui`.**
    - New: `PpFieldMessage`, an error or warning line for a control with no `pp-field`, in the showcase and the
      design-system table.
    - `PpCheckbox` takes a caller's `aria-describedby`.
  - **Docs.** The frontend spec's autosave section has a paragraph on lists.
- **Reviews.**
  - `api-contract-checker`: no blockers or majors. Fixed:
    - minor 1: wording for ingredient lines the save refuses;
    - minor 3: a new recipe's id-only 400;
    - the nit: unused `MAX_PASTED_LINES`.
  - `design-review`: one blocker, B1. A saved line that was emptied kept its id, so typing in it again named a removed
    row and saving stopped, even after a reload. It is fixed (`forgetUnsent`, authoritative ids, draft repair), with
    tests. Also fixed:
    - M1: the same as contract minor 1;
    - M2: focus after a paste from the empty list and after its Undo;
    - M3: paste errors move focus to the box;
    - M4: one Undo toast per list, and paste Undo keeps edited lines;
    - M5: a group's add is the secondary action and "Add a group" is quiet;
    - M6: heading checkboxes are named;
    - minors 1 to 6: the cancel race, `aria-keyshortcuts` and "Already first", lower-casing only the noun, announcing
      new flags, read-only empty copy, and an emptied list showing as empty;
    - minor 9 in part: `PpFieldMessage` uses the shared visually-hidden CSS, plus the design-system row;
    - minor 10: `role="list"` on the review list.
  - A Playwright run also found that a second quick Alt+Up was lost while focus came back on the next frame (1 run in 5
    in Chromium). It is fixed by drawing and focusing in the same task: 24 of 24 repeated runs passed.
- **Not done, as reviewed.**
  - Design minor 7: a multi-line paste into a step box stays in the box, because steps may hold line breaks.
  - Design minor 8: the icons are inline SVGs, as elsewhere in the app; library icons would be their own slice.
  - Design minor 9 in part: `PpFieldMessage` overlaps the internal `PpFieldError`; merging them is a library refactor.
  - Design minor 11: there is no "untick all" for a paste over the limit, and a trailing blank line counts toward the
    limit check.
  - Design M4 in part: no `scroll-padding` for the toast stack.
- **Hand-offs.**
  - **Server (contract minor 2):** state in the create and save OpenAPI descriptions, and in recipes spec PP4.11, that
    the answer lists groups and parts in the order sent. Add a facade test mixing new and kept parts across groups,
    including a replayed answer. The client relies on this (`adoptIds`, which refuses an answer of another shape).
  - **Server (contract minor 3):** a stable code for "part not in this recipe", so the client stops matching on paths.
  - **PP4.15:** scaled and converted previews join this page.
- **Verification.**
  - `npm run lint`: clean. Prettier: the changed files are clean.
  - `npm test`: ui 187, admin 486, and site 1, all passed.
  - `ng build pantrypress-ui`, `ng build pantrypress-admin`, `check:admin-build` (7 documents, no inline script), and
    `ng build pantrypress-site` all succeeded.
  - `npx playwright test`: 228 of 228 passed in Chromium, Firefox, and WebKit, including the new paste, keyboard-reorder,
    and reload flow and axe with contrast in both modes over flags, errors, groups, and the open review.
  - There was no .NET change, so `dotnet build` and `dotnet test` were not run.

### PP4.15 Recipe editor: preview of scaling, units, and JSON-LD readiness - done

```text
SCOPE: Show scaled and converted previews and the JSON-LD missing-fields list in the editor.
CONSTRAINT: RCP-004, RCP-005, RCP-008; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP4.15 delivery note (2026-11-26; not yet marked done, see "Verification"):*

- **Owner-approved choices** (2026-11-26):
  - One pass, not split, although the route and the screen are two seams (decision log).
  - The preview shows the recipe as last saved, and takes no body.
  - Custom servings are 1 to 1,000, offered only for a yield of one whole number, and ignored rather than refused
    otherwise.
- **What shipped, server.** There is no migration. The rules are in recipes spec "Recipe preview (PP4.15)".
  - `GET /api/v1/sites/{siteSlug}/recipes/{recipeId:guid}/preview?servings=N` (`SiteAuthor`, `RecipePreviewController`),
    through `IRecipePreviewFacade`. It reads the working copy under the recipe's lock, as a read does, saves nothing, and
    asks no role, since every member reads every recipe.
  - `RecipePreviewer` (pure) lays out what `ScaleLine`, `ConvertLine`, `ConvertStep`, `ScaleYield`, and
    `RecipeJsonLd.Write(…, None)` give:
    - ½×, 1×, 2×, 3×, then the servings asked for, each as written, US, and metric;
    - steps per unit system;
    - the issues, required first, each with its severity and `from`.
  - New:
    - `RecipeJsonLdIssueSource` (`this-recipe`, `the-post`), with `RecipeJsonLdIssues.SourceOf` naming every issue;
    - `ScaleFactor.OffersServings`;
    - `RecipeYieldText`, now the one yield writer, shared with the JSON-LD (its golden files are unchanged);
    - `RecipeLimits.MaxPreviewServings`;
    - `RecipePreviewQueryValidator`;
    - the per-account limit `RecipePreviewsPerAccountPerMinute` (60), its own allowance.
  - Wire contracts from here on: `UnscaledReason`, `RecipePreviewUnits`, `RecipeJsonLdSeverity`, and
    `RecipeJsonLdIssueSource`, pinned in `RecipesApiContractTests`.
- **What shipped, admin.**
  - `RecipePreviewCard` (`recipe-preview-card.*`, wording in `recipe-preview-words.ts`) is the last card on the editor:
    - Size (Half, Original, Double, Triple, and Servings when offered, with its box beside it) and Units (As written, US,
      Metric), both `pp-radio-group`, switched at once and announced;
    - lines kept as written say why in words, tied by `aria-describedby`; rounded amounts are marked;
    - steps are converted in US and Metric;
    - "Search results" lists what is needed and what would make it richer. The post's author and date are one sentence,
      its photo is asked for on its own, and a video nothing here can close is said once as a fact.
    - It asks once per saved version after a pause, drops older answers, and says "Updating…" only while something is
      waiting or asked. Going back to a fixed size asks nothing.
    - A failed update keeps the last preview under a warning. Servings that could not be shown say so alone. With no
      preview at all, it shows a danger notice with Try again (busy while asking).
  - `RecipesClient.preview`, with readers checked field by field; the editor passes `catchingUp` from the save state.
  - Docs: the recipes spec, the frontend spec (including that the client's enum readers are closed, so a new server value
    ships with its reader), `recipes.md`'s spec map, and the decision log.
- **Reviews.** No reviewer found a blocker.
  - `site-isolation-auditor`: no majors. Fixed:
    - minors 1 and 2: the other site's recipe, live or archived, is unknown in both directions;
    - note 3: with no site, the facade throws;
    - note 4: the preview clears when the slug changes.
  - `api-contract-checker`: no majors. Fixed:
    - minor 1: `SourceOf` names every issue;
    - minor 2: `UnscaledReason`'s docs;
    - minor 3: the client comment;
    - minor 4: recorded in the frontend spec;
    - nits 5 and 6: the parameter's limit is pinned, and the description covers archived recipes and "refused either way".
  - `architecture-reviewer`: no majors. Fixed:
    - minor 1: `RecipeYieldText`;
    - minor 2: as contract minor 1;
    - minor 3: `ScaleFactor.OffersServings`;
    - nit 5: `UnitSystems`.
    - Minor 4 and nit 6 are hand-offs below.
  - `design-review`: three majors, all fixed:
    - "Updating…" stuck after a failure (also test-gap major 3: a preview newer than the editor's copy);
    - a video listed as a task that blocks "ready";
    - "Getting… servings" stuck after a refusal or failure.
    - Minors 4 to 9 are fixed: the servings box beside Size, announcements, busy Try again, no promises in the copy,
      worded size names, and no new request when leaving Servings.
    - The size hint is fixed, and step headings follow the ingredients' rule.
  - `test-gap-analyzer`: no blockers. Added:
    - majors 1 to 7: the preview changes nothing; it follows a save; "Updating…"; a burst asks once; the fall back to 1×;
      rounded marks, empty parts, and group headings; and browser axe over rounded text, a required issue, the post's
      photo, and the no-preview notice, in both modes;
    - minors 8 to 13 and 16 and 17.
- **Not done, as reviewed.**
  - Test gaps 14 (a test that the site-lookup ceiling exceeds the routes' sum) and 15 (pinning `MAX_PREVIEW_SERVINGS`
    against the server). Both stay comments, as before.
  - A repeated `servings=2&servings=3` binds the first value (ASP.NET's binding); it is not refused.
  - Contract nit 7: `recipeId` here, `id` on the recipe. It is pinned as shipped.
  - Design nits: a shared section-heading style, the inner card's padding on narrow screens, and the mockup's "Times stay
    the same" note.
  - `Contracts/RecipeJsonLdGap.cs` is an unused older copy of `RecipeJsonLdIssue`; it is left for its own cleanup.
- **Hand-offs.**
  - **PP7.11:** build the card's variants with `RecipePreviewer`'s composition, or a variants builder taken out of it,
    rather than again, and offer servings through `ScaleFactor.OffersServings`.
  - **PP4.13a, PP7.7:** the PP4.9 hand-off "preview the same times and facts" is not in this preview. The editor already
    shows total time; nutrition has no editor until PP4.13a. Preview the facts there, or on the card (PP7.7).
  - **POST-006:** word the readiness check's issues from the same `from` and severity.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors, with no `NU1903` switch (Aspire 13.6.5).
    `dotnet format --verify-no-changes`: clean.
  - `dotnet test`: 4,003 of 4,004 passed. The one failure, `RecipeJsonLdCorpusTests.Every_approved_file_has_its_case`, was
    there before this change. Commit 2514260 added `README.md` and `*.case.json` files to the JSON-LD corpus folder that
    the test does not expect. Nothing here touches it.
  - `npm run lint`: clean. `npm test`: ui 187, admin 519, site 1, all passed. `npm run build`, including
    `check:admin-build` (7 documents, no inline script): succeeded.
  - `npx playwright test e2e/recipe-editor.e2e.ts`: 48 of 48 passed in Chromium, Firefox, and WebKit.
    - The full suite was run three times, with 1, 1, and 3 failures, in different tests each time, preview and not.
    - Meanwhile, files outside this prompt were being changed in the same tree: the auth and dashboard screens, the
      showcase, `@pantrypress/ui` primitives, tokens, icons, and fonts. The dev server Playwright uses rebuilt and
      reloaded pages under the runs, and reported compile errors in the showcase. A reload explains each failure (a
      navigation interrupted by one back to the same page, a preview reset to 1×, a destroyed page context).
    - The full suite owes one clean run once that work settles. This prompt is not marked done until it has one.
    - **It had one on 2026-11-26** (with PP4.13a): 252 of 252 in Chromium, Firefox, and WebKit, so the heading is marked.
  - `aspire run` was not restarted: the user's own run is up, and nothing here changes a resource or the schema.

### PP4.16 Recipe audit - done

```text
SCOPE: Audit PP4 against RCP-001–009. Report only.
CONSTRAINT: Template L.
UTILIZATION: site-isolation-auditor, test-gap-analyzer.
BEHAVIOR: Return findings and checkpoint evidence.
```

*PP4.16 delivery note (2026-11-26):* the audit (Template L; `site-isolation-auditor` and `test-gap-analyzer`) found one
blocker, two high, four medium, and eight low findings. Server-side recipe logic and site isolation hold; the blocker is a
red suite. Nothing was fixed by the audit itself; the owner then asked for PP4.13a, which closes the editor half of high
finding 3 (below). The heading stays unmarked, as PP3.10's did, until the blocker is resolved. Every finding carries a
file and line, a test, or a run.

- **Blocker.**
  - **`dotnet test` fails: `RecipeJsonLdCorpusTests.Every_approved_file_has_its_case`** (`RecipeJsonLdCorpusTests.cs:70`).
    **Resolved 2026-11-30** (the owner chose to keep the live cases and port the orphans worth keeping; after PP5.18's audit).
    Each orphan was read. Three were ported into `RecipeJsonLdCases`, their expectations written by hand in the live layout and
    matched on the first run: `mixed-step-groups` (without its blank step), `partial-page`, and `unparsed-and-hostile`. Ten had
    nothing a live case or a named unit test lacks, and were removed: `additional-time-only` and `prep-time-only`
    (`additional-only`, `prep-only`), `no-bake` (`zero-times`), `unitless-yield` and `fraction-yield`
    (`The_yield_is_written_as_the_recipe_card_writes_it`, `fractional-yield`), `long-total`
    (`Zero_calories_entered_is_written_and_not_reported`, the times theory), `unmapped-diets`
    (`A_diet_is_its_schema_org_member_and_one_without_is_left_out`), `minimal` (`bare`), `complete` (`full`, `sections`; its
    `tool` and `@id` are what the generator decides against), and `blank-everything` (a blank title is a bug here). Their 13
    `*.case.json`, the 2 `*.approved.jsonld` (the compact bytes are the theory's), and the README for the other layout went
    too. 21 live cases. No existing approved file that a test read was changed. `Contracts/RecipeJsonLdGap.cs` is still
    unused, and still its own cleanup.
    PP4.10 was built twice, in 8571003 and in 2514260, and merge 79f84d1 kept 8571003's generator and tests but not
    2514260's removal. `Corpus/json-ld/` holds 29 files no test reads: 13 extra `*.approved.txt`, 13 `*.case.json` beside
    them, 2 `*.approved.jsonld`, and `README.md`. PP4.15's note names the cause only in part.
- **High.**
  - **The unread corpus contradicts the generator.** `complete.approved.txt:7` expects `"@id": "…#recipe"`, which the
    generator does not write (PP7.10 decides it); it uses another layout (`required:`/`recommended:`/`---`) and other
    issue names (`image`, not `image-missing`). `README.md` describes it, not the live corpus. `nutrition-without-yield`
    collides: its `.approved.txt` is live and its `.case.json` an orphan. `Contracts/RecipeJsonLdGap.cs` is 2514260's
    unused copy of `RecipeJsonLdIssue`. The owner chooses: keep the 18 live cases and port any orphan case worth keeping
    by hand, or wire the second corpus to a test. Never by bulk deletion or re-approval.
  - **Parts of RCP-001, and with them RCP-006, had no owner.** Step images are not modelled (`RecipeStepInput(Guid? Id,
    string? Text)`, `IRecipesFacade.cs:196`), and no PP6 prompt names them. Equipment, notes, and nutrition had no editor:
    "PP4.13a" was a name in two delivery notes with no prompt. **PP4.13a now exists and shipped (above).** Step images
    still have no owner.
- **Medium.**
  - **The checkpoint's "sees valid JSON-LD" is not met.** The preview answers `Variants`, `Steps`, and `Issues`, never the
    JSON-LD (`IRecipePreviewFacade.cs:60`); the blogger sees the missing-fields list. Validity against Rich Results is
    PP7.10's (RND-005); the tests prove only that the output parses, is ASCII, and is safe in a script element.
  - **RCP-007 is proven at the facade alone, partly around it.** `CreateRevisionAsync` has no production caller (PP5.14
    is the first). `Editing_after_publishing_leaves_the_published_revision_exactly_as_it_was` changes entities directly
    (`RecipeRevisionsFacadeTests.cs:93`), not through `IRecipesFacade.UpdateAsync`.
  - **The editor ignores a slug change when the recipe id is the same, untested** (`site-isolation-auditor`). It reopens
    only on a new `recipeId` (`recipe-editor.ts:262`), and the site switcher keeps the path. It is safe today only because
    `site-area.ts` drops the outlet while the new site loads; if that ever went, site A's recipe would autosave to A under
    B's address (the server still checks membership, so nothing crosses accounts).
  - **Two headings unmarked.** PP4.9's SQL tests did not run when it shipped (Docker was down); they pass now, and the
    heading is the owner's to mark. PP4.15 owed one clean full Playwright run; it had one with PP4.13a (252 of 252) and is
    marked.
- **Low.**
  - Browser drafts are filed by account, slug, and recipe, not site id (`recipe-drafts.ts:133`); safe while slugs are
    never reissued.
  - `RecipePreviewFacade` trusts the site the policy entered and does not re-check it as `RecipesFacade.RoleAsync` does.
  - Untested two-site cases: another site's step-group id in a save; one `Idempotency-Key` on A's then B's recipe route;
    an actual lock wait (only the lock table is read).
  - Wording round-trips over HTTP with two lines, and a lone surrogate over HTTP only in `title`; the wording corpus runs
    at the facade.
  - The "k then 1/k" property (`RecipeScalerPropertyTests.cs:170`) multiplies the result by 1/k itself rather than
    scaling by 1/k, and skips rounded lines.
  - After a conflict, "Keep my changes" and "Use the newer copy" were not pinned for equipment, notes, and nutrition
    (closed by PP4.13a's autosave tests).
  - No test says directly that allergens and diets are never inferred from ingredient words.
- **Traceability.**
  - **RCP-001:** Partial. Model, API, and two-site tests for all twelve tables; the editor now covers every part but step
    images.
  - **RCP-002:** Pass. Wording corpus through database, facade, and snapshot; client parts ignored over HTTP
    (`RecipesApiTwoSiteTests.Parts_a_client_parsed_are_ignored…`); re-parse on save; 502-line parser corpus.
  - **RCP-003:** Pass. Paste facade, corpus, and two-site tests; the review flow at `recipe-editor.e2e.ts:599` with axe.
  - **RCP-004:** Pass. `scaling.txt` (221 lines), scaler properties, `FriendlyRoundingTests`; over HTTP, "2 cups flour" at
    2× is "4 cups flour" (`RecipePreviewTwoSiteTests:172`).
  - **RCP-005:** Pass. `conversion.txt` (109 lines, 34 steps), density only when listed, temperature tests and properties.
  - **RCP-006:** Partial. Nothing derived (`NutritionFactsTests`, `Nothing_appears_that_was_not_entered`); nutrition can
    now be entered (PP4.13a); the reader's disclaimer is PP7.7's.
  - **RCP-007:** Partial. Append-only guard, trigger, and `Restrict` key tested; no route makes a revision until PP5.14.
  - **RCP-008:** Partial. 18 golden cases, cultures, stored-revision bytes; the red suite, the conflicting corpus, and no
    Rich Results check.
  - **RCP-009:** Not in PP4. PP5.10's recipe card owns it, and PP5 owes the archive decision (the PP4.11 hand-off).
- **Checkpoint (PP4.16), partly shown.** Creating: the real API in `RecipesApiTwoSiteTests`, the screen at
  `recipe-editor.e2e.ts:438` with the API stood in for. Pasting: the paste routes, and `e2e:599`. Scaling and converting
  deterministically: the corpora, CsCheck properties, and the preview over HTTP
  (`The_preview_names_the_latest_save_and_shows_its_words`). Seeing valid JSON-LD: not met (medium, above). No one run
  takes the real stack from create through paste and save to preview.
- **Not verified.** A walkthrough under `aspire run` (the owner's run was up). `dotnet format`. Rich Results. Whether migration SQL
  matches the model. That the site policy runs before an idempotent replay. Search query plans under
  `Latin1_General_100_CI_AI`. Which orphan JSON-LD cases cover ground the live ones do not.
- **Verification.** `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  `dotnet test`: 4,003 of 4,004 passed, SQL-container and two-site tests included; the one failure is the blocker.
  `npm run lint`: clean. `npm test`: ui 189, admin 519, site 1, all passed (before PP4.13a; admin 547 after).
  `npx playwright test` (with PP4.13a): 252 of 252.
- **What follows from it.**
  - **Done:** PP4.13a (high finding 3, the editor half). PP4.15 marked, after its clean run.
  - **The owner's to decide:**
    - the JSON-LD corpus (blocker and high finding 2);
    - an owner for step images;
    - whether PP4 closes with the JSON-LD clause and RCP-007's route left to PP7.10 and PP5.14, as recorded hand-offs.
  - **Repairs owed (Template I):**
    - the editor's slug-change reopen (medium);
    - PP4.14's parts-card Undo, found by PP4.13a's design review (same class as the note Undo fixed there).

## PP5 — Posts, editor, and publishing

### PP5.1 Editor library spike - done

```text
SCOPE: Evaluate the editor library (default TipTap/ProseMirror via an Angular wrapper) against POST-001/002:
schema control, custom nodes, accessibility, bundle size, and serialization. Report only.
CONSTRAINT: POST-001; frontend.md.
BEHAVIOR: Verify current versions, build a throwaway proof, and recommend. Stop for the owner's decision.
```

*PP5.1 delivery note (2026-11-26):* report only; no product code changed. **Recommendation: TipTap 3 with a thin Angular
wrapper of our own, not ngx-tiptap. Accepted by the owner the same day;** POST-001 is closed in the decision log.

- **Versions (npm, 2026-11-26).** `@tiptap/core` and `@tiptap/pm` 3.35.0 (MIT, 2026-11-20); `prosemirror-model` 1.25.13,
  `prosemirror-view` 1.44.0 (MIT); `ngx-tiptap` 15.0.0 (MIT, one maintainer, peer `@angular/core >=22`, released
  2026-10-02, four months after Angular 22.0.0); Lexical 0.53.0 (MIT); Editor.js 2.31.7 (Apache-2.0); Quill 2.0.3
  (BSD-3, no release since 2025-01); CKEditor 5 49.1.0 (GPL-2.0-or-later or commercial); BlockNote 0.57.0 (MPL-2.0, UI
  React only).
- **The proof** (throwaway, outside the repo): Angular 22.2, zoneless, strict templates; the POST-002 set built from
  single extensions (never StarterKit) as two schemas from one list, posts and site pages; an own wrapper (one component
  and a 40-line Angular node view for the recipe card) beside an ngx-tiptap route. 16 vitest tests (jsdom) and 10
  Playwright tests (Chromium, axe) under the admin CSP, `ContentSecurityPolicies.Document`; 27 of 27 at `--repeat-each=3`.
- **Against the criteria.**
  - *Schema control:* met. The schema holds exactly the POST-002 nodes and the marks bold, italic, and link. A hostile
    paste (scripts, iframes, handlers, styles, tables, columns, `<u>`, `h1`, `javascript:` and `data:` links, hot-linked
    `<img>`, a bad callout kind, a foreign video host) keeps only the schema; `h1` becomes a paragraph; marks per node
    (headings take none); a recipe card is refused on a site page and inside a callout.
  - *Custom nodes:* met. Callout (`tip`, `note`), media-id image and gallery, host-and-id video (allow-listed, never an
    iframe in the editor), and the recipe card as an Angular OnPush component inside the document, removable.
  - *Accessibility:* axe clean at WCAG 2.2 AA with every block in the document; the surface is a named multi-line
    textbox; Ctrl+B, Ctrl+I, Ctrl+Z; the toolbar is one tab stop with arrow keys, reached by Alt+F10, left by Escape;
    Markdown-style input rules. Not tested: a screen reader, IME, mobile. PP5.7 owes an NVDA and VoiceOver pass.
  - *Bundle size:* one lazy chunk, 106.6 KB brotli (124.6 KB gzip, 388 KB raw), 60% of it ProseMirror; the admin initial
    bundle is unchanged. The site app must never import it (RND-007). The editor sets no inline style attributes and
    adds no `<style>` element with `injectCSS: false`, so a later hash-based CSP is open to it.
  - *Serialization:* `getJSON()` is canonical (marks in schema order, default attributes filled) and round-trips every
    block byte for byte. An unknown node or misplaced block in stored JSON raises `contentError` (with
    `enableContentCheck`).
- **What binds PP5.2 and PP5.7.**
  1. The editor does not check attribute values in stored JSON: a `javascript:` href loads, a bad callout kind is kept,
     an unknown attribute is dropped silently. The .NET validator is the authority; the client validates on load too.
  2. TipTap's Link carries `target`, `rel`, `class`, and `title`, and a paste fills `target="_blank"`. Trim it to
     `href` (proved), or write our own mark, which also drops `linkifyjs` (11 KB brotli).
  3. A pasted recipe card, image, or video names any id. The server checks every reference is the site's (two-site).
  4. The validator requires the canonical form (or produces it), so revision hashes stay stable.
  5. A pasted web image is dropped (MED-001); PP5.8 may offer to upload it instead. Table cells paste run together.
  6. Headings are `h2` and `h3` here, an assumption for PP5.2 (the title is the page's `h1`).
  7. Chromium reports a CSP violation for every inline handler parsed into ProseMirror's inert paste document. None
     runs: eight XSS vectors pasted with no CSP at all set no flag and reached nothing live. It is report noise only.
- **Alternatives.** ngx-tiptap works and costs 0.7 KB brotli more, but has one maintainer, lagged Angular 22 by four
  months, makes node views inherit its base class, and defaults its forms binding to HTML; the wrapper it replaces is
  ours in two small files. Raw ProseMirror is 62 KB brotli at rough parity, 44 KB less on a lazy route, for writing the
  commands, rules, and keymaps TipTap gives, and TipTap exposes ProseMirror whenever needed. Lexical (74 KB brotli) has
  no Angular binding either, and its JSON carries `style`, `format`, `indent`, and `direction` on every node (proved),
  per-element styling that PP-D18 forbids. Quill's Delta cannot nest a callout. Editor.js keeps inline formatting as
  HTML strings inside its JSON. CKEditor 5 is GPL or commercial. BlockNote and Slate are React.

### PP5.2 Block document schema - done

```text
SCOPE: Define the versioned block document schema (.NET model and TypeScript types) with the POST-002 blocks
and marks, and a server-side validator.
CONSTRAINT: POST-001, POST-002; content.md.
RESTRICTION: Unknown blocks and marks are rejected. Links are http, https, or mailto only.
BEHAVIOR: Plan, wait for approval, implement with validation tests.
```

*PP5.2 delivery note (2026-11-26):* the plan was approved as written, with its four defaults (video as a host and an id,
alt text on the block, the content rules, the limits). Delivered as planned, plus the review fixes below.

- **Shipped.** `Modules/Posts/` begins: `Contracts/` (`BlockDocumentInput`, the typed `BlockDocument` records,
  `BlockDocumentSchema`'s wire names, `BlockDocumentLimits`), `Business/` (`BlockDocumentReader`, `BlockDocumentJson`,
  `BlockLinks`, `BlockText`, `BlockVideos`, all pure), `Validation/BlockDocumentInputValidator`, and `AddPosts()` in
  ApiService. The admin app gets `core/posts/block-document.ts` (types whose mark lists admit only the canonical order),
  `block-document.examples.ts` (`EVERY_BLOCK`, strict JSON, held to the types by `satisfies`), and a spec. No entity,
  migration, route, or UI.
- **From review** (`architecture-reviewer`, `test-gap-analyzer`; no blockers):
  - half of a surrogate pair inside an attribute (an emoji cut in two in alt text) threw from `JsonElement.GetString`, a
    500; it is now refused at its path (proved by probe first, then by test, then by mutation);
  - lists stopped being read past the depth limit, so an in-process caller cannot recurse without bound (10,000 deep:
    one failure);
  - the writer reads its own output back and throws on a document built in code that breaks the schema, and on an
    enum value or block it has no name for;
  - links refuse `` " < > ` { } | ^ ``; alt text counts toward the text limit and each gallery photo toward the parts;
    the encoder is named; `version` binds strictly; messages name no browser;
  - tests: binder behaviour, totals on and one past each limit, depth in numbered, mixed, and callout lists, more link
    tricks, every code unit against `RecipeText`, pinned canonical bytes, every block kind and enum value round-tripped,
    the app's callout kinds and video hosts, and nine more TypeScript refusals. Mutation: removing the broken-string
    catch or the gallery-photo count fails 9 tests.
- **Recorded, not changed.** The binder (ASP.NET Core's web defaults) settles key case, key order, white space, and a
  repeated key (the last wins, and the last is what is checked); a value of the wrong JSON kind is its 400. Harmless
  because only the writer's bytes are stored, which binds what follows.
- **Hand-offs.**
  - PP5.3, PP5.4, PP5.6: store and hash only `BlockDocumentJson.WriteUtf8` of the document the reader returned, never
    the request bytes. Read once in the facade and keep the result (the validator reads and discards).
  - PP5.6: declare the binder's 400; give the OpenAPI document a schema for the tree (it binds as a loose dictionary
    today), and run `api-contract-checker`; check that a referenced recipe and photo are the site's own (two-site).
  - PP5.7: TipTap extensions trimmed to this schema (the link to `href`, `orderedList` without TipTap's `type`, list
    items of a paragraph and one list, headings 2 and 3 without marks), links normalized and percent-encoded before
    they are set, and the editor loads `EVERY_BLOCK` and gives it back unchanged.
  - PP5.9: read a video's id from a pasted address; PP7.3 builds the embed address from host and id.
  - PP10: a page kind (no recipe card; section and page blocks). PP18: the Publish Format maps onto this reader.
- **Not verified.** A run under `aspire run` (no route or screen to try yet). The OpenAPI shape (no route yet).
  `dotnet format` on the whole solution (run on the changed files: clean).
- **Verification.** `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  `dotnet test`: 4,296 of 4,297; the one failure is PP4.16's recorded blocker (`RecipeJsonLdCorpusTests`), untouched
  here. The Posts and boundary tests: 434 of 434. `dotnet format --verify-no-changes` on the changed files: clean.
  `npm run lint`: clean. `ng test pantrypress-admin`: 549 of 549. Prettier: the new files clean (33 older files are
  not, as before).

### PP5.3 Posts module and post entity - done

```text
SCOPE: Create Modules/Posts/ and add Post with POST-004 fields and status Draft | Scheduled | Published |
Unpublished.
CONSTRAINT: POST-004; Template C.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

*PP5.3 delivery note (2026-11-26):* the plan was approved as written, with its four defaults (slug unique among all of a
site's posts, images wait for PP6.1, the body on the row, one nullable author). Delivered as planned, except the slug's
column type, below.

- **Shipped.** One site-owned, private table in `Modules/Posts/` (PP-D06): the working copy, which page data never reads.
  - `Post` (`ISiteOwned`): title, slug, excerpt, the block-document body, `AuthorAccountId`, SEO title, meta description,
    canonical URL, `Status`, `ScheduledAt`, `FirstPublishedAt`, created and updated times, and a `rowversion`. Key
    `(SiteId, Id)`; `UX_Posts_Slug (SiteId, Slug)` unique, unfiltered. No foreign key at all.
  - The body has a private setter: `SetBody(BlockDocument)` stores `BlockDocumentJson.Write` of it, and a new post holds
    `Post.EmptyBody` (one empty paragraph, which the reader takes back).
  - `Contracts/`: `PostId`, `PostStatus` (Draft 0, Scheduled 1, Published 2, Unpublished 3), `PostLimits` (title 200,
    slug 100, excerpt 500, SEO title 100, meta description 320, canonical URL 2,048).
  - Nine checks: title and the optional texts not blank; the slug's shape (the site slug's, at 100); the body is JSON;
    the canonical URL begins `https://` or `http://` exactly, with something after; the status is one of the four;
    `ScheduledAt` exactly while Scheduled; `FirstPublishedAt` none for a draft and always once Published or Unpublished
    (either while Scheduled); `UpdatedAt >= CreatedAt`.
  - Migration `Posts` (`20261126160318`) adds one table and one index, nothing else. Its rollback refuses while any post
    exists (`THROW 51016`, under `TABLOCKX, HOLDLOCK`).
  - `ModuleBoundaryTests` gains the edge Posts → Accounts (`AccountId`).
- **What differs from the plan.** The slug is `nvarchar(100)` under `Latin1_General_100_BIN2`, not `varchar`. Proved
  against the server: through EF Core and raw SQL alike, a `varchar` column stored a full-width "a", "ā", and "ı" as the
  ASCII letters they resemble, past the shape check, so a slug was silently rewritten (or could clash with another).
  Unicode lets the check see the letter sent. The site slug's `varchar` column (PP2.2) behaves the same; `SlugPolicy`
  guards it in .NET, and it is not changed here.
- **From review** (`architecture-reviewer` as Template K, `site-isolation-auditor`, `test-gap-analyzer`; no blockers):
  - comments made true: `FirstPublishedAt` appears only on publishing, so an imported draft carries none (its original
    date is set when it is first published, PP20); `Scheduled` means not live now; the slug check is a backstop under
    the save's ASCII check;
  - a comment naming the site table's configuration tripped the tenant-root boundary scan, and was reworded;
  - tests added: a scheduled draft refused by the scheduled check alone; the rollback guard's accept side on an empty
    table and its lock; the migrated slug column's type and collation read from `sys.columns`; the status check's text
    and the slug check's collation pinned; the body's setter private, not just non-public; SEO title and meta
    description through the wording corpus; `http://` padded with spaces;
  - mutation: a draft allowed a publish time, and a guard that always throws, each fail exactly the new test.
- **Recorded, not changed.** The body stays `nvarchar(max)`: today's writer escapes everything outside ASCII, but that is
  a property of the writer, not a contract, and a `varchar` column would best-fit anything that changed it (recipe
  snapshots are `nvarchar` too). `CK_Posts_Status` can't be told apart from `CK_Posts_FirstPublishedAt` by any row, so
  its text is pinned. POST-010's review state (PP5.17) is a column of its own, never a fifth status; the status checks list
  values one by one, so a new one fails closed.
- **Tests.** `Posts/PostModelTests` (table, key, checks by name, exact columns, sizes, slug type and index, author,
  version, ids, status numbers and check text, the empty body, the canonical body); `Persistence/PostSchemaTests`
  against the migrated schema (every field back exactly, the wording corpus, `EVERY_BLOCK` byte for byte, every limit on
  both sides, over-long text refused not cut through EF Core and raw SQL, a slug twice on one site, slugs outside ASCII
  and look-alikes through EF Core and raw SQL, 52 refusals and 6 accepted moves, a stale save, the rollback guard both
  ways, the migrated slug column); `TwoSite/PostsTwoSiteTests` (`AssertSiteOwnedIsolatedAsync<Post>`, the same slug on
  two sites each finding its own, the same id on two sites with a delete on one, a bulk write by a shared slug).
  `IdentityModelTests`, `MigrationServiceRegistrationTests` (sixteenth migration, no pending model changes), and
  `SiteOwnershipModelTests` list the post. `BlockDocumentExampleTests.Example()` became `internal` for reuse.
- **Hand-offs.**
  - PP5.4: a revision is `ISiteOwned` and `IAppendOnly`, keyed to `Posts (SiteId, Id)`, with
    `AssertAppendOnlySiteOwnedIsolatedAsync` and a test that B cannot file a revision under A's post id. Freeze no
    account data (the author's id or name) into a revision; resolve the byline when page data is built. Decide with PP5.6
    how a draft is deleted: if revisions keep a deleted draft's row, `UX_Posts_Slug` must release its slug (a filtered
    index), or a blogger is told a slug is taken by a post they can no longer see.
  - PP5.5: categories, tags, and their join rows are site-owned, keyed by site on both sides, with a test that B's post
    cannot be linked to A's category or tag id, and the same slug on two sites.
  - PP5.6:
    - `AuthorAccountId` arrives in a body (the sidebar chooses it), so the facade checks it is an active member of the
      resolved site, through a Sites contract keyed by that site, answered like a missing member; an Author's save never
      changes it; a two-site test sets B's author to A's member and is refused;
    - a slug is checked for ASCII before anything else, then for the site's own route words (PP8);
    - `UX_Posts_Slug` (2601) becomes a 409 and a stale version a conflict, never last-write-wins; a validator rule for
      every check, so no 547 is reachable from a request;
    - the body only through `BlockDocumentReader` then `SetBody` (a test that a request's key order and spacing are not
      what is stored); the canonical URL with the body's link rules (`BlockLinks`);
    - CRUD never moves `Status`; delete-draft refuses a post that is not a draft;
    - a list index led by the site; `AssertReadPathIsolatedAsync<Post>` per read; `AssertIndistinguishableAsync` for A's
      post id over B's route; tests use harness members as authors, not `PostRows`' random one.
  - PP5.14: `FirstPublishedAt` is set on first publish (an import's original date, PP20); a recipe card is re-checked as
    the site's own at publish; outbox messages carry `SiteScope.Current` and ids.
  - PP5.15: a redirect compares the last published slug, never the working copy's; decide whether a new post may take a
    slug a redirect holds. PP10's pages share `/{slug}/` with posts, which this index cannot see.
  - PP5.16: `Scheduled` is never live; scheduling an update to a live post is out of this status (a later column, or out
    of v1).
  - PP19.11a: clears `Posts.AuthorAccountId` (its hand-off paragraph is written). Site erasure lists `Posts`.
- **Not verified or left.**
  - The owner's `aspire run` restarted during the work, after the slug became `nvarchar`, so its migration job has likely
    applied `Posts` to the local database in the reviewed form. Not checked against the local database; if it holds a
    `varchar` slug under the same migration id, a fresh local database gets the reviewed one.
  - The first full-suite run failed 893 integration tests at 1 ms each, at the moment the local run restarted; the
    rerun, unchanged but for one comment, passed all of them. The cause was not captured.
  - `dotnet format` was run on the changed files (clean), not the whole solution.
- **Verification.** `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0
  errors. `dotnet test`: 4,385 of 4,386 before the review's test additions; the one failure is PP4.16's recorded blocker
  (`RecipeJsonLdCorpusTests`), untouched here. After the additions: the post, two-site, schema, migration-list, boundary,
  and ownership tests, 263 of 263, and the post tests again after the mutation run, 101 of 101. No pending model changes.

### PP5.4 Post revisions and autosave - done

```text
SCOPE: Add draft revisions with autosave coalescing, revision history, compare, and restore.
CONSTRAINT: POST-003, PNFR-007; Template C.
RESTRICTION: Restore creates a new draft revision; history is never rewritten.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP5.4 delivery note (2026-11-26):* the plan was approved as written, with its six defaults (coalescing as a skip, what a
revision freezes, a restore that moves no address, both kinds declared, `Restrict` with archive handed to PP5.6, and no
routes or UI here). Delivered as planned, plus the review fixes below.

- **Shipped.** One site-owned, private, append-only table in `Modules/Posts/` (PP-D06, PP-D04): a post's draft history,
  which page data never reads.
  - `PostRevision` (`ISiteOwned`, `IAppendOnly`): `PostId`, `Number` (per post, both kinds, from 1), `Kind`,
    `SnapshotVersion`, `Snapshot`, `ContentHash` (`binary(32)`), `CreatedAt`. Key `(SiteId, Id)`; the post by
    `(SiteId, PostId)` under `Restrict`; `UX_PostRevisions_Number` unique, `IX_PostRevisions_Kind`; four checks; the
    trigger `TR_PostRevisions_Immutable` refuses every update and delete in the database. No row version: it never changes.
    No account data at all (PP5.3's hand-off), so erasure never reaches an append-only row.
  - `Business/` (pure): `PostSnapshot` and `PostSnapshotJson` (the canonical writer and strict reader, format 1, SHA-256 of
    the exact bytes); `PostRevisionRules` (the five-minute coalescing window, the repeat rule, numbering, and what a restore
    puts back); `PostRevisionDiff` (every field with both values, and the body matched block by block by a
    longest-common-subsequence over each block's canonical JSON); `PostRevisionCursor`.
  - The seam: `PostRepository` (`FindLockedAsync` under `UPDLOCK, ROWLOCK`, no `HOLDLOCK`; `FindAsync`),
    `PostRevisionRepository` (five reads and an add, the snapshot never read by the history page),
    `PostsUnitOfWork`, `PostRevisionsDataLayer`, `PostRevisionsFacade` behind `IPostRevisionsFacade`
    (`SaveDraftRevisionAsync`, `ListAsync`, `CompareAsync`, `RestoreAsync`), four validators, `PostErrors`
    (`post-not-found`, `post-changed`, `post-revision-not-found`), the page sizes in `PostLimits`, all registered by
    `AddPosts()`.
  - `BlockDocumentJson.Read` (internal) reads a stored document back through the schema that wrote it.
  - Migration `PostRevisions` (`20261126174839`), the seventeenth: one table, two indexes, the trigger (51017), and a
    rollback that refuses while any revision exists (51018, under `TABLOCKX, HOLDLOCK`). Reviewed as Template K: additive,
    no backfill, no destructive operation, free of deployment order because no route reads the table yet.
  - No route, no screen, no outbox, no audit, no entitlement: a draft revision is content, never a crash-surviving side
    effect, and history is not a gated feature.
- **How coalescing works.** Autosave writes the working copy; a draft revision is written only when the post has no draft
  revision or its latest is older than `PostRevisionRules.CoalescingWindow` (five minutes), and content a revision already
  holds is never written twice. The answer says which of the three happened (`created`, `coalesced`, `unchanged`), so the
  editor can tell a version that was kept from a save that belongs with the last. Four windows of typing leave four rows,
  not one row per save (tested), and the words are always in the working copy whether or not a row was written.
- **What differs from the plan.**
  - **A restore keeps the words it overwrites first**, as a revision of its own, so a restore can be undone from history
    alone. Without it, a restore would silently destroy up to five minutes of typing that coalescing had spared a row.
    Both rows are dated at the restore, so numbers and times stay in step.
  - **A comparison carries each block as the editor's own node JSON**, not the typed `Block` record - from the API review:
    the abstract record has no wire shape and would have serialized as `{}`, and the canonical node is what the diff
    already computes and what the admin app already speaks.
  - The requests carry `PostId`, not a property named `Post`: a module's contracts never name its root type (ARCH-001,
    caught by `ModuleBoundaryTests`).
  - `FindLandedAsync` is keyed by its post, like `FindContentAsync`, so no id is ever answered about another post.
  - The page sizes live in `PostLimits` (public), where a host can name them; the cursor reads them.
  - `PostSnapshotJson.Read` reports a snapshot that is not JSON as malformed rather than letting a reader exception out.
- **From review** (`architecture-reviewer` including Template K, `site-isolation-auditor`, `test-gap-analyzer`,
  `api-contract-checker`; one blocker and two majors, all resolved or recorded):
  - **the blocker**: the comparison's block had no wire shape (above);
  - a restore's retry answer is declared on `RestoreAsync` (a retry without an `Idempotency-Key` meets 409 `post-changed`
    with the restore already done); `PostRevisionRestored` says a route must answer with the post itself, or the editor's
    next autosave is refused; `PostField.Slug` says a restore never applies it; the list's limits are named on the record;
  - `BlockDocumentJson.Read` is internal; the "every format stays readable" prose now says what the code does (one format,
    anything else refused, and a bump adds an arm rather than replacing one); the outcome enum is named a wire contract;
    `Lazy` dropped from the compare path; the `PostsUnitOfWork` duplication is noted in both copies;
    `LandedCommitFault` moved to `TwoSite/` beside `PlantedCommitFault`;
  - the hash is documented as being of the words alone, so it is not site-unique and is never a key (tenancy.md rule 8);
  - tests added: the stale version refused ahead of both the repeat and the window; a repeat inside the window answered
    `unchanged`, not `coalesced`; an exactly-full last page; the default page size; a cursor used on another post's
    history; both kinds listed; a published revision restored as a draft; a save just after a restore; a morning's
    autosaves; a restore's landed retry, failed commit, cancellation, and six at once; a save waiting on an edit that holds
    the post's row; a transient commit retried into one revision; a coalesced save leaving nothing tracked; a post whose
    stored body is not ours and a revision in a format this build never wrote; every block kind compared on its own and a
    post of every block compared through the database; every validator by field and message; every wire name pinned under
    the hosts' serializer; the stored reader's refusals; a field's escaping golden; the golden read back and rewritten; and,
    from the auditor, every call refused with no site entered, the cross-site refusals asked with the other site's true row
    version, and A's row proved untouched after B's four attempts.
  - **Mutations confirmed caught**: the stale check demoted below the repeat and the window (two tests), the repeat and
    window decisions swapped (one), a full last page advertising a cursor (one), and the restore's replay check removed
    (one). Each failed exactly the test written for it.
- **Recorded, not changed.**
  - The comparison writes and re-validates every block twice (once to key it, once as the reader checks the writer's
    output) and keeps an `int[n+1, m+1]` table: bounded by `BlockDocumentLimits.MaxTopLevelBlocks`, so at worst about
    2,000 validations and 4 MB for one call. PP5.12's compare route owes a rate limit; a hash instead of the canonical
    string would trade CPU for memory and was not worth the churn.
  - `PostsUnitOfWork` duplicates `RecipesUnitOfWork` line for line; backend.md prescribes a unit of work per module, so the
    type is right. A third module is the moment to put the body in `Managers/Persistence` and leave each module the seam.
  - A body built in code holding half a surrogate pair is written as U+FFFD by PP5.2's encoder rather than refused. Pinned
    by a test. Unreachable: every body comes from the reader, which refuses it, or from this reader.
  - History is never pruned, and the window plus the identical-hash rule are its only brakes. A client saving a changed
    character every five minutes grows a post's history for as long as it keeps going; the save route owes a rate limit
    (PP5.6) and PP14 decides whether history counts against storage.
  - `IX_PostRevisions_Kind` has no `INCLUDE (ContentHash)`, to avoid regenerating a migration the local run may hold.
- **Hand-offs.**
  - PP5.6:
    - wire autosave to `SaveDraftRevisionAsync` - or compose `PostRevisionRules` inside its own save, so the working copy
      and its history are one transaction;
    - SITE-010 belongs in a facade, never a controller: thread the account through, add `post-not-yours` (403, answered only
      once the post is found on the caller's site), and give it role and two-site tests. PP18 needs the same seam, since
      the publishing API goes through the same facades;
    - a restore writes a body and the post's text: run the restored snapshot through the same validation a save uses, and
      re-check that referenced media and recipes are the site's own (content.md) - a restore is a save, not a read;
    - delete-draft becomes archive for a post that has history (`Restrict`), and `UX_Posts_Slug` must then release an
      archived post's slug, or a blogger is told a slug is taken by a post they can no longer see;
    - a `PostVersion` text form mirroring `RecipeVersion`, so the wire field and the validated field have one name and one
      spelling; bind ids as `Guid` from the route and query, never these records;
    - `[Idempotent]` on restore with the full answer set, and the save route described as safe to retry; rate limits per
      post and per site; the route answers the post after a restore (its version and its words).
  - PP5.12: the history, compare, and restore routes with `AssertIndistinguishableAsync`; pair a `removed` with the
    `added` that follows it if the screen wants one change; any inline word diff is the screen's.
  - PP5.14: writes `Published` revisions in this table (the check already admits them) and pins their ids; its snapshot
    adds the referenced recipe revisions, media, and taxonomy under a new `SnapshotVersion`, keeping the format-1 arm.
  - PP5.5 and PP6.1: taxonomy and images join the snapshot the same way, under a new `SnapshotVersion`.
  - PP5.9: a block kind ever retired would make an old comparison throw; a format bump must keep every older arm.
  - PP19.11a: erasure lists `PostRevisions` and changes its trigger on purpose.
- **Not verified or left.**
  - `aspire run` was not restarted, because the owner's own run is up. Its migration job applies `PostRevisions` when it
    next runs; the integration tests apply it through the real migration service on every run.
  - Two `MigrationWorkerTests` fail on this machine - they fail the same way at the base commit `7c80c4b` in a clean
    worktree, with none of this prompt's code in the tree - so they are untouched here and unrelated.
  - `dotnet format` was run on the changed and new files, not the whole solution.
  - No screen, no route, and so no `aspire run` walk-through: there is nothing to try by hand until PP5.6.
- **Tests.** `Posts/PostRevisionModelTests` (the table, its key, indexes, checks, trigger, the kind numbers, and every post
  column frozen or left out on purpose); `Posts/PostSnapshotTests` (two goldens with their hashes, a field's escaping
  golden, the golden read back and rewritten, the bytes ASCII, the wording corpus through every field and the body, a
  CsCheck property that any well-formed text round-trips and rewrites identically, a lone surrogate refused at every field,
  the body embedded as its own writer writes it, a snapshot of a row, and the reader's refusals);
  `Posts/PostRevisionRulesTests` (the window, the clock backwards, offsets, versions, repeats, numbering and overflow, a
  new revision, what a restore keeps and applies, and the cursor); `Posts/PostRevisionDiffTests` (fields exactly, 13 block
  edits as one readable script each, where each block was and is, a change that only the canonical JSON would catch, every
  block kind compared on its own, determinism, and a 400-block post with one edit); `Posts/PostRevisionContractTests`
  (every wire name pinned under the hosts' serializer, every value of every wire enum, a compared block on the wire, and
  every validator by field and message, accepted and refused); `Posts/PostRevisionsFacadeTests` (54 cases: the first save,
  coalescing and its window, repeats, both kinds, the wording corpus, stale versions ahead of both decisions, not found,
  validation, landed and transient retries, a failed commit, cancellation, saves and restores at once, a save waiting on an
  edit that holds the row, paging, comparison including the working copy and a post of every block, restore in all its
  shapes, a morning's autosaves, a body that is not ours, a format this build never wrote, and every call with no site);
  `Persistence/PostRevisionSchemaTests` (the trigger against every column, a delete and a bulk delete, each check by name,
  nulls, the unique number, another site's post, no post at all, `Restrict` through EF Core and raw SQL, a whole snapshot
  byte for byte, the migration's shape, and the rollback guard); `TwoSite/PostRevisionsTwoSiteTests` (the append-only
  floor, the locked read and its lock modes with a twin, every revision read, A's post answered to B exactly as a post
  that never existed on all four calls with A's row proved untouched, A's revision no revision of B's post, twin ids
  numbered per site, and a save never a repeat of another site's). `AppendOnlyGuardTests`, `SiteOwnershipModelTests`,
  `MigrationServiceRegistrationTests` and `TwoSiteHarness` list the new table; `BlockDocumentJsonTests` gains the stored
  reader's refusals and its round trip.
- **Verification.** `dotnet build PantryPress.slnx`: 0 warnings, 0 errors. `dotnet test` over the affected suites (Posts,
  Recipes, Persistence, TwoSite, module boundaries): 3,022 of 3,025. The three failures are all pre-existing and untouched
  here - PP4.16's recorded `RecipeJsonLdCorpusTests` blocker, and two `MigrationWorkerTests` that fail the same way at the
  base commit `7c80c4b` in a clean worktree. `MigrationServiceRegistrationTests` lists `PostRevisions` as the seventeenth
  migration with no pending model changes, and the integration suites run against the schema the migration service
  applied. `dotnet format PantryPress.slnx --verify-no-changes` on every changed and new file: clean. Four mutations, each
  caught by the one test written for it.

### PP5.5 Categories and tags - done

```text
SCOPE: Add site categories (seeded from course, cuisine, diet, season) and tags with stable slugs, plus CRUD.
CONSTRAINT: POST-004; Template C and B.
BEHAVIOR: Plan, wait for approval, implement with two-site tests.
```

*PP5.5 delivery note (2026-11-26):* the plan was approved as written, with its seven defaults (one table for both kinds,
slugs unique per site and kind, no auto-suffixing, seeding as an explicit action, Editor-and-above writes, a removal that
comes off its posts, and the description column now). Delivered as planned, plus the review fixes below.

- **Shipped.** Two site-owned, private tables in `Modules/Posts/` (PP-D06): the words a blogger files posts under, which
  page data never reads.
  - `PostTerm` (`ISiteOwned`): `Kind` (Category 1, Tag 2), `Name` as written, `Slug`, `Description`, created and updated
    times, and a `rowversion`. Key `(SiteId, Id)`; `UX_PostTerms_Slug (SiteId, Kind, Slug)` unique and
    `IX_PostTerms_Kind_Name (SiteId, Kind, Name)`; five checks. The slug is `nvarchar(100)` under
    `Latin1_General_100_BIN2` for PP5.3's proved reason; the name is `nvarchar(60)` under `Latin1_General_100_CI_AI`, so
    the list's order and its keyset paging never depend on the server's default. No foreign key at all.
  - `PostTermLink` (`ISiteOwned`): `(SiteId, PostId, PostTermId)` with `Position`, both sides referred to by site and id
    and both `Cascade`, so the database itself refuses one site's post filed under another's word and no post is left
    filed under a word that is gone. Nothing writes it here: a post's save does (PP5.6).
  - `Business/` (pure): `PostTermSlugs` (the one shape, and the one way a name becomes an address - accents folded on
    purpose, a name with nothing usable asked for an address instead), `PostTermRules`, `PostTermCursor` (keyset on name
    and id), `PostVersion` (now the module's one version reader, which `PostRevisionRules` defers to), `Seasons`, and
    `StarterCategories`.
  - The seam: `PostTermRepository` (six reads, including the `FromSql` keyset page that names the site itself, and the
    add and remove), two new methods on `PostsUnitOfWork`, `PostTermsDataLayer`, `PostTermsFacade` behind
    `IPostTermsFacade` (list, get, create, update, delete, the starter offer, and adding from it), four validators, six
    errors on `PostErrors`, and `PostTermLimits`, all registered by `AddPosts()`.
  - Routes: `CategoriesController` and `TagsController` under `/api/v1/sites/{siteSlug}/…` - list, get, create, change,
    remove, and for categories `GET` and `POST …/categories/suggestions`. Reads need `SiteAuthor` (the editor's sidebar
    offers the words), writes `SiteEditor`; every write takes `Idempotency-Key`. Two new per-account limits
    (`post-terms-read` 120, `post-terms-change` 60) and the site-lookup ceiling raised 600 → 800 with its sum rewritten.
  - Migration `PostTaxonomy` (`20261126191127`), the eighteenth: two tables, three indexes, nothing else, and a rollback
    that refuses while any filing (51019) or word (51020) exists. Reviewed as Template K and approved: additive, no
    backfill, no destructive operation, no cascade cycle (the two Cascade paths come from unrelated roots), and free of
    deployment order because the only readers ship with it.
  - No outbox, audit, or entitlement: arranging shelves changes nothing a reader sees until page data is rebuilt, and
    nothing here is gated.
- **The starter offer.** The words are not copied: the facade asks `IRecipesFacade.GetVocabulary()` for the courses,
  cuisines, and diets (PP4.1) and adds Posts' own four seasons, so a word corrected in the vocabulary is corrected in
  the offer with it. Allergens are left out (an allergen is a warning, not a shelf). Each group says whether it is
  recommended - the courses and the seasons, not the 25 cuisines - and each word says whether the site already holds its
  address. Adding is idempotent: asking twice adds nothing the second time and names the held words back. One new module
  edge, Posts → Recipes, declared with its reason.
- **From review** (`site-isolation-auditor`, `architecture-reviewer` as Template K, `api-contract-checker`,
  `test-gap-analyzer`; no blockers from any):
  - **a change whose commit landed was answered as a conflict** - the retrying execution strategy re-sends an `UPDATE`
    whose rowversion has already moved, so a rename that was saved answered 409 `category-changed`, and a removal that
    happened answered 404, losing its count. The unit of work now asks what the word is instead of guessing: it stands as
    the save asked (or is gone, for a removal) is `Saved`, with the version the row holds; anything else is `Changed`.
    Three tests pin it, and the mutation that restores the old behaviour fails all three;
  - **a new word saved by a landed commit answered with an empty `version`**, which no later save could be read by,
    because the tracker had been cleared: the recovery now reads the rows back and gives each its version;
  - a cancelled call clears what it staged, as `RunLockedAsync` does, so nothing can go out with a later save in the
    same scope;
  - the API document said a cursor "continues only the list it came from", which is untrue - this cursor carries no
    filter, kind, or site (and must not carry a site) - so both lists now say a cursor names a position and nothing
    else, and the 400 says "not one this API wrote"; every change now says what a retry after a lost answer gets; and
    the starter add's 409 no longer tells a caller to pick a different address, since the addresses are the platform's;
  - `MaxSuggestionsAtOnce` moved to `PostTermLimits` and the slug message carries its own ceiling, so neither can drift
    from the words a blogger reads;
  - `AddPosts()` records that the host registers Recipes too; `PostTerm` records its erasure obligation (PP19.11a); the
    facade's remark about minted ids no longer overstates what holds across the starter add's attempts;
  - tests added: every validator rule by field and message and every accepted shape (`PostTermContractTests`, 57 cases);
    the unit of work's own answers - a clash no check could see, a change onto an address taken underneath, a word moved
    or removed underneath, both landed-commit cases, a save that breaks something else being thrown, the starter add's
    retry and its three-attempt bound, and the recovery's reads proved the entered site's (`PostTermSaveRecoveryTests`);
    creates racing for one address and changes at once; an Editor's writes; a retried create and removal with and without
    a key; one key never replaying the other site's answer; both allowances as per-account buckets across a caller's
    sites; the list's and a write's refusals over the wire; cancellation; the default page; a cursor past the last word;
    nothing audited or queued; the cursor's hand-built refusals; the slug cut's window on both sides; the offer fitting
    in one request; and the write-refusal loop run over tags as well as categories.
- **Recorded, not changed.**
  - `PostTermLink` has no database backstop for one position per kind, because the kind is the word's, not the row's:
    PP5.6's save owns that order. Carrying `Kind` on the link row would make `(SiteId, PostId, Kind, Position)` unique
    and is a migration if it is ever wanted.
  - `IRecipesFacade` is wider than the one pure call this needs, so every categories or tags request builds Recipes'
    object graph (no I/O). A narrow vocabulary contract in Recipes' `Contracts/` is the tidy fix and belongs with a
    Recipes prompt.
  - House-wide and pre-existing, now on six more routes: the idempotency convention's added 400, 409, and 422 carry no
    descriptions, and a non-GUID id answers the host's `not-found` rather than a code the route declares.
  - A sustained race could exhaust the starter add's three attempts and answer a bare 409 naming no address; its own
    description says what to do about it.
- **Hand-offs.**
  - PP5.6: a post's save writes `PostTermLink` rows inside the post's lock, with the post's version as the token,
    checking every id is the site's own (the join refuses it anyway); it owes the order of a post's words per kind, and
    the taxonomy belongs in the post snapshot then, under a new `SnapshotVersion` keeping the format-1 arm (PP5.4's
    hand-off). A term slug needs no route-word check: PP8 prefixes taxonomy archives, because posts own `/{slug}/`.
  - PP8.1 and PP8.3: taxonomy page data, and the purge a rename or a removal owes through the outbox - nothing here
    purges anything. PP8.6's menus read these words.
  - PP5.15: a term's slug changed on purpose leaves no redirect behind yet.
  - PP10: the launch flow is the first caller of the starter offer; `recommended` is the server's word on what to tick.
  - PP18: if the publishing API ever writes taxonomy, the role check must move into the facade, which today leaves it to
    the route's policy.
  - PP19.11a: erasure lists `PostTerms` and `PostTermLinks`, the filings first.
- **Not verified or left.**
  - `aspire run` was not restarted: the owner's own run is up, and its migration job applies `PostTaxonomy` when it next
    runs. The migration was applied by hand to a throwaway SQL Server container to prove it runs, and the integration
    tests apply it through the real migration service on every run.
  - No screen, so no `aspire run` walk-through: there is nothing to try by hand until PP5.11.
  - `dotnet format` was run on the changed and new files, not the whole solution.
- **Tests.** `Posts/PostTermModelTests` (both tables, keys, indexes, checks by name and text, columns, collations, kind
  numbers, tokens, and the link's two cascading keys); `Posts/PostTermSlugsTests` (the shape, 19 derivations, names no
  address can be made from, broken UTF-16, the cut window either side, the wording corpus, and a CsCheck property that a
  derived address is always well formed and deterministic); `Posts/PostTermRulesTests` (what a new word is, a rename that
  keeps its address, a change that is no change, case and accents as changes, versions, and the cursor including bytes
  this server never wrote); `Posts/StarterCategoriesTests` (the four groups in order, the vocabulary's own codes and
  names, allergens left out, recommended groups, held flags, de-duplication, words that could not be categories, and the
  offer fitting one request); `Posts/PostTermContractTests` (every rule by field and message, every accepted shape, and
  each message naming its limit); `Posts/PostTermsFacadeTests` (35 cases: addresses derived and chosen, taken addresses
  per kind, a category and a tag sharing one, ids answering only about their kind, renames, moves, stale versions,
  no-op changes, removals and their counts, the list's order and paging including twins by name, the offer, adding from
  it twice, refusals, cancellation, nothing audited or queued, and every call with no site);
  `Posts/PostTermSaveRecoveryTests` (11 cases: the database's own answers, both landed commits, the races, and the
  rethrow); `Persistence/PostTermSchemaTests` (37 cases: words back exactly, the wording corpus, uniqueness per kind,
  18 refusals one check at a time, truncation through EF Core and raw SQL, the migrated columns, the filings' keys and
  cascades both ways, the migration's shape, and the rollback guard both ways); `TwoSite/PostTermsTwoSiteTests` (the
  floor for both tables, every read path, another site's address never taken or held, the count never crossing, B's post
  refused under A's category and tag by id and past EF Core, the same address on two sites, A's word answered to B as
  one that never existed, twins by id, and the offer per site); `TwoSite/PostTermsApiTwoSiteTests` (15 cases over
  ApiService). `SiteOwnershipModelTests`, `MigrationServiceRegistrationTests`, `ApiServiceHostTests`,
  `IdempotencyConventionTests`, `ModuleBoundaryTests`, and `TwoSiteHarness` list the new tables, routes, edge, and
  limits. New test helper: `TwoSite/LandedSaveFault`, a save whose statement lands and loses its answer, aimed by
  statement text because EF Core opens no transaction for a one-statement save.
- **Verification.** `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0
  errors. The affected suites - Posts, Modules, TwoSite, Api, Persistence - 1,915 of 1,917. The two failures are
  `MigrationWorkerTests`, pre-existing and untouched here. `MigrationServiceRegistrationTests` lists `PostTaxonomy` as
  the eighteenth migration with no pending model changes. The two `MigrationWorkerTests` failures were reproduced at the
  base commit `26cb0b9` in a clean worktree, with none of this prompt's code in the tree, so they are unrelated.
  `dotnet format PantryPress.slnx --verify-no-changes` on every changed and new file: clean. Mutations: the
  landed-commit answer restored to its old behaviour fails all three tests written for it.

### PP5.6 Post CRUD endpoints - done

```text
SCOPE: Add create, read, save draft, list, and delete-draft post endpoints with role checks.
CONSTRAINT: POST-004, SITE-010; Template B.
RESTRICTION: Authors see and edit only their own posts.
BEHAVIOR: Plan, wait for approval, implement with role and two-site tests.
```

*PP5.6 delivery note (2026-11-26):* the plan was approved as written, with its six defaults (a soft delete that releases
the address, an Author answered 404 rather than 403, a derived address that counts up while a sent one never moves, taxonomy
written but not frozen, the byline's rules, and the list's filters). Delivered as planned, plus the review fixes below.

- **Shipped.** The request seam for a site's posts, in `Modules/Posts/`.
  - Routes on `/api/v1/sites/{siteSlug}/posts`: `POST` (create), `GET` (list), and on `.../{postId:guid}` `GET`, `PUT`
    (save the working copy), `DELETE` (to the trash), plus `POST .../{postId}/restore`. Every route needs `SiteAuthor`;
    who may reach a post is the facade's, from the caller's role, so PP18's publishing API goes through the same seam.
    Every write takes `Idempotency-Key`.
  - `Contracts/IPostsFacade.cs`: `PostContent`, `UpdatePostRequest`, `ListPostsQuery`, `PostDetail`, `PostSummary`,
    `PostSummaryPage`, `PostTermRef`; three new errors on `PostErrors` (`post-slug-taken`, `post-deleted`,
    `post-not-draft`); `PostLimits` gains the per-post ceilings, the page sizes, and the search's length.
  - `Business/` (pure): `PostSlugs` and `ReservedPostSlugs` (the shape, the derivation, the counting up, and the site's
    own words), `Slugs` (the shaping both kinds of address share, which `PostTermSlugs` now defers to), `PostEditor` and
    `PostEdit` (who reaches what, who may move a byline, what a save writes and never writes, the filing's order, and the
    words that are not the site's), `PostListFilter` and `PostListCursor`, `PostMessages`, `PostDetails`, and a
    `PostSnapshot.Of(PostId, PostEdit, string)` that builds the prospective snapshot **without touching the row**.
  - The seam: `PostsDataLayer`, `PostRepository` (`SlugHeldAsync`, `HeldSlugsAsync`, `ListPageAsync`, `StageChanged`),
    `PostTermRepository` (`HeldIdsAsync`, `FiledUnderAsync`, `FilingAsync`, `AddLink`, `RemoveLink`), `PostsFacade`,
    three validators with `PostContentRules`, all registered by `AddPosts()`.
  - `Post.DeletedAt`, `UX_Posts_Slug` filtered on `[DeletedAt] IS NULL`, `IX_Posts_List (SiteId, UpdatedAt, Id)`,
    `CK_Posts_DeletedAt` (a deleted post is a draft, deleted after it was made), and migration `PostDeletion`
    (`20261126211535`), the nineteenth: one column, one check, one index dropped and two created, nothing destructive, and
    a rollback that refuses while any post is in the trash (`THROW 51021`, under `TABLOCKX, HOLDLOCK`). Reviewed as
    Template K.
  - Sites gains `ISiteMembershipFacade.IsActiveMemberAsync(AccountId, CancellationToken)`: it takes no site and reads
    `ISiteContext.Required`, so it can only ever answer about the site the request entered, and answers nothing but yes or
    no, so an id tells a caller nothing about whose it is. One new module edge, Posts → Sites, declared with its reason.
  - `ApiOpenApi` describes the block tree (`BlockDocumentInput`, `BlockNodeInput`, `BlockMarkInput`, and the stored body's
    `JsonElement`) and drops the binder's extension-data bucket, which is PP5.2's hand-off.
  - Three new per-account limits - `posts-read` 120, `posts-save` 120, `posts-create` 30 - and the site-lookup ceiling
    raised 800 → 1,100 with its sum rewritten.
  - No outbox, audit, or entitlement: editing a working copy changes nothing a reader sees (PP-D04), and the purge a
    published post owes is PP5.14's.
- **How a save holds together.** Every save takes the post's row lock, decides **everything before it writes anything** -
  so a refused attempt stages nothing and the row is exactly as it was read - and then writes the working copy, the
  `PostTermLink` rows, and the draft revision in one transaction. The post's row is staged changed whatever moved, so its
  one version guards its words, its byline, and its filing alike (recipes.md's rule, kept for posts), and a save that only
  refiles a post still answers with a version its next save can be read by. The words are compared first: a save holding
  exactly what the post holds - a retry whose answer was lost, an autosave with nothing new, or the retry of an attempt
  whose commit landed - writes nothing at all, whatever version it sent. History coalesces as autosave's own call does
  (PP5.4), so a morning's typing leaves a history a person can read.
- **What differs from the plan.**
  - **A save that the database refuses is asked about rather than crashed on.** `PostsUnitOfWork.RunLockedAsync` gained a
    `refused` hook: when a commit breaks the unique slug index (two posts racing for one address) or meets a filing row a
    concurrent category removal cascaded away, the facade asks the database what is true now - as PP5.5's word saves do,
    rather than reading error numbers - and answers `post-slug-taken` or `post-changed`. Without it both races were 500s.
  - **A new post is the caller's unless a byline was sent**, for every role, not only an Author's. A post nobody is the
    author of would be a post no Author could reach, and nobody writes one meaning it to have no byline. The cost is
    stated on the contract and the route: a *save* with no `authorId` clears the byline, so the editor sends back what it
    read.
  - `PostTermSlugs`'s shape and derivation moved into a shared `Slugs` helper rather than being copied, since a post's
    address and a word's are shaped the same way. Behaviour unchanged; PP5.5's tests hold it to that.
- **From review** (`site-isolation-auditor`, `api-contract-checker`, `architecture-reviewer` including Template K; no
  blockers from any, and the migration was approved as written).
  - **A refused save now explains itself or is let out as the bug it is.** The refusal hook answered `post-changed` for
    anything the database refused, which would have told a blogger to reload a save that no reload could fix - a check
    constraint broken by a clock that had gone backwards, say - and would have said "this post was changed" about a post
    that did not yet exist. It now answers in order: a taken address; a category or tag the save named that the blog no
    longer has, at that id's own place in the list; and, only for a save of a post that is there and only when the
    version it read is no longer the row's, `post-changed`. Anything else raises `UnexplainedPostSave` and the unit of
    work lets the database's own failure out with its own stack. Six tests, including the clock-skew case.
  - **A derived address lost to a race no longer says "pick a different one".** `post-slug-taken` is for an address the
    blogger sent; one derived from the title asks for an address of its own, because they typed a title.
  - **A recipe card is checked as the site's own** (RCP-009, content.md, which named this prompt): `IRecipesFacade`
    gains `FindOwnedAsync`, which takes no site and no account and answers which ids are the entered site's recipes, and
    a save refuses each card that names anything else at that card's own JSON path. One new module edge reason, Posts →
    Recipes. The photos an image or a gallery names are **not** checked and cannot be until PP6.1 gives them a table;
    `BlockReferences.Media` is written and says so, so PP6.1 inherits it rather than discovering it.
  - **The list no longer reads every body.** `ListPageAsync` projects to `PostListed`, the columns the list shows, so a
    page of a hundred posts no longer pulls a hundred bodies out of the database to drop them.
  - Delete and restore stage the post's row explicitly rather than leaning on EF Core's tracking, which is the one way
    the twin repositories in Posts and Recipes differ.
  - **The restore's advice was a closed loop**: it told a blogger to re-address the trashed post, which a save refuses
    (`post-deleted`). It now says to move - or delete - the post that took the address, and `IPostsFacade` records this as
    the one rough edge of releasing the address, with the screen's part handed to PP5.11 and a restore that could carry a
    new address handed to PP5.15.
  - **The byline rule reached the document in one place and overstated it there**: the create said nothing, and the save
    said a missing `authorId` clears the byline, which is false for an Author. Both now say what they do, and a contract
    test pins each.
  - The block tree's description was pinned to the `JsonElement` type, so it would have called an attribute's value a
    block document. Stored block JSON now has a description of its own, worded for a whole document and for the single
    node PP5.12 will carry, and the request's tree keeps its own on the three types the reader refuses documents with.
  - `DELETE` no longer declares `post-changed`, which its refusal path can no longer answer; `PostErrors.PostNotFound`'s
    own doc now names the case its routes advertise.
  - Tests added: the five reads not run through `AssertReadPathIsolatedAsync` are now run with no site entered as well;
    the held-address read proves both legs in one test; `IsActiveMemberAsync` has a test of its own contract, including
    that it throws with no site rather than answering false; the cursor's `mine` leg; `PostSaveRecoveryTests` (7 cases
    over two new helpers, `VanishingWord` and `RacingPost`); three recipe-card cases; and the contract tests above.
  - **Refuted, and recorded here because it was raised:** `RecipesFacade.UpdateAsync` appeared to commit a nutrition
    change on a stale save. It does not - `RecipeRepository.FindLockedAsync` reads `AsNoTracking`, so the mutation is on
    a detached row and nothing is staged until after the version check. Nothing changed in Recipes but
    `FindOwnedAsync`; its safety resting on that `AsNoTracking` is worth a comment the next Recipes prompt can add.
- **Recorded, not changed.**
  - **Pre-existing and house-wide:** the version a post answers with is its raw SQL Server `rowversion`, whose counter is
    database-wide, so the delta between two of them tells a caller how many rows the whole database wrote in between -
    an inference channel on platform-wide write volume, no content and no cross-site read. Recipes, categories, tags,
    and revisions all carry a version the same way (PP4.11), and PP5.6 widens it from one row per read to a page. Making
    the wire token opaque is one change in `PostVersion`, and belongs to whichever prompt decides it is worth making.
  - **Outside this prompt, now on six more routes:** an admin write reaches a site whose status is `ReadOnly`,
    `Suspended`, or `Offline`, because only the public tier consults `PublicSiteStatus`. BILL-005 puts that gate at PP14;
    the post routes join the list it will need.
  - The `status` query parameter binds through MVC's enum converter, so `status=2` and `status=Draft` are accepted though
    the document declares only the four kebab-case names. It is the admin surface's first enum on a query string; a
    kebab-aware binder is a seam of its own.
  - `ReservedPostSlugs` is enforced by the validator alone, unlike a site's reserved slugs, which the database refuses on
    any write (`sites.md`). Every path to a post's address runs the validator, and a restore from history keeps the
    address the post has, so there is no way round it today - but the asymmetry is deliberate rather than overlooked.
  - `StageChanged` is `db.Update`, as Recipes' is, so a save that moves only the filing still rewrites the body column.
    Narrowing it to one property would be cheaper and would stop working the moment a row arrived detached.
  - The title search is a leading-`%` `LIKE`, so a search scans the site's posts. Fine for a blog, and PP8's search index
    is where it stops being so.
  - PP5.4 asked for rate limits "per post and per site"; the three new allowances are per account across a caller's
    sites, as every site route's are. The brake on history growth is the coalescing window, not the limit.
  - The `PostTermSlugs` → `Slugs` extraction is this prompt's one rider: `PostTermSlugsTests` was re-run unchanged, and
    the two kinds of address differ only in their ceiling, which is the same number today.
  - The body is read twice per save: once by the validator for its messages, once by the facade for the document it keeps
    (PP5.2's hand-off says exactly this). Both reads are pure, and only the canonical form of what the reader returned is
    ever stored.
  - The trash is never emptied: a deleted post's row, its filing, and its history stay for good, because history is
    append-only. Tiny, and PP14 decides whether it counts against storage.
  - The list carries no categories or tags, and no filter for them: a page of them would be a query per post, and no
    screen asks yet.
  - A restore (PP5.12) still does not move the filing, for the same reason it does not move the slug: the snapshot stays
    at format 1 until PP5.14.
- **Hand-offs.**
  - PP5.11: the editor sends the whole post back as it was read - `authorId` included - and the save answers `revision`
    (`created`, `coalesced`, `unchanged`) so the screen can tell a version that was kept from a save that belongs with the
    last. A post in the trash reads with `deletedAt` set and refuses a save (`post-deleted`).
  - PP5.12: the history, compare, and restore **routes** are PP5.12's, with `[Idempotent]` on restore and
    `AssertIndistinguishableAsync`; a restore must answer with the post itself (PP5.4's hand-off).
  - PP5.14: publishing sets `FirstPublishedAt`, re-checks a recipe card and a photo as the site's own, writes the
    `Published` revision, and adds taxonomy, media, and the referenced recipe revisions to the snapshot under a new
    `SnapshotVersion`, keeping the format-1 arm. It also owns whether a published post may be deleted at all.
  - PP6.1: a photo a body names is checked as the site's own where the save is made, the way a recipe card now is -
    `BlockReferences.Media` already finds them and says nobody checks them yet.
  - PP14: the admin post routes join the list of writes a site in `ReadOnly`, `Suspended`, or `Offline` must not take
    (BILL-005), which no admin route checks today.
  - PP5.15: a redirect compares the last **published** slug, never the working copy's, and must decide whether a new post
    may take a slug a redirect holds - and whether a deleted post's released address owes one.
  - PP8: every route the public site answers on at its root joins `ReservedPostSlugs` in the same prompt as the route, and
    its version rises. PP10's site pages share `/{slug}/` with posts, which neither table's index can see.
  - PP18: the publishing API resolves the site from its key and goes through `IPostsFacade`, which already decides
    SITE-010 itself; it owes a decision on which account a key's writes are "by".
  - PP19.11a: erasure clears `Posts.AuthorAccountId`, which is the only account data a post holds.
- **Deployment.** The migration is forward-compatible both ways: old code never writes `DeletedAt`, so under the new
  schema it writes null and behaves as before, and the filtered index only relaxes uniqueness. So roll the **code** back,
  never this migration - its rollback refuses while anything is in the trash on purpose. The unique index is dropped and
  rebuilt, and the check added, under Sch-M on `Posts`: metadata-only at today's size, and the next index change on this
  table should not inherit the habit silently.
- **Not verified or left.**
  - `aspire run` was not restarted: the owner's own run is up, and its migration job applies `PostDeletion` when it next
    runs. The integration tests apply it through the real migration service on every run.
  - No screen, so no `aspire run` walk-through by hand: the routes are exercised over ApiService in the tests, and there is
    nothing to click until PP5.11.
  - `dotnet format` was run on the changed and new files, not the whole solution.
- **Tests.** `Posts/PostSlugsTests` (38 cases: the shape and what is not one, look-alike letters, the derivations, titles
  no address can be made from, the cut at the column, the counting up and its determinism, a front cut back without a
  stranded hyphen, and the reserved list pinned and proved to hold only real addresses); `Posts/PostEditorTests` (who
  reaches what by role, the byline's four rules, what a save writes and the four things it never writes, the canonical
  body, the filing's order per kind, and the unknown-word errors at their own places); `Posts/PostListCursorTests` (a
  cursor read back, its bytes pinned, each part of the filter telling one list from another, a search's spelling, and
  everything that is not a cursor); `Posts/PostContractTests` (99 cases: every rule by field and message, every accepted
  shape, the cursor against its own filter and not another's, a refused search that is not also a refused cursor, every
  message naming its limit, every status's wire name, and the field names a post answers with);
  `Posts/PostsFacadeTests` (46 cases over the migrated database: a new post and its first version, the byline's defaults
  and refusals, members who do not write here, derived and chosen addresses, a word of the other site or the other kind,
  a post read whole, an Author's reach on all four calls, a save's words and filing and version, a repeat that writes
  nothing, a save that moves only the byline or the filing, a stale version with the row proved untouched, coalescing
  through a window and past it, refiling, an address kept and an address refused, where a post stands never moving, the
  trash and what it frees, a published post refused, nothing edited in the trash, a restore and its taken address, the
  list's order, paging, filters, search with accents and a wildcard, an Author's list, cancellation, nothing audited or
  queued, every call with no site, a stranger, and the wording corpus); `Api/PostsApiContractTests` (17 cases: every
  declared answer, the `Location` header, one answer for every id a caller may not reach, the taken-address and
  stale-version words, the trash's words, the limits spelled out, the list's parameters and the truth about its cursor,
  every field name, and the block tree described with no extension-data bucket);
  `Persistence/PostDeletionSchemaTests` (12 cases: the day read back, the check broken four ways one at a time, an address
  released and two deleted posts sharing one, two live posts refused, a restore into a taken address refused by the index
  itself, the migrated indexes read from `sys.indexes`, the migration's five operations in order, and the rollback guard
  both ways); `TwoSite/PostsTwoSiteTests` (extended: every read a route makes proved isolated with one id on both sites,
  an address another site holds free here, the trash per site, the filing join and the held-ids read, and twin ids read
  apart); `TwoSite/PostsApiTwoSiteTests` (11 cases over ApiService: a list of the site's own posts and a cursor that
  positions no other, the other site's post indistinguishable from an unknown id on all four routes, someone else's post
  indistinguishable from one that never existed for an Author, a stranger and a suspended member indistinguishable from
  no site at all, an account carrying each site's own role, a post never filed under another site's word, the same address
  on two sites, one key never replaying the other site's answer, the trash per site, the role matrix, and each allowance
  one bucket per account). `PostModelTests`, `PostRevisionModelTests`, `MigrationServiceRegistrationTests`,
  `ApiServiceHostTests`, `IdempotencyConventionTests`, `ModuleBoundaryTests`, `SitePolicyTests`, and `TwoSiteHarness` list
  the new column, indexes, check, migration, routes, edge, and limits.
  New test helpers: `TwoSite/VanishingWord` (a category removed through a connection of its own while a save is filing a
  post under it) and `TwoSite/RacingPost` (a second post taking an address in the same moment). `LandedSaveFault` is
  **not** usable here - it throws from an open reader, which a transactional save cannot roll back - so the landed-commit
  cases use `LandedCommitFault`, seeding with the ordinary harness so the fault meets the facade's own commit.
- **Verification.** `dotnet build PantryPress.slnx`: 0 warnings, 0 errors. The affected suites - Posts, Api, TwoSite,
  Modules, Persistence, Recipes - 3,849 of 3,852. The three failures are all pre-existing and untouched here, and all
  three were reproduced at the base commit `babcbbe` in a clean worktree with none of this prompt's code in the tree:
  PP4.16's recorded `RecipeJsonLdCorpusTests` blocker and two `MigrationWorkerTests`.
  `MigrationServiceRegistrationTests` lists `PostDeletion` as the nineteenth migration with no pending model changes, and
  the integration suites run against the schema the migration service applied.
  `dotnet format PantryPress.slnx --verify-no-changes` on every changed and new file: clean. Two mutations, each caught by
  the tests written for it: the refusal answering `post-changed` for anything it cannot explain fails all three cases
  written for it, and an Author reaching every post fails four across the pure rules, the facade, and the routes.

### PP5.7 Editor component - done

```text
SCOPE: Add the block editor component in pantrypress-admin with the POST-002 schema, toolbar, and
keyboard shortcuts.
CONSTRAINT: POST-001, POST-002; add-editor-block; Template H.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*PP5.7 to PP5.11 delivery note (2026-11-27):* PP5.7's plan was approved as written. The owner then asked for PP5.8 to
PP5.11 in the same turn with one round of end-to-end testing, so those four were built without their own plan stops,
on the defaults named in each note below. One delivery for all five; reviewed together (`design-review`,
`api-contract-checker`).

- **Shipped (PP5.7).** `features/posts/editor/`: `ppa-block-editor` (a named multi-line text box, a visible label, the
  hint, a polite live region for a body error, `aria-invalid` and `aria-describedby` from the screen's error),
  `ppa-block-editor-toolbar` (one `pp-toolbar` tab stop; Insert after it as a disclosure), `ppa-link-dialog`,
  `block-editor-engine.ts` (TipTap behind `BlockEditorHandle`, loaded when the editor opens), `post-schema.ts` (the PP5.2
  set from single extensions; our own `link` mark, `href` only), `block-links.ts` (`readLink`), `same-json.ts`, and
  `/editor-sandbox` (development builds only). TipTap 3.35.0 pinned exactly (`@tiptap/core`, `pm`, `extensions`,
  `extension-list` and the six node and mark packages). ESLint keeps `@tiptap/*` and `prosemirror-*` in the engine and
  schema files alone, and out of `pantrypress-site` and `pantrypress-ui` (proved by a probe file each way).
  `@pantrypress/ui` gains eight icons and a pressed state on `pp-button` and `pp-icon-button` (`aria-pressed`, every
  variant, shown in the showcase).
- **The PP5.2 hand-offs, met.** Link trimmed to `href`; `orderedList` without `type`; a list item of a paragraph and one
  list; headings 2 and 3 with no marks; links normalized and percent-encoded before they are set; `EVERY_BLOCK` loads and
  comes back byte for byte. A document the editor cannot hold (content error, or anything not given back exactly) is
  shown as far as it reads, read-only, under a notice, and reports no change.
- **Bundle.** The engine is one lazy chunk, 97.6 KB brotli (365 KB raw; PP5.1 measured 106.6 KB with TipTap's link and
  `linkifyjs`). The post editor screen is 19.3 KB brotli, the list 1.8 KB. The admin initial bundle went from 113.48 to
  114.44 KB transferred (icons, the pressed state, the posts routes and guard). No inline style, no injected `<style>`,
  `check:admin-build` clean.
- **From review.** Every major point of both reviews was fixed:
  - the body's visible label and its error tied to the text box and announced;
  - the gallery's buttons named per photo, with focus kept with what moved and the move announced;
  - the leave question worded by where saving stands, with no wait when there is nothing to send;
  - the pressed state moved into the button primitive;
  - a restore refused for a taken address says the other post must move;
  - an excerpt or search description keeps to one line, since the server refuses a line break;
  - a blank address on a saved post keeps the address it has, and padded ones are trimmed, with no save loop;
  - a save that landed with an unreadable answer reads the post again;
  - one key per new category, tag, or recipe until a final answer;
  - a word the blog already has is chosen rather than made again.

  Also fixed:
  - no forms nested inside forms;
  - Escape anywhere in the toolbar row;
  - Mod+K left to the browser where no link can go;
  - a callout's kind read once;
  - link and video dialogs no longer close on a stray backdrop click;
  - a private Vimeo link refused in plain words;
  - focus rings on the disclosure and links;
  - copy that implied publishing exists.
- **Recorded, not changed** (design minors):
  - Text, Heading, and Subheading are `aria-pressed` toggles, though they act as one of three (a radio group would fit).
  - Link is both pressed and `aria-haspopup`.
  - The disabled "Recipe card (a post holds 10)" item is not reachable by Tab.
  - A photo block shows its words, not its file name.
  - Headings typed in the post join the screen's heading list.
  - Signing out with unsaved edits clears the drafts before the browser asks to stay. The recipe editor has the same
    shape.
- **Recorded, not changed** (API, server side): `PostRevisionSaved.Id` is a `PostRevisionId` and goes out as
  `{"value": "…"}`, the only typed id on the admin surface. The client never reads it, and its fixture now holds the real
  shape. PP5.12 owes a converter or a `Guid` before its revision routes repeat it.
- **Not verified.**
  - An NVDA and VoiceOver pass, IME, and phones (PP5.1's hand-off; manual, still owed).
  - What a screen reader says when a block is selected, and the caret at a callout's label.
  - Reflow at 320 px and 200%.
  - A walk-through under `aspire run` (the owner's run was up and was not restarted).
- **Verification.**
  - `npm run lint`: clean.
  - Unit tests: `ng test` pantrypress-ui 189 of 189, pantrypress-admin 746 of 746, pantrypress-site 1 of 1.
  - `ng build pantrypress-admin` with no budget warning, and `check:admin-build` clean.
  - Prettier clean on every changed file.
  - Two mutations, each caught by the one test written for it: an unanswered save treated as final, and the list-depth
    guard lifted.
  - `npm run e2e`, all three browsers, before the review fixes: 312 of 312.
  - After the fixes: 311 of 312. The one failure is `recipe-editor.e2e.ts:438`, which failed the same way under full
    parallel load before these changes and passes 5 of 5 alone. None of its code changed here.


### PP5.8 Image and gallery blocks - done

```text
SCOPE: Add image and gallery blocks that pick from the media library (stubbed until PP6) with alt text.
CONSTRAINT: POST-002, MED-003; add-editor-block.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP5.8 delivery note (2026-11-27):* see the PP5.7 note for the shared parts.

- **Shipped.**
  - Photo and Gallery in the Insert menu, and `ppa-photo-dialog`:
    - photos are chosen from `MEDIA_LIBRARY`, with alt text per photo and the hint that empty is for decoration only;
    - a gallery is 2 to 24 photos, ordered with Move up and Move down;
    - the block is changed from Edit photo or Edit gallery, Enter, or a double click.
  - `MEDIA_LIBRARY` (`core/media/`) is the stand-in until PP6. In the app it has no photos, and the dialog says so in
    plain words. The sandbox has three sample photos.
  - Blocks show their words in the editor; the pictures arrive with PP6 and PP7.
- **Not done.**
  - A pasted web image is still dropped rather than offered for upload (PP5.1, item 5).
  - Caption, credit, and focal point are the media library's, per image (MED-003, PP6.1).
  - The missing-alt warning is PP5.13's readiness check.
- **Hand-off.** PP6.1 and PP6.2 replace `MEDIA_LIBRARY`'s factory with a client of the media routes, and PP6.1 checks a
  named photo as the site's own where the save is made.


### PP5.9 Callout, quote, list, divider, and video blocks - done

```text
SCOPE: Add tip and note callouts, quote, list, divider, and allow-listed video embed blocks.
CONSTRAINT: POST-002; add-editor-block.
RESTRICTION: Video embeds only from the allow-list; stored as provider and ID, never raw HTML.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP5.9 delivery note (2026-11-27):* see the PP5.7 note for the shared parts.

- **Shipped.**
  - Bulleted list, Numbered list, and Quote on the toolbar, with TipTap's keys and Markdown (`- `, `1. `, `> `, `---`).
    A numbered list's start is read within 1 to 9,999.
  - Tip box, Note box, Divider, and Video in Insert:
    - a callout wraps the whole top-level run of blocks the cursor is in, a list included, never a heading;
    - choosing it again changes its kind or takes the words out.
  - `ppa-video-dialog` and `readVideo`: YouTube (watch, youtu.be, Shorts, embed, nocookie) and Vimeo (page, channel,
    player) as a host and an id. An allow-listed `<iframe>` pasted in becomes a video block; any other is dropped. Never
    an address or embed code (the RESTRICTION).
- **Not done.** The embed itself is PP7.3's, built from host and id.


### PP5.10 Recipe card block - done

```text
SCOPE: Add the recipe card block that references a recipe, with create-new and pick-existing flows.
CONSTRAINT: RCP-009, POST-002; add-editor-block.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP5.10 delivery note (2026-11-27):* see the PP5.7 note for the shared parts.

- **Shipped.**
  - Recipe card in Insert, and `ppa-recipe-card-dialog`:
    - pick one of the site's recipes by title (the first 20, with search);
    - or make a new one from a title alone (`RecipesClient.create`, one key until a final answer).
  - A card names its recipe and never copies it (RCP-009). It goes in at the top level only, at most ten a post (the
    menu says why). Its title is read once per recipe for the editor alone; an unknown recipe reads "Not one of this
    blog's recipes".
- **Not done.** RCP-009's archive decision (PP4.11's hand-off: whether a recipe a published post shows may be archived)
  is server-side, and belongs with publishing (PP5.14).


### PP5.11 Post editor screen - done

```text
SCOPE: Add the post editor screen: title, editor, sidebar for slug, excerpt, images, taxonomy, author, and
SEO, with autosave status and an unsaved-changes guard.
CONSTRAINT: POST-003, POST-004, PNFR-007; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP5.11 delivery note (2026-11-27):* see the PP5.7 note for the shared parts.

- **Shipped.**
  - `core/posts/posts-client.ts` (posts, categories, tags; readers field by field) and `core/posts/post-drafts.ts`.
  - `features/posts/` with `post-form.ts`, `post-autosave.ts`, `post-editor` (title, the editor, and a sidebar), and
    `unsavedPostGuard`.
    - The sidebar holds: the address, made from the title until one is typed; the excerpt; the byline; categories and
      tags, which an Editor or Owner can add by name; and the search title and description with their character counts.
      The original address sits behind a disclosure.
    - Autosave is the recipe editor's shape.
    - Leaving with an unsaved change waits for the save, then asks, defaulting to stay; closing the tab asks the
      browser to.
  - Routes `posts` and `posts/:postId` (`new` until the first save), with Posts in the site navigation. Signing out
    forgets post drafts too.
  - `frontend-spec.md` describes the editor and the screen.
- **What differs from the prompt.**
  - The **posts list** (`post-list.ts`) is beyond PP5.11's scope. It was added because no prompt has one and the
    screen would otherwise be unreachable. It is a page at a time with New post, with no search, filters, or trash.
  - **Images:** the sidebar says featured and pinnable images wait for the photo library. `PostContent` has no field
    for them yet (POST-004; PP6.1 and PP5.14 add them).
  - **Author:** the byline is a sentence, not a choice. The members list is an Owner's alone, so a save sends back the
    byline it read (PP5.6's hand-off). A byline picker needs a members read for Editors, or names on the post.
- **Hand-offs.**
  - PP5.12 owes history, compare, and restore on this screen.
  - PP5.13 owes readiness, including a body error placed on the block its JSON path names; today it shows under the
    editor.
  - PP5.18 owes the publish panel.
  - PP14 owes the `ReadOnly` and `Offline` site states on these writes.


### PP5.12 Revision history UI - done

```text
SCOPE: Add revision history with compare and restore.
CONSTRAINT: POST-003; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

*PP5.12 delivery note (2026-11-27):* the plan was approved as written, with its defaults (each version compared with the
post as it is now, no inline word diff, a removed block met at once by an added one shown as one change, and a restore
that moves no address, byline, or filing). Delivered as planned, plus the review fixes below.

- **Shipped (server).** The history routes over PP5.4's facade, in `Modules/Posts/`.
  - `PostRevisionsController` on `/api/v1/sites/{siteSlug}/posts/{postId:guid}/revisions`: `GET` (a page, newest first),
    `GET …/compare?from&to` (a missing side is the post as it stands), and `POST …/{revisionId:guid}/restore` with
    `{ "version" }`, `[Idempotent]`. Every route `SiteAuthor`.
  - `IPostRevisionsFacade`'s list, compare, and restore take the account and the site slug and decide SITE-010 in the
    facade through `PostCaller`, the role lookup `PostsFacade` now shares. An Author's answer for anyone else's post is
    `post-not-found`, as for an id that never existed.
  - **A restore is a save:** never into the trash (`post-deleted`); its recipe cards re-checked as the site's own at the
    card's place, through `PostRecipeCards`, the check `PostsFacade` now shares; the version asked for is found before the
    caller's version is checked; and it answers `current` (the post as it now stands, whose version the next save sends)
    and `kept`, the revision holding the words it replaced.
  - **What a restore keeps is one rule**, `PostRevisionRules.KeepsFirst`, followed by the first attempt and by the retry
    of an attempt whose commit landed. The retry names the latest *draft* below the restored revision
    (`FindLatestAsync(…, below:)`), so a published revision numbered between them (PP5.14) is never what Undo puts back.
  - The history list reads only the byline to decide reach (`PostRepository.FindBylineAsync`), never the body.
  - **Wire ids are plain GUID strings** on every revision record - `PostRevisionSaved.id` (also on the post create and save
    answers), `PostRevisionSummary.id`, `PostRevisionSide.revision`, and the restore's `revision` and `kept` - closing
    PP5.7's recorded hand-off. Breaking under the pre-release rule: the OpenAPI document, contract tests, and decision log
    change together.
  - A new per-account allowance, `posts-compare` (30 a minute); the list spends `posts-read` and a restore `posts-save`.
    The site-lookup ceiling (1,100) still clears the new sum (about 1,010).
  - No migration, outbox, audit, or entitlement: history is content, and nothing a reader sees changes.
- **Shipped (admin).** `features/posts/history/`: `ppa-post-history` (the list, a page at a time, and the comparison),
  `ppa-block-preview` (a block drawn as words, no HTML), and `revision-changes.ts` (pairing, folding, labels, dates; pure).
  - The editor gains **History** in its header and the History drawer, with **Use this version** in the drawer's footer.
  - It asks first in an alert dialog defaulting to Cancel. Then every edit is saved first (`PostAutosave.settle`), the form
    is read-only while the version goes back, and `PostAutosave.restoreVersion` puts it back under one key per request.
    The editor carries on from the answer (`adopt`); words typed meanwhile are kept over it and saved next.
  - A toast offers Undo, which restores `kept` and is taken away once the post is written on again.
  - `PostsClient` gains `history`, `compare`, and `restoreRevision`, with readers that accept only the values they know.
  - `frontend-spec.md`, `content.md`, and the decision log record it.
- **From review** (`api-contract-checker`, `site-isolation-auditor`, `architecture-reviewer`, `design-review`,
  `test-gap-analyzer`; no blockers from any).
  - **Server:**
    - **the landed retry named `kept` by a different rule than the first attempt** (the revision numbered just below,
      of either kind) - both reviewers' major, fixed as above, with a test per path;
    - the recipe-card check and the role lookup were copies - now one helper each;
    - the list read the whole body - now the byline;
    - an all-zero revision id was refused under `revision` - now `revisionId`, as the route names it;
    - a stale version beat an unknown revision - the revision is found first;
    - the route text overstated the cursor and hard-coded the allowance's number - reworded.
  - **Admin:**
    - **words typed while a version went back were dropped**, including the copy on this device - the form now locks,
      and the autosave keeps anything typed;
    - **a question closed mid-restore hid its answer** - said in a toast now;
    - a post whose edit cannot be saved got "try again in a moment" for ever - the action is now disabled with what to
      fix;
    - the action sat below the whole comparison - moved to the drawer's footer;
    - a final refusal offered "Try again" with a generic title - now plain words (a recipe card the blog no longer has)
      and Close;
    - the restore key was reused for a request whose version had moved - keyed by version now;
    - Undo stayed after more writing - dismissed on the next edit;
    - focus was lost after a restore, after the last page, and when a comparison found the post gone - each now lands;
    - a change of kind, or of formatting alone, is now said in words;
    - "blocks" is "parts", the pills say what using the version does ("Comes back", "Goes", "Changes"), the drawer has one
      name ("History"), a 429 on the list says to wait, an empty "Post" section is hidden, and a drawer never shows
      another post's history after the address moves;
    - the comparison's result is announced.
  - **Tests added from review:** the restore retry's `kept` with a published revision between (both paths); the new
    reads in the two-site floor; the slug-against-entered-site guard on every call; a role on one site never reaching
    another's history; compare's `to` side; a cursor across sites; each 400 over HTTP by field; a restore into the trash
    over HTTP; `PostDetail.revision` pinned to its schema; and client cases for each outcome above.
  - **Mutations confirmed caught:**
    - the restore's reach check lifted fails three tests across the facade and the routes;
    - the retry naming the published revision fails exactly its landed case;
    - the autosave dropping typed words fails its one test.
- **Recorded, not changed.**
  - A restored version is not re-run through today's content limits (title, excerpt, SEO, `BlockDocumentLimits`): every
    revision was valid when written and the snapshot is format 1. A tightened limit or PP5.14's new `SnapshotVersion` is
    the moment to run it.
  - The newest version usually says what the post says now; it is not labelled so, because knowing would need the body
    read again or an additive `current` flag on the list. A version saying what the post says is told on choosing it.
  - "Use this version anyway" (setting unsavable edits aside, with an undo) was not built; the action says what to fix.
  - `IPostRevisionsFacade.SaveDraftRevisionAsync` is still public and decides no reach; only tests call it.
  - The history list does not have a two-site test of its rate-limit bucket beside compare's, and a restore racing a
    `PUT` of the same post has no test of its own (restores racing each other do). Both take the same row lock.
  - `.visually-hidden` is copied into the panel's stylesheet, as `recipe-paste.css` does; a library utility is the tidy fix.
  - Pre-existing, untouched: `block-editor.css` is 179 bytes over its 4 kB budget warning.
- **Hand-offs.**
  - PP5.14: a published revision joins the numbering; `KeepsFirst` and the retry's `below:` read already name drafts only.
    Run a restored snapshot through today's content rules when the `SnapshotVersion` moves.
  - PP5.13: readiness may want "the version you restore will be checked" wording if a restore ever refuses on content.
- **Not verified.** An NVDA and VoiceOver pass over the drawer and the question; reflow at 200% (320 px is covered by the
  phone test); a walk-through under `aspire run` (the owner's run was up and was not restarted).
- **Tests.** `Posts/PostRevisionsAccessTests` (new, 11 cases: Owner and Editor reach any post's history, an Author their
  own, someone else's and a post with no byline answered as one that never existed on all three calls with the row
  untouched, a stranger and a suspended member, the trash, and a recipe card nobody's, another site's, and the blog's
  own); `Posts/PostRevisionsFacadeTests` (updated for the account and the wire ids, plus `kept` and `current` on every
  restore path and the retry naming the draft with a published revision between); `Posts/PostRevisionContractTests`
  (ids as plain strings under these names, the body's one field, the version's spellings refused);
  `Api/PostRevisionsApiContractTests` (new: every declared answer of the three routes, the 404s, the optional sides,
  the retry wording, every field name, uuid ids, and the default page); `TwoSite/PostRevisionsTwoSiteTests` (the new
  reads in the floor, the slug-against-entered-site guard, and compare's newer side); `TwoSite/PostRevisionsApiTwoSiteTests`
  (new, 17 cases over ApiService: the other site's post and version, someone else's post, outsiders, a role on the other
  site, a cursor across sites, each 400 by field, the trash, a restore whose answer the next save is read by and Undo,
  one key never replaying the other site's answer, and the compare bucket). Admin: `posts-client.spec` (the three calls
  and their readers), `post-autosave.spec` (settle, restore, every outcome, keys per version, typed words kept),
  `history/revision-changes.spec`, `history/post-history.spec` (every state, focus, stale answers, axe on list and
  comparison), `post-editor.spec` (the flow, a retry with the same key, the trash, a final refusal with Close, Undo
  taken away, the blocked note); `e2e/post-history.e2e.ts` (by keyboard with focus home, Undo, Escape, Undo taken away,
  axe with contrast in both modes over the list, a comparison, and the question, and a phone).
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - The affected suites - Posts, Api, TwoSite, Modules, Persistence, Recipes - 3,894 of 3,895. The one failure is PP4.16's
    recorded `RecipeJsonLdCorpusTests` blocker, untouched here.
  - `dotnet format PantryPress.slnx --verify-no-changes` on every changed and new C# file: clean.
  - `npm run lint`: clean. Unit tests: pantrypress-ui 193 of 193, pantrypress-admin 806 of 806, pantrypress-site 1 of 1.
  - `ng build pantrypress-admin`: initial 114.96 KB transferred (was 114.44); the post editor chunk 26.4 KB estimated.
  - `npm run e2e`, all three browsers: 334 passed, 14 skipped (phone tests, Chromium only). An earlier full run had six
    WebKit axe timeouts in `recipe-editor` and `showcase`, none of this prompt's code, which passed 6 of 6 alone.
  - Three mutations, each caught by the tests written for it (above).

### PP5.13 Publish readiness check - done

```text
SCOPE: Implement the POST-006 readiness check as a deterministic domain service and endpoint.
CONSTRAINT: POST-006; ACCT-001 (an unconfirmed email address is a blocking item, from
IAccountPublishingEligibility, which PP1.2c built for this).
BEHAVIOR: Plan, wait for approval, implement with a test per item.
```

*PP5.13 delivery note (2026-11-28):* the plan was approved as written, with its three defaults: the featured-image item
waits for PP6.1; the server writes each item's message; and the admin reader and placing an item on its block are PP5.18's.
Delivered as planned, plus the review fixes below.

- **Shipped (server).** One read, `GET /api/v1/sites/{siteSlug}/posts/{postId}/readiness`, in `PostReadinessController`.
  - It needs `SiteAuthor` and has its own `posts-readiness` allowance of 30 a minute. The site-lookup ceiling of 1,100
    still clears the sum, about 1,040.
  - `IPostReadinessFacade` decides who reaches the post (SITE-010) through `PostCaller`, as a read of the post does: an
    Author's answer for anyone else's post is `post-not-found`. A post in the trash is a 409 `post-deleted`, and only a
    caller who reaches the post hears it.
  - The facade asks `IAccountPublishingEligibility` about the **caller**. `email-not-verified` and `account-not-found`
    block; any other refusal throws until it has a code of its own.
  - `PostReadinessCheck` (Posts' Business) is pure. It answers `{ postId, version, ready, items }`, and an item is
    `{ code, severity, message, path, recipeId, recipeIssue }`; the last three are null when they don't apply.
    `IsReady` is the one rule for "nothing blocks". `BlockPlaceholders` finds `[[…]]`.
  - **Blocking:** `email-not-verified`; `slug-reserved` (a slug `ReservedPostSlugs` has taken since it was saved);
    `placeholder-left`, in the title, excerpt, SEO title, meta description, body text, headings, list items, quotes,
    callouts, or alt text.
  - **Warnings:**
    - `meta-description-missing`;
    - `author-missing`;
    - `image-alt-missing` (MED-003), at the photo's own `alt`, including in a gallery and in a callout;
    - `recipe-group-empty`, at the card;
    - `recipe-search-gap`, at the card, for what the recipe itself supplies only.
  - Items come blocking first, then in the codes' order, then in the order a reader meets them. The path names a place as
    a new post's field errors do; a save's errors carry the same paths under `content.`. New codes may be added, and the
    document says so.
  - **Recipes:** `IRecipeReadiness` reads each named recipe's working copy on the entered site in one unit of work of its
    own. It answers the preview's own issue list (`RecipePreviewer.Issues`, now shared with the preview) and
    `RecipePreviewer.EmptyGroups`.
  - `PostErrors.PostDeleted`'s title is now "This post is in the trash. Put it back first.", which fits a read and the
    write routes alike.
  - No migration, outbox, audit, or entitlement. It is additive to the admin document.
- **What differs from the prompt.** `featured-image-missing` is not reported yet, because no post can hold a featured
  image until PP6.1. The recipe's `image-missing` goes with it. `date-published-missing` is never an item, because
  publishing gives the date.
- **From review** (`api-contract-checker`, `site-isolation-auditor`, `architecture-reviewer`, `test-gap-analyzer`; no
  blockers from any).
  - **Architecture (major):** `IRecipeReadiness` opens its own locked unit of work, so it could never run under the
    post's lock as the contract first promised. It now reads every recipe in one transaction rather than one each. The
    contract says it is never called under another module's lock, and PP5.14 judges the recipe revisions it freezes with
    the same issue list instead.
  - **Rules moved into Business:** `ready` was decided in the facade, and the empty-group count in the Recipes facade.
    They are now `PostReadinessCheck.IsReady` and `RecipePreviewer.EmptyGroups`.
  - **Eligibility:** any refusal used to read as an unconfirmed address. It now branches on the code, as above.
  - **The module boundary scan caught `RecipeReadiness.Recipe`** (Recipes' root type, named in Posts' Business). It is
    now `Id`.
  - **Contract wording:** `path`, `recipeId`, and `recipeIssue` are null, not missing; unknown codes are to be expected;
    `recipeIssue` never carries the three issues the post supplies; and a path's form against a save's `content.`
    prefix is spelled out.
  - **The field names** are `PostMessages` constants, and the slug check is `PostSlugs.IsReserved`, the save's own.
- **Tests added from review:**
  - every item read from a stored row;
  - outsiders over HTTP (a stranger, a member suspended on A, B's Owner and Author) against a site that is not there,
    around `AssertTenantRootUnchangedAsync`;
  - a post in the trash told apart from an unknown one only by a caller who reaches it (both sites, and an Author);
  - a twin post with the same id;
  - a twin recipe whose parts differ;
  - a card naming the other site's recipe answered exactly as one naming nothing;
  - `account-not-found` and an unknown refusal;
  - a save moving the version;
  - refused requests and post reads not spending the allowance;
  - every reserved word;
  - the field order, and lists inside a callout;
  - a card inside a callout;
  - a link's address not read;
  - three cultures;
  - the schema's nullability, `$ref`s, `Retry-After`, and that every path's field is one of `PostContent`'s.
- **Mutations confirmed caught:**
  - the trash checked before reach fails 2 tests;
  - `account-not-found` read as confirmed fails 7;
  - the post-supplied issues reported fails 3.
- **Recorded, not changed.**
  - A link's address is not looked through for placeholders: it is an address, checked as one when saved.
  - A post with no cards asks Recipes nothing, but no counting fake proves it.
  - The host refusing a zero allowance has no test for any limit (pre-existing).
  - A GET takes `UPDLOCK` on up to ten recipe rows for as long as their reads take, as the preview does for one.
- **Hand-offs.**
  - PP5.14: decide a publish with `PostReadinessCheck` and `IsReady` under the post's lock. Feed it the frozen recipe
    revisions' issues (`RecipePreviewer.Issues` over each snapshot), never `IRecipeReadiness`. The RCP-009 archive
    decision may add a code.
  - PP5.18: the admin reader for this route; placing an item on the block or field its path names (paths are relative
    to the post's content); and the PP5.12 wording for a restored version, if a restore ever refuses on content.
  - PP6.1: report `featured-image-missing` (and the recipe's `image-missing`) once a post can hold a featured image.
  - PP18.7: the check needs an account. A key-authenticated caller has none, so the publishing API owes a key-scoped way
    in and a recorded decision on whose confirmed address gates publishing, never a second copy of the check.
- **Not verified.** A walk-through under `aspire run` (the owner's run was up and was not restarted). There is no UI in
  this prompt.
- **Tests.**
  - `Posts/PostReadinessCheckTests`: each item alone; every place a placeholder can be; ordering; determinism; cultures;
    severities; wording.
  - `Posts/BlockPlaceholdersTests`.
  - `Posts/PostReadinessFacadeTests`: reach by role; the trash; ACCT-001 by the caller; every item from a stored row;
    nothing written.
  - `Recipes/RecipeReadinessTests` and `Recipes/RecipeEmptyGroupsTests`.
  - `TwoSite/PostReadinessTwoSiteTests`: the floor for the new read, twins, another site's recipe and post, and the slug
    guard.
  - `TwoSite/PostReadinessApiTwoSiteTests`: 10 cases over ApiService with the real account check.
  - `Api/PostReadinessApiContractTests` and the route inventory in `ApiServiceHostTests`.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - The affected suites (Posts, Api, TwoSite, Modules, Persistence, Recipes): 4,002 of 4,003. The one failure is PP4.16's
    recorded `RecipeJsonLdCorpusTests` blocker, untouched here.
  - `dotnet format PantryPress.slnx --verify-no-changes` on every changed and new C# file: clean.
  - Three mutations, each caught (above).

### PP5.14 Publish, unpublish, and published revisions - done

```text
SCOPE: Implement publish (immutable published revision of the post and referenced recipes), unpublish, and
republish, raising an outbox event for page-data builds.
CONSTRAINT: POST-005, PP-D04; ACCT-001 (publish and schedule ask IAccountPublishingEligibility and refuse
email-not-verified); Template D.
RESTRICTION: Idempotent. Never deletes published revisions. Status becomes live only after the page-data
build confirms (PP7).
BEHAVIOR: Plan, wait for approval, implement with replay and two-site tests.
```
*PP5.14 delivery note (2026-11-28):* the plan was approved as written, with its five defaults:
- `publishing` until the build confirms;
- a card naming an archived recipe blocks the publish;
- recipes published as they stand;
- a post taken down may be deleted;
- no audit for editor publishing.

Delivered as planned, plus the review fixes below.

- **Shipped (server).** `POST /api/v1/sites/{siteSlug}/posts/{postId}/publish` and `/unpublish` in
  `PostPublishingController`.
  - Each takes `{ "version" }`, needs `SiteAuthor`, and is `[Idempotent]`. Both share the `posts-publish` allowance of 30
    a minute; the site-lookup sum is now about 1,070 against the 1,100 ceiling.
  - `IPostPublishingFacade` decides who reaches the post as a read does (SITE-010), so an Author publishes their own.
  - **A publish runs in three steps,** because two modules' units of work never nest:
    1. **Refusals, nothing locked, in order:** `post-not-found`, `post-deleted`, `email-not-verified` (the caller's own
       address, through `PostChecklist`, which the readiness route now shares), `post-not-ready`, then `post-changed`
       for a post not already published.
    2. **The freeze.** Recipes freezes each card's recipe as a `Published` revision, as it stands, in its own unit of
       work (`IRecipeRevisionsFacade.PublishForPostAsync`). It locks in id order, reuses an unchanged recipe's revision,
       and answers the readiness of exactly what it froze.
    3. **Under the post's lock,** everything is decided again:
       - a landed attempt is recognized;
       - a repeat (already publishing or live with exactly this) answers `changed: false`, whatever version was sent;
       - a stale version is `post-changed`;
       - a card the freeze did not answer for is refused at the card;
       - the readiness check runs again over the frozen recipes;
       - then the published revision, the post's move, and `posts.published { postId, revisionId }` (`SiteScope.Current`)
         commit together.
  - **Status.** A first publish, or one after a take-down, makes the post `Publishing` (4). A live post being updated
    stays `Published`. Only PP7.12's confirmation moves `Publishing` to `Published`, so until PP7 exists every published
    post reads `publishing`.
    - `FirstPublishedAt` is set at the first publish and kept.
    - A publish now clears any later time.
    - Unpublish makes the post `Unpublished` and stages `posts.unpublished { postId }`.
  - **Published snapshot, format 2.** The words exactly as format 1 writes them, then:
    - the categories and tags, each with its id, name, and slug at the publish;
    - the pinned recipe revisions, in card order;
    - the photo ids.

    Draft revisions stay format 1. `PostSnapshotJson.Read(2, …)` answers the words, so history, compare, and restore
    read published revisions unchanged; `ReadPublished` answers the whole. Both formats have golden files.
  - **Readiness** gains the blocking `recipe-archived` (RCP-009), and `RecipeReadiness` carries `Archived`. Recipe
    readiness locks in id order too.
  - **Delete** admits an `Unpublished` post. A `Publishing` or `Published` one is still `post-not-draft`, whose title now
    reads "Readers see this post, or soon will…".
  - New problem codes: `post-not-ready` and `post-not-published` (409). Both messages are records in Posts' `Contracts/`.
  - **Migration `PostPublishing`:** `CK_Posts_Status`, `CK_Posts_FirstPublishedAt`, and `CK_Posts_DeletedAt` learn the
    new status. `Down` refuses (`THROW 51022`, `51023`) while a post is publishing, a taken-down post is in the trash, or
    a format-2 revision exists. It reached the owner's local database at once, under `aspire run`.
- **Shipped (admin).** `posts-client.ts` reads `publishing`, and the post list shows "Publishing…". The publish panel is
  PP5.18's.
- **From review** (`site-isolation-auditor`, `architecture-reviewer`, `api-contract-checker`, `test-gap-analyzer`; no
  blocker in the code).
  - **Architecture (major):** a stale version froze recipes before being refused. It is now refused before the freeze,
    except for a post already published or on its way, whose repeat only the freeze can decide.
  - **Architecture (major):** both build messages now say delivery is unordered, and that the handler decides from the
    post as it stands, treating `revisionId` as a hint (see PP7.11's hand-off).
  - **Contract and architecture:** the retry of an attempt whose commit landed answered `changed: false` for a take-down,
    and for a republish that wrote no revision. A `staged` flag kept across attempts now makes it `changed: true`.
  - **Contract (blocker, test):** `PostsApiContractTests` still pinned four statuses. Updated, as were the other tests
    that pinned this shape:
    - the idempotent routes;
    - the migration list;
    - the status numbers and constraint text;
    - the schema refusals: status 5 for an unknown status, and a publishing post with no first-published date;
    - the trash refusals: a publishing post refused, a taken-down post admitted;
    - the wire names;
    - the readiness code lists.
  - **Wording:**
    - the route no longer claims a keyless retry can meet `post-changed`;
    - the 403 and `post-not-ready` say a refusal is replayed for its key;
    - the route says a post stays publishing until PP7;
    - the readiness-code order comment is fixed;
    - `content.md`'s delete rule and the snapshot comment are reconciled.
- **Tests added from review:**
  - a stale version with a card freezes nothing;
  - a recipe archived between the first look and the lock is never published (through a hooked freeze);
  - a save landing mid-freeze is `post-changed`;
  - landed retries of a take-down and of an unchanged republish say they moved the post;
  - the post's commit failing after Recipes' leaves a revision the next publish reuses;
  - history, compare, and restore over a real published revision;
  - the trigger refusing an update or delete of one;
  - a twin post with the same id on both sites, both routes;
  - a twin recipe frozen from the entered site's own copy;
  - the shared account's own post on the other site answered as unknown;
  - a card naming the other site's recipe answered exactly as one naming nothing;
  - a replay that proves it replayed (`Idempotent-Replayed`, `changed: true`);
  - the outbox messages read by site;
  - the format-2 golden, its round trip, and six malformed snapshots;
  - `$ref`, formats, and the optional key in the document.
- **Mutations confirmed caught:**
  - the re-check under the lock removed fails 1 test;
  - the stale check before the freeze removed fails 1;
  - a landed retry answering `false` fails 1;
  - a first publish made live fails 11.
- **Recorded, not changed.**
  - Two publishes at once, and two freezes in opposite orders, have no test of their own. The post's lock serializes the
    first and the id order the second. A reliable deadlock test needs a harness of its own.
  - A restored published revision is not re-run through today's content limits (PP5.12's hand-off). Its words were valid
    when published, and the content rules have not moved, only the snapshot format; the first tightened limit owes it.
  - Photo ids are frozen unchecked: no media table exists until PP6.1, and a published revision is never rewritten (see
    PP6.1's and PP7.11's hand-offs).
  - Until PP7.11, the `posts.*` messages wait in the outbox, so `pantrypress.outbox.ready.age` climbs from the first
    publish and says nothing about stalled email until then.
  - `PostStatus` is not declared open-ended, so a new status is breaking. PP18 must decide before the publishing API
    reports status, since that API is never pre-release.
  - A keyless retry runs the checks again first, so in the rare case something became blocking since, it hears
    `post-not-ready` rather than `changed: false`. The route says so.
  - The post list's new label has no component test of its own; the client's reader is tested.
- **Hand-offs** (each also written into its prompt): PP5.15, PP5.16, PP5.17, PP5.18, PP6.1, PP7.11, PP7.12, PP18.7.
- **Tests.**
  - `Posts/PostPublishingTests`: the status rules; the snapshot pins; the format-2 golden, round trip, and refusals.
  - `Posts/PostPublishingFacadeTests`: every transition, the no-op, conflicts, the trash, ACCT-001, POST-006, archived
    and unknown cards, the pins, Authors, deletion, rollback, landed retries, races at the lock, history, and the trigger.
  - `Recipes/RecipePublishForPostTests`.
  - `TwoSite/PostPublishingApiTwoSiteTests`: 9 cases over ApiService with the real account check.
  - `Api/PostPublishingApiContractTests`, plus the updated pinned tests above.
  - Admin: `posts-client.spec` reads every status.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - The affected suites (Posts, Api, TwoSite, Modules, Persistence, Recipes, Managers, Sites): 4,697 of 4,698. The one
    failure is PP4.16's recorded `RecipeJsonLdCorpusTests` blocker, untouched here.
  - `dotnet format --verify-no-changes` on every changed and new C# file: clean.
  - Admin: ESLint and Prettier clean on the changed files; `ng test pantrypress-admin` 807 of 807.
  - Four mutations, each caught (above).
  - Not verified: a walk-through under `aspire run` (the owner's run was up and was not restarted), and an e2e run (no
    screen changed beyond one label).


*Hand-off from PP5.13:* decide a publish with `PostReadinessCheck` and `IsReady` under the post's lock, feeding it the
frozen recipe revisions' issues (`RecipePreviewer.Issues` over each snapshot), never `IRecipeReadiness`, which runs its own
unit of work.

### PP5.15 Slug changes and automatic redirects - done

```text
SCOPE: Create a redirect record automatically when a published post's slug changes, and track "Updated on" for
material republishes.
CONSTRAINT: POST-007; Template A.
RESTRICTION: This is the minimal redirect table that PP8.9 extends.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Hand-off from PP5.14:* the last published slug is the published revision's (`PostSnapshotJson.ReadPublished(…).Words.Slug`, the latest `Published` revision), never the working copy's; a slug change creates its redirect at the publish that moves it.

*PP5.15 delivery note (2026-11-28):* the plan was approved as written, with its five defaults:
- material means the title, excerpt, body, or a pinned recipe revision changed;
- a sent slug may take an address a redirect leads from, and a derived one passes over it;
- a live post at an address beats a redirect from it;
- deleting a post makes no redirect;
- term, restore, panel, page-build, and erasure follow-ups are hand-offs.

Delivered as planned, plus the review fixes below.

- **Shipped (server).** No new route; the publish path and one table.
  - **`Redirects`** (`PostRedirect`, Posts module root), site-owned: key `(SiteId, Id)`, `FromSlug` in a post address's
    shape and binary collation, FK `(SiteId, PostId)` to `Posts` (`Restrict`), unique `UX_Redirects_Post`
    `(SiteId, PostId, FromSlug)`, and `IX_Redirects_FromSlug` `(SiteId, FromSlug)`. A redirect names the **post**, so a
    post moved a → b → c leaves a and b both leading to it, and no chain forms.
  - **The publish** (`PostPublishingFacade`, in the branch that writes a new published revision, under the post's lock)
    reads the latest `Published` revision's whole snapshot, then stages what `PostRedirects.Plan` says: a redirect from
    the previous published slug when the post moves away from it, and the removal of the post's own redirect from the
    address it takes back. A first publish, an unchanged repeat, a take-down, and a refusal write none. All of it commits
    with the revision or not at all; a landed retry makes it once.
  - **"Updated on"** is `Posts.UpdatedOn`, set to the publish's time when `PostPublishing.IsMaterial` says the new
    revision differs from the previous published one in what readers read. It lives on the row (like `FirstPublishedAt`),
    never in the hashed snapshot; `CK_Posts_UpdatedOn` keeps it empty, or on or after `FirstPublishedAt`.
  - **Derived addresses:** `PostsDataLayer.HeldSlugsAsync` now also passes over addresses a redirect of the site leads
    from. A sent address is checked against posts alone, as before.
  - **Contract (additive):** `PostDetail` and `PostSummary` gain nullable `updatedOn`. The publish route's description says
    what a move and a material change do.
  - **Migration `PostRedirects`:** the column, the table, the check, two indexes. `Down` refuses while a redirect or a
    date exists (`THROW 51024`, `51025`). Expect it to have reached the owner's local database under `aspire run` as soon
    as it was on disk.
- **Shipped (admin).** `posts-client.ts` reads `updatedOn` on details and summaries (absent reads as null, so replays
  stored before this read too). Nothing on screen uses it yet.
- **From review** (`architecture-reviewer`, `site-isolation-auditor`, `api-contract-checker`, `test-gap-analyzer`; no
  isolation hole and no architecture blocker).
  - **Pinned inventories** (raised by all four): `PostsApiContractTests` (both schemas), `SiteOwnershipModelTests`,
    `MigrationServiceRegistrationTests`, `PostModelTests`, and `PostRevisionModelTests` (`UpdatedOn` is left out of the
    snapshot on purpose) now name the new column, type, and migration.
  - **`IdentityModelTests` had been failing since PP5.4.** Its entity list stopped at `Post`, and the Accounts suite was
    not among the suites the earlier delivery notes ran. It now lists `PostRevision`, `PostTerm`, `PostTermLink`, and
    `PostRedirect`.
  - **Contract:** `updatedOn` is pinned as nullable `date-time` in both schemas. The list route's `status` text named four
    statuses since PP5.14; it names five.
  - **Architecture:** the comments no longer suggest a reader's request reads the table (PP8.9 serves from page data);
    the redirect row is built in Business (`PostRedirects.NewRedirect`); PP7.11 has its own hand-off for the old path's
    purge.
  - **Isolation:** the read-path test gives each site its own old address, so `HeldFromSlugsAsync` is proven by site and
    not by `Distinct()`.
- **Tests added from review:**
  - a publish refused after the recipe freeze (a card's recipe archived in between) leaves no redirect and no date;
  - a twin taking back an address on B leaves A's redirect untouched;
  - over the route, a moved twin's redirect and date stay on its own site, and B's route asked about A's post is the
    unknown post;
  - taken down and published again unchanged keeps the date and adds no redirect;
  - coming back to an address after a take-down;
  - moves made through the real save (with draft revisions): only the published address owes a redirect, and no save
    moves the date;
  - the `Restrict` delete and the rollback's operations;
  - the summary reader's `updatedOn`.
- **Mutations confirmed caught:**
  - the removal path dropped fails 4 tests;
  - the derived-address skip dropped fails 2;
  - every republish treated as material fails 2.
- **Recorded, not changed.**
  - **The field's name.** `api-contract-checker` suggested `modifiedAt` or `contentUpdatedAt` beside `updatedAt` (every
    other instant ends in `At`). Kept as approved; renaming is free until PP3.8/BIZ-009 and must happen before PP18
    reports it.
  - **A post still `Publishing`** (first publish not yet built) that is moved and published again gets a redirect from an
    address no reader saw and an early date, because "last shown" is read as the latest published revision. The redirect
    is harmless (a live post beats it); the date is handed to PP7.12.
  - **The one race left:** post Q leaves address x and publishes its move after post P went live at x, leaving a redirect
    from x to Q that P shadows. Settled by the serving rule (PP8.9).
  - Not added: an Author's publish with a move (reach is PP5.14's, unchanged here), a restore of a revision with another
    address (a restore keeps the address as it stands, so its publish is an ordinary one), a derived address exhausted by
    redirects, and a sent address on a save rather than a create (the same `SettleSlugAsync` path).
- **Hand-offs** (each written into its prompt): PP7.11 (the old path's removal and purge; the build may read
  `Redirects` and `UpdatedOn`), PP7.12 (the early date), PP8.9 (the table, its serving rules, manual redirects),
  PP19.11a (erasure lists `Redirects` before `Posts`). Not yet: renamed categories and tags (PP5.5's, now PP8.9's), a
  restore that takes a new address (PP5.6's, now PP5.18's), and the panel saying "your old address now leads here"
  (PP5.18).
- **Tests.**
  - `Posts/PostRedirectsTests`: the plan and the material rule, field by field.
  - `Posts/PostRedirectsFacadeTests`: 18 cases, as above.
  - `Persistence/PostRedirectSchemaTests`: the shape, the length, the indexes, the check, `Restrict`, the migration both
    ways, and both rollback guards.
  - `TwoSite/PostRedirectsTwoSiteTests`: the floor, both reads, the cross-site key, twins moving and taking back, and
    derived addresses.
  - `TwoSite/PostPublishingApiTwoSiteTests`: the route case above.
  - The updated pinned tests above; admin `posts-client.spec`.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - The whole C# test project (every suite, Accounts included): 5,500 of 5,501. The one failure is PP4.16's recorded `RecipeJsonLdCorpusTests` blocker, untouched here.
  - `dotnet format --verify-no-changes` on every changed and new C# file: clean.
  - Admin: ESLint and Prettier clean on the changed files; `ng test pantrypress-admin` 809 of 809. One run had a single
    `block-editor.spec` failure (Alt+F10), a file this prompt does not touch, while the C# suite ran alongside; it passed
    on the run before and the run after.
  - Three mutations, each caught (above).
  - Not verified: a walk-through under `aspire run` (the owner's run was up and was not restarted; there is no screen in
    this prompt), and an e2e run (two fixtures gained a null field).

### PP5.16 Scheduling - done

```text
SCOPE: Add scheduled publishing in the site time zone through a Worker job.
CONSTRAINT: POST-005; Template G.
RESTRICTION: No guessed time zone. Cancel is idempotent.
BEHAVIOR: Plan, wait for approval, implement with DST and replay tests.
```

*Hand-off from PP5.14:* the job publishes through `IPostPublishingFacade` (or its rules) so the readiness check, the freeze, and the build message are the same; a publish now clears `ScheduledAt`, and unscheduling words its own answer (`post-not-draft` and `post-not-published` treat `Scheduled` as not yet shown).

*PP5.16 delivery note (2026-11-28):* the plan was approved as written, with its six defaults:
- routes and job in one prompt;
- a missed schedule stays `Scheduled` for its passed time, with no new column;
- the scheduler is re-checked for active membership and a confirmed address, not role;
- a late Worker still publishes;
- at most two years ahead;
- the panel, review policy, erasure, and publishing API are hand-offs.

Delivered as planned, plus the review fixes below.

- **Shipped (kernel).** `IOutbox.Enqueue(message, site, availableAt)` holds a message until its time; a time already past is
  due now. The outbox is the schedule: claim, lease, retry, and poison come with it, no Worker scans site data, and the
  backlog gauge counts from when a message became due, so a message waiting weeks is not backlog.
- **Shipped (server).** `POST …/posts/{postId}/schedule` (`{ version, date, time }`) and `/unschedule` (`{ version }`) in
  `PostScheduleController`.
  - Both need `SiteAuthor`, are `[Idempotent]`, and share the `posts-publish` allowance, so the site-lookup sum stays
    about 1,070.
  - `IPostScheduleFacade` reads the date and time in the **site's** zone, through a new narrow Sites contract,
    `ISiteTimeZone`, for the entered site. Daylight saving resolves the PP0.5 way: 02:30 on a skipped hour is 03:30, and a
    repeated one is its first occurrence. The answer is `{ current, changed, scheduledAt, timeZone, localDate, localTime }`.
  - Refusals, in order: `post-not-found`, `post-deleted`, `email-not-verified`, `post-already-live` (new, 409),
    `post-not-ready`, a field error at `time` (the time has come) or `date` (more than two years ahead), `post-changed`.
  - The same time again, and a cancel of a post set for no time, answer `changed: false` whatever version they send. A
    move stages a second message and leaves the first to find nothing. A cancel puts the post back to `Draft`, or
    `Unpublished` if it was published before.
  - The schedule commits the post's move with `posts.schedule-due { postId, scheduledAt, accountId }`
    (`SiteScope.Current`), held until that instant.
- **Shipped (Worker).** `PostScheduleDueHandler`, through `IPostScheduledPublishing`, publishes a post whose time has come.
  - It uses `PostPublisher`, the publish-now steps extracted from `PostPublishingFacade` and now shared: readiness, the
    freeze, the published revision, PP5.15's redirect and "Updated on", and the build's message. There is no version
    check; the post goes out as it then stands.
  - It acts only while the post is set for exactly that instant, asked before and under the lock, so a cancel, a move, a
    publish now, or a second delivery is a no-op.
  - The schedule is **missed** (completed, never retried, the post left `Scheduled`) when the scheduler is no longer an
    active member of the entered site (or the site is deleted), their address is unconfirmed, or something now blocks the
    post. A database failure retries with the outbox's backoff and is poisoned at its last attempt. A delivery with no
    site is a permanent failure.
  - **Narrow Worker registrations:** `AddPostsWorker`, `AddRecipePublishing`, `AddAccountPublishingEligibility`, and
    `AddSiteMembership`, so the Worker carries no route's facade and needs no Redis or Sites zone setting.
    `IPostScheduledPublishing` is registered by the Worker's alone.
  - No migration: the `Scheduled` status, `ScheduledAt`, and their checks have been there since PP5.3.
- **From review** (`architecture-reviewer`, `site-isolation-auditor`, `api-contract-checker`, `test-gap-analyzer`; no
  isolation hole and no design blocker).
  - **Major (isolation and architecture):** a due schedule never checked that the site still stands (tenancy rule 10).
    `SiteMembershipDataLayer.IsActiveMemberAsync` now asks the site's row as well, so a deleted site has no members, as
    its slug resolution already answers. The byline check shares it harmlessly.
  - **Major (contract):** deleting a scheduled post said "Unpublish it first", and unpublishing a scheduled post is
    refused. `post-not-draft` now reads "Unpublish it, or cancel its scheduled time, then delete it", with the DELETE
    route and `IPostsFacade` worded to match. `post-already-live` now reads "…so it has no time to set or cancel. Publish
    an update now instead."
  - **The schedule route** says what a keyless retry gets, that the four date and time fields are wall-clock values beside
    the zone and the instant (`api-contract.md` records this one exception to "UTC ISO 8601"), and that it shares the
    publish allowance. The rate-limit comments say so too.
  - **`IPostScheduledPublishing`** is no longer registered in ApiService, and a test pins that the API cannot resolve it,
    so `post-schedule-not-due` (an internal answer) can never reach HTTP.
  - **A landed retry** of a schedule's publish that wrote no revision (a post taken down, set to come back unchanged) now
    answers `Published`, not `Stale`.
  - **Cohesion:** the time zone is read by `SitesDataLayer`, not the membership data layer. The registration comments now
    say the broad registration comes first.
- **Tests added from review:**
  - a cancel or a move landing while the due publish freezes its recipes does nothing (the lock's re-check);
  - the cards' recipes frozen as they stand when the time comes, and one archived since is missed;
  - the refusal order, with paired defects;
  - an Author cancelling their own schedule and no one else's;
  - a scheduled post cannot be deleted or taken down, and stays set;
  - a site deleted since;
  - a message delivered in the other site;
  - the Worker stopped mid-publish hands the message back, and the next Worker publishes once;
  - missed and stale schedules complete at their first attempt with no error;
  - a delivery with no site fails permanently;
  - a site's message publishes its own twin and never the other site's, with the build's message filed under it alone;
  - each site reads the time in its own zone (Chicago against Kolkata);
  - `post-already-live` as a caller reads it, and a key's replay;
  - schedule and cancel spend the publish allowance across sites;
  - the message's type and wire shape.
- **Mutations confirmed caught:**
  - the lock's re-check removed fails 2 tests;
  - the deleted-site check removed fails 1;
  - the outbox ignoring the held time fails 7.
- **Recorded, not changed.**
  - **Reach and role** are not asked again when the time comes: an Author whose post's byline moved still has their
    schedule honoured, since the schedule is the post's (PP5.17 may tighten this).
  - **The same time set again by another account** keeps the first scheduler's message. If that scheduler leaves the blog
    before the time, the schedule is missed; the second asker heard `changed: false`.
  - **A post still `Publishing`** that is moved and set again behaves as PP5.15 recorded.
  - **A `ReadOnly`, `Suspended`, or `Offline` site's** pending schedules publish today; handed to PP14.11.
  - **No test builds the Worker's own `Program`** and asserts the handler is registered. `ProjectHealthTests` proves the
    Worker starts with Development's registration check, and `PostScheduleWorkerTests` builds the same narrow
    registrations with every registration checked, but deleting `AddPostsWorker()` from `Program.cs` alone would go
    unnoticed.
  - **Not added:** a failed schedule commit (the unit of work's rollback is PP5.14's, tested there), a cancel's landed
    retry, and the unknown-refusal branch of the due facade (it throws, as designed).
- **Hand-offs** (each written into its prompt): PP5.17 (an Author's schedule under the review policy), PP5.18 (the panel:
  schedule, cancel, a missed schedule's wording, the resolved local time), PP14.11 (closed sites' schedules), PP18 (the
  publishing API's way in), PP19.11a (account ids in pending messages).
- **Tests.**
  - `Posts/PostSchedulingTests`: shapes, bounds, transitions, seven daylight saving cases in three zones, and the
    message's wire shape.
  - `Posts/PostScheduleFacadeTests`: scheduling, cancelling, and the due publish, as above.
  - `Posts/PostScheduleWorkerTests`: the real Worker registrations and processor - held until its time, competing
    Workers, a crash, a retry, poison, a stop, a missed schedule, no site, and the other site.
  - `Persistence/OutboxTests`: a held message and an overdue one.
  - `Api/PostScheduleApiContractTests`, `TwoSite/PostScheduleApiTwoSiteTests`, and the route and idempotency inventories.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - The whole C# test project: 5,605 of 5,606. The one failure is PP4.16's recorded `RecipeJsonLdCorpusTests` blocker, untouched here. `ProjectHealthTests` starts the real Worker healthy.
  - `dotnet format --verify-no-changes` on every changed and new C# file: clean.
  - Three mutations, each caught (above).
  - Not verified: a walk-through under `aspire run` (the owner's run was up and was not restarted; there is no screen in
    this prompt).

### PP5.17 Review workflow - done

```text
SCOPE: Add the optional "Authors submit for review" policy with submit, approve, and return actions.
CONSTRAINT: POST-010, SITE-010.
BEHAVIOR: Plan, wait for approval, implement with role tests.
```

*Hand-off from PP5.14:* an Author publishes their own posts today; the review policy refuses that in `PostPublishingFacade.PublishAsync`, before the freeze, with a readiness code or a problem code of its own.

*Hand-off from PP5.16:* an Author also schedules their own posts (`IPostScheduleFacade`), and the Worker publishes them through `PostPublisher` with `Reaches: _ => true`, checking only that the scheduler is still an active member with a confirmed address. The review policy must refuse an Author's schedule as it refuses their publish, and decide what a schedule set before the policy was turned on does when it comes due (the handler's `PostScheduledPublishingFacade` is where the role would be asked again).

*PP5.17 delivery note (2026-11-30):* the plan was approved as written, with its six defaults:
- approve publishes now;
- anyone who reaches a post may submit it, policy or none;
- a post in review is still edited, and the version decides what is approved;
- no email on submit, and no withdraw route;
- turning the policy off leaves waiting posts waiting;
- schema and routes in one prompt.

Delivered as planned, plus the review fixes below. There is no screen: the panel is PP5.18's, the switch PP10.1's.

- **Shipped (Sites).**
  - `Sites.ReviewRequired` (off for a new site), set by `PUT /api/v1/sites/{siteSlug}/review-policy`
    (`SiteReviewPolicyController`, `SiteOwner`, `[Idempotent]`, the `sites-member-change` allowance).
  - The change is audited `site.review-policy-changed` (`review:off->on`); a repeat records nothing; a lost race is
    409 `site-changed` (new) unless the site already holds the value asked for.
  - `ISiteReviewPolicy` (Posts reads the entered site's policy), `ISiteMembershipFacade.ActiveRoleAsync` (another
    account's role on the entered site, server-only, for the Worker), and `SiteDetail.reviewRequired`.
  - `AddSiteMembership` now registers the policy reader too, so the Worker gets it from the same narrow registration.
- **Shipped (Posts).**
  - `ReviewState` (`none`, `submitted`, `returned`), `ReviewNote`, `ReviewChangedAt`, with `CK_Posts_ReviewState` and
    `CK_Posts_Review`. A note is only on a returned post and never blank; a post set for later or in the trash is
    never in review.
  - `IPostReviewFacade` behind `POST …/posts/{postId}/submit` (`SiteAuthor`), `/approve` and `/return` (`SiteEditor`),
    all `[Idempotent]` on `posts-publish`.
  - New codes: `review-required` (403), `post-not-submitted` (409), `post-scheduled` (409).
  - The post detail and list carry the review; the list takes `review=`.
- **Shipped (publish, schedule, Worker).**
  - An Author's publish and schedule under the policy are `review-required`, right after `post-not-found` and
    `post-deleted`, before anything is frozen.
  - Any publish (approval, an Editor's publish, a schedule's time come), a schedule, and deleting clear the review;
    unpublishing does not.
  - A due schedule asks the scheduler's role, reach, and the policy again on the entered site: `MissedNotTheirs` (an
    Author whose byline moved) and `MissedReviewRequired` (new outcomes). It is never turned into a submission.
- **Migration** `PostReview` (the twenty-second): four columns, two checks. Its rollback refuses while any post is in
  review (`THROW 51026`) or any site asks for review (`THROW 51027`).
- **From review** (`architecture-reviewer`, `site-isolation-auditor`, `api-contract-checker`, `test-gap-analyzer`; no
  blocker, no isolation hole).
  - **Contract (major):** a keyless re-submit of a waiting post could hear `post-not-ready` after an edit. "Already
    waiting" is now answered right after the trash check, before the address and readiness are judged.
  - **Architecture:** any publish of a post in review now clears it, even an unchanged update (`changed: true`, no
    revision, no build message), so a plain Publish of a waiting post never leaves it in the queue.
    - `PostReview.CanReview` and `MayNeedReview` hold the role rules.
    - The policy is read only for an Author.
    - The data layer stages the site change.
    - One type per file.
    - The site role cache is keyed by site and account.
  - **Docs:** the publish, unpublish, schedule, and delete descriptions now say what happens to a review; a misplaced
    `SiteErrors` doc comment was put back.
  - **Two-site tests added:** the Worker's re-check reads the entered site's role and policy (the shared account
    as Author on A and Owner on B), a message naming B's post in A is stale, and a role change on B changes nothing on A.
    Also: the successful policy write inside `AssertTenantRootUnchangedAsync`, the shared account on the policy route,
    and the shared account's queue.
  - **Other tests added:** a lost policy save drops its audit entry; a stale approval of a live update; one build
    message per approval and none for an unchanged one; turning the policy off; the policy answering before
    `post-already-live`; `MissedReviewRequired` before an unconfirmed address or a blocked post; a note with line
    breaks; an unknown `review` filter.
- **Mutations confirmed caught:**
  - the Author refusal removed fails 3 tests;
  - publish no longer clearing a review fails 6;
  - the Worker ignoring the policy fails 4;
  - a re-submit judged again fails 1.
- **Recorded, not changed.**
  - **The policy is read before the post's lock:** an Owner turning it on in that moment lets one Author publish
    through. A due schedule asks again.
  - **No index on the review queue** (`(SiteId, ReviewState)`); fine at today's counts.
  - **`?review=1` and `?status=1` bind as numbers** through MVC's enum binder, though the document declares names only
    (pre-existing for `status`).
  - **Not added:** a return landing while an approval freezes recipes (the lock re-checks); the missed-review outcome
    delivered through the Worker's own outbox processor (the facade and its narrow registration are tested); a save or
    history restore through the facade leaving the review alone (no save writes those columns).
- **Hand-offs** (each written into its prompt):
  - PP5.18: the panel's submit, approve, and return; the queue; the two new missed reasons.
  - PP10.1: the Owner's switch.
  - PP18.7: a key's publish under the policy.
- **Tests.**
  - `Posts/PostReviewFacadeTests`: roles, policy, refusal orders, approve, return, clearing, the list, the Worker
    re-check, the Owner's facade and audit, and the lost race.
  - `TwoSite/PostReviewApiTwoSiteTests` and `TwoSite/PostReviewDueTwoSiteTests`.
  - `Api/PostReviewApiContractTests`.
  - `Persistence/PostReviewSchemaTests`: the checks, the note's limit, and the rollback guard both ways.
  - The pinned inventories, models, and contracts updated.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - The whole C# test project: 5,698 of 5,699. The one failure is PP4.16's recorded `RecipeJsonLdCorpusTests` blocker,
    untouched here.
  - `dotnet format --verify-no-changes` on every changed and new C# file: clean.
  - Four mutations, each caught (above).
  - Not verified: a walk-through under `aspire run` (no screen in this prompt; the owner's run was not restarted, and
    its migration job may already have applied `PostReview` to the local database).

### PP5.18 Publish panel and authoring audit - done

```text
SCOPE: Add the publish panel (readiness list, publish now, schedule, live URL) and then audit PP5 against
POST-001–010 and BIZ-001. Report the audit only.
CONSTRAINT: Template H for the panel; Template L for the audit.
UTILIZATION: design-review, site-isolation-auditor.
BEHAVIOR: Plan the panel, wait for approval, implement, then return audit findings and checkpoint evidence.
```

*Hand-off from PP5.14:* the panel calls `/publish` and `/unpublish` with the version the editor last saved, after `PostAutosave.settle`; shows `publishing` as on its way (it stays so until PP7.12); reads readiness again after a `post-not-ready`; and sends a new `Idempotency-Key` after any refusal, since refusals are replayed for their key.

*Hand-off from PP5.16:* the panel's "schedule" calls `/schedule` with `{ version, date, time }` in the site's zone (the answer's `timeZone`, `localDate`, `localTime`: show the resolved local time, which differs from the one asked for on a daylight saving gap) and `/unschedule` to cancel. A post `scheduled` whose `scheduledAt` has passed by more than a minute or two was missed (the Worker logged why): say so plainly, show the readiness list, and offer publish now or a new time. Disable scheduling for `publishing`/`published` posts (`post-already-live`). Plus the PP5.15 hand-offs: "your old address now leads here" and a restore that takes a new address.

*Hand-off from PP5.13:* the readiness list reads `GET …/posts/{postId}/readiness` (a client reader that accepts only the
values it knows, showing an unknown code's message by its severity), and places each item on the field or block its path
names; paths are relative to the post's content, so a body item is placed on its block, not under the editor (PP5.11's
hand-off).

*Hand-off from PP5.17:* the review workflow's actions belong in the panel. Read the site's `reviewRequired` (`GET …/sites/{siteSlug}`) and the caller's `role`: for an Author on a blog that asks for review, offer "Submit for review" (`POST …/posts/{postId}/submit`, `{ version }`) in place of publish and schedule, which answer 403 `review-required`; anyone may submit otherwise. An Editor or Owner sees a submitted post's "Approve" (`/approve`, `{ version }`, answers as publish does) and "Send back" (`/return`, `{ version, note }`, a note up to 1,000 characters with line breaks). Show the post's `review`, `reviewNote` (to its author, plainly, until they submit again), and `reviewChangedAt`; a reviewer's queue is the list's `review=submitted`. `post-not-submitted` means someone else already answered: reload. `post-scheduled` asks for the time to be cancelled first. Two new missed reasons for a passed schedule: the blog now asks for review (`MissedReviewRequired`) and an Author no longer the post's author (`MissedNotTheirs`); word them plainly and offer submit, or publish now for an Editor.

*PP5.18 delivery note (2026-11-30):* the panel's plan was approved with its three recommendations: the old address is found
through the history routes that exist (no contract change); a trash put-back that takes a new address is not built here;
the review queue is a tab on the post list. The panel is delivered. The heading stayed unmarked, as
PP4.16's did, until the audit's blocker was fixed and its "previews" had an owner ("After the audit", below). No server code, route, schema, or contract changed.

- **Shipped.**
  - `features/posts/publish/`: the drawer and its pure decisions (`publish-panel-state.ts`). The frontend spec has the detail.
  - `PostAutosave.act` and `refresh`; History's restore now runs through `act`. `BlockEditor.goToBlock`.
  - The client reads readiness, publish, schedule, and review answers, the post's review fields, and the site's
    `reviewRequired`, and makes the eight calls.
  - The editor's Publish button, status pills, missed and sent-back notices; the list's "Waiting for review" tab.
- **Differs from the plan.** The missed reason is worded as likely, not stated; "Take it down" is for anyone who may
  publish the post, in every mode; an Author who may publish can still ask for a review first; unexpected states gained
  "Send the email again" and "Open the recipe".
- **From review** (`design-review`, `api-contract-checker`, `site-isolation-auditor`). Fixed:
  - **Design blocker:** a schedule that worked was announced as missed while its tab stayed open. The first fix was wrong
    too (it took the read at load as the answer); a test that counts the re-read now holds it.
  - **Contract majors:** a 2xx the client could not read was treated as a refusal; words typed during an action could be
    dropped, or saved at a version about to move; one list's cursor was sent with the other after a failed try.
  - **Design majors 1 to 9:** the live link used the address being edited; a refusal after the drawer closed was lost; the
    missed reason; "Submit it again" for those who cannot; take-down missing; errors out of sight; a refused save worded as
    a delay; items that led nowhere; the list calling a missed post "Scheduled".
  - The minors on focus, announcements, wording, a 429's wait, the key kept when nothing was sent, the danger button, and
    test titles that overclaimed.
- **Recorded, not changed.**
  - `author-missing` says "Choose who this post is by", which no screen offers (audit, high 2).
  - An unread enum value (a new `PostStatus`) makes the whole answer unreadable, as the frontend spec says it does.
  - `site-role-required` mid-session says to reload the page; the site is not read again in place.
  - Text being saved at the moment the Worker publishes is a `post-changed` conflict, so the person is asked which copy to keep
    although only the status moved. `act` and `refresh` tell the two apart; the save path (PP5.11) does not.
  - A disclosure primitive, `.visually-hidden`, and section headings repeat local CSS.
- **Hand-offs,** each placed since: a put-back that takes a new address (PP5.21); a byline choice for Editors (PP5.19, PP5.20);
  the Worker's missed outcome on the post (noted under PP5.20).
- **Verification.**
  - `npm run lint`: clean. `ng build` and `check:admin-build`: 7 documents, no inline script. Prettier: clean but for nine
    `@pantrypress/ui` files not touched here.
  - `npm test`: ui 193, admin 863 (54 new), site 1, all passed.
  - Playwright: the whole suite, 375 passed and 18 skipped (the phone tests outside Chromium), in Chromium, Firefox, and
    WebKit; one unused import was removed after it, and `post-publish.e2e.ts` run again (41 passed, 4 skipped).
  - Nine mutations of the panel, autosave, and list, each caught.
  - `dotnet build`: 0 warnings, 0 errors. `dotnet test`: 5,698 of 5,699; the failure is the audit's blocker.
  - **Not verified:** a walk-through under `aspire run` (the owner's run was not restarted); Safari itself; a screen reader.

*PP5 audit (Template L, report only, 2026-11-30):* against POST-001 to POST-010 and BIZ-001. Nothing was fixed by it.

*After the audit (2026-11-30):* the owner approved its three recommendations.
- **The blocker is fixed** (PP4.16's note says how). The whole C# suite passes: 5,719 of 5,719.
- **Medium 1 is closed:** `PostsTwoSiteTests.Each_list_filter_sees_only_the_entered_sites_posts` (search, status, review, author,
  and the trash, with a cursor and without), and over the route
  `PostsApiTwoSiteTests.A_search_or_filter_holds_only_the_sites_own_posts` and `A_filtered_list_tells_an_outsider_nothing`.
  Dropping the site filter from any one of the four branches fails three of them.
- **The unowned work has prompts:** PP5.19 to PP5.22 (the byline, a put-back that takes a new address, deleting and the
  trash) and PP7.13b and PP7.13c (post preview, after the renderer). POST-008 moves to PP7 in the requirements, and
  "previews" from PP5.18's checkpoint to PP7.14's. The featured image stays PP6.1's, "live" PP7.12's, and the missed outcome on
  the post is a hand-off under PP5.20.

- **Blocker.**
  - **The C# suite is red:** `RecipeJsonLdCorpusTests.Every_approved_file_has_its_case` (`RecipeJsonLdCorpusTests.cs:73`), PP4.16's
    blocker, still open after PP5.
- **High.**
  1. **POST-008 (preview) has no prompt and no code.** It is named only in `pantrypress-requirements.md:470` and ADR 0004; the
     phase table gives PP5 "preview" and PP5.18's checkpoint row says "previews". PP10.6 and PP10.7 preview design settings,
     not a post. It needs the renderer, so an owner prompt belongs after PP7.
  2. **POST-004 is partly met.** There is no featured or pinnable image (PP6.1 owns them) and the author cannot be chosen
     (`post-editor.html`, the byline sentence; no owner). The check still tells the blogger to choose one
     (`PostReadinessCheck.cs:270`).
  3. **BIZ-001's "live" is not met, by design until PP7.** Publishing is one confirmed action (`post-publish.e2e.ts`), and the
     post stays `publishing`: nothing confirms a build (PP7.12).
- **Medium.**
  1. **The post list's search and filters have no two-site test** (tenancy.md's floor). `PostRepository.cs:88-154` reads correct;
     `PostsTwoSiteTests.cs:139-155` runs only `PostListFilter.All`. Recipes has these tests
     (`RecipesApiTwoSiteTests.cs:324, 345`).
  2. **A post can be deleted only through the API.** No admin client call deletes, and no screen lists or searches the trash
     (`post-list.ts:37`, "for a later prompt"); none is planned. A put-back whose address was taken still dead-ends (`RESTORE_TAKEN`).
  3. **POST-006's "missing featured image" is not checked** (PP6.1 owns it).
- **Low** (all test or record gaps from `site-isolation-auditor`; no hole found).
  - Twin ids on post PUT with refile, DELETE, put-back, history restore, and unschedule.
  - Outsiders on every CRUD route, list and create included (`PostsApiTwoSiteTests.cs:123-139, 287-293`).
  - "No site throws" for the zone, review-policy, and role contracts and the revision and redirect reads.
  - "Another slug throws" for the publish, schedule, review, post, and policy facades.
  - A cross-site key on save, schedule, review, and policy; both sites' due messages through one `OutboxProcessor` batch;
    `FindOwnedAsync`'s floor.
  - Admin fakes that discard the slug, and no test of switching site with the editor open.
  - `SaveDraftRevisionAsync` is public, uncalled outside tests, and takes no caller (`PostRevisionsFacade.cs:28`).
  - PP19.11a's prompt does not list `PostRevisions`, `PostTerms`, and `PostTermLinks`.
- **Traceability.**

  | Requirement | Standing | Evidence |
  | --- | --- | --- |
  | POST-001 | Met | `BlockDocumentReaderTests`, `BlockDocumentJsonTests`, `BlockDocumentExampleTests` |
  | POST-002 | Met in the editor; photos wait for PP6 | `block-editor-engine.spec.ts`, `block-editor.e2e.ts` |
  | POST-003 | Met | `post-autosave.spec.ts`, `post-history.e2e.ts`, `PostRevisionsFacadeTests`, `PostRevisionDiffTests` |
  | POST-004 | Partly (high 2) | `PostsFacadeTests`, `post-editor.e2e.ts` |
  | POST-005 | Met to `publishing` (high 3) | `PostPublishingFacadeTests`, `PostScheduleFacadeTests`, `PostScheduleWorkerTests`, `post-publish.e2e.ts` |
  | POST-006 | Met but for images (medium 3) | `PostReadinessCheckTests`, `PostReadinessFacadeTests`, `post-publish.e2e.ts` |
  | POST-007 | Recorded; served by PP8.9 | `PostRedirectsTests`, `PostRedirectsFacadeTests` |
  | POST-008 | **Not met** (high 1) | none |
  | POST-009 | Not PP5's: PP7 and PP9 | none |
  | POST-010 | Met; the Owner's switch is PP10.1's | `PostReviewFacadeTests`, `PostReviewApiTwoSiteTests`, `post-publish.e2e.ts` |
  | BIZ-001 | Partly (high 3) | `post-publish.e2e.ts` |

- **Checkpoint** ("writes a post with a recipe card, autosaves, restores a revision, previews, schedules, and publishes"): each
  but "previews" is shown by a suite of its own (`block-editor`, `post-editor`, `post-history`, `post-publish`), against a stand-in
  API, with the server side in the C# suite. No single run joins them, and none ran against the real API in a browser.
- **Not verified:** the walk-through under `aspire run`; OpenAPI diffed against the client; migrations read in full; the
  audit reviewers read code and ran nothing (the runs above are this prompt's).

### PP5.19a An account's display name - done

```text
SCOPE: Give an account an optional display name - what the person is called on what they write - with account routes to read
and replace it.
CONSTRAINT: POST-004, ACCT-001; Template B; add-endpoint.
RESTRICTION: The caller's own account only. Kept as typed; never taken from an address, logged, or audited. Ends no session.
No screen here (PP5.19b).
UTILIZATION: api-contract-checker.
BEHAVIOR: Plan, wait for approval, implement with schema and route tests.
```

*Added at PP5.19 (owner-approved, 2026-11-30):* PP5.19 named people by a display name no account had. Its delivery note
covers both.

### PP5.19 Names of a blog's writers for bylines - done

```text
SCOPE: Add a read that names the members of a site a post may be by - account id and display name, nothing else - for every
role that may set a byline, and name the author on the post's detail and list.
CONSTRAINT: POST-004, SITE-010; Template B; add-endpoint.
RESTRICTION: Never an email address, role, or status; suspended members are not offered. An Author sees only themself. A post
by an account no longer a member still names its author. The members list stays the Owner's alone.
UTILIZATION: site-isolation-auditor, api-contract-checker.
BEHAVIOR: Plan, wait for approval, implement with role and two-site tests.
```

*PP5.19a and PP5.19 delivery note (2026-11-30):* the plan found that no account had a display name and proposed a split; the
owner approved it with both recommendations (a name per account; PP5.19a and PP5.19 built, PP5.19b written). Delivered as
planned, plus the review fixes below. No screen changed.

- **PP5.19a.**
  - `ApplicationUser.DisplayName` (nullable, `nvarchar(100)`), `CK_AspNetUsers_DisplayName`, and the migration
    `AccountDisplayName` (the twenty-third), whose rollback refuses while anyone has a name (`THROW 51028`).
  - `GET`/`PUT /api/v1/account/profile` (`ProfileController`, `IAccountProfileFacade`, `DisplayNameRules`), on the
    signed-in account allowance. No `Idempotency-Key`: a repeat saves nothing, and the name stays out of the store.
  - The development seed names the two accounts it makes ("Robin Baker", "Sam Crumb"); one already there is left alone.
- **PP5.19.**
  - `GET /api/v1/sites/{siteSlug}/post-authors` (`PostAuthorsController`, `IPostAuthorsFacade`): an Owner or Editor the
    active members, an Author themself. `{ id, name }`, paged by id (`PostAuthorCursor`).
  - `authorName` on `PostDetail` and `PostSummary`, so on every answer that carries a post; the admin client reads it.
  - `IAccountNames` (Accounts) and `ISiteActiveMembers` (Sites), each with declared readers in `DomainBoundaryTests`.
  - `PostDetailReader` builds every `PostDetail`. `PostPublisher` answers with the committed row (`PostPublishOutcome`), so
    the Worker's publish reads neither filing nor name after it commits.
- **Reviewers.**
  - `site-isolation-auditor`: no hole. Three minors and five test gaps, all taken: a byline moved by a save to anyone who does
    not write here is refused alike and names nobody; foreign cursors checked against the exact order; a deleted site, the
    crossing account, and a removed member over the route; `ISiteActiveMembers`' readers declared.
  - `api-contract-checker`: the pinned route list lacked `post-authors` (fixed); stale OpenAPI and client text (fixed); the
    400, the 409, and the default page tested. **Recorded, not changed:** an Author's *new* post is refused if it sends their
    own `authorId` (PP5.6's rule); the route's text and PP5.20's hand-off say so.
  - `architecture-reviewer`: no blockers or majors. Taken: the unreadable cursor throws, `AddAccountNames` is internal, the
    boundary scan covers it, and the name rules also refuse reordering marks and names drawn as nothing.
  - All three: a post write's stored idempotent answer holds `authorName` for up to 24 hours. Accepted in the plan; the
    comments that said otherwise were corrected, and PP19.11a has the hand-off.
- **Tests.** `Accounts/DisplayNameRulesTests`, `Api/ProfileApiTests`, `Api/PostAuthorsApiContractTests`,
  `Persistence/AccountDisplayNameSchemaTests`, `Posts/PostAuthorCursorTests`, `TwoSite/PostAuthorsTwoSiteTests`,
  `DomainBoundaryTests`, and the pinned inventories and contracts; in the admin app, `posts-client.spec.ts` and
  `post-form.spec.ts`.
- **Verification.**
  - `dotnet build` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors. `dotnet format
    --verify-no-changes`: clean.
  - The whole C# test project: 5,829 of 5,829.
  - Ten mutations, each caught (the raw statement's site condition, the active filter, the Author's answer, the page's extra row, an
    address for a name, a deleted site, a byline moved to anyone, the list's names, the repeat, the reordering marks).
  - `npm run lint` clean; `npm test`: ui 193, admin 865, site 1. Playwright `post-editor`, `post-history`, `post-publish`: 73
    passed, 8 skipped (the phone tests outside Chromium).
- **Not verified or left.**
  - A walk-through under `aspire run` (the owner's run was not restarted; its migration job may apply `AccountDisplayName` to
    the local database when it next starts).
  - Until PP5.19b, a name can only be set through the API, and local accounts seeded earlier have none.
  - Nothing stops a name posing as someone else's or as PantryPress; the operator's console (PP19) is where that is acted on.
- **Hand-offs** (each written into its prompt): PP5.19b, PP5.20, PP7.11, PP10.3, PP19.11a.

### PP5.19b Your name, in the admin app - done

```text
SCOPE: Add "Your name" to the account menu: a small screen where the signed-in person reads and changes the name on what
they write.
CONSTRAINT: POST-004, PNFR-007; Template H; add-admin-component.
RESTRICTION: Says where the name shows - on every post they wrote, on every blog - before it is saved. Never suggests an
address as a name. Account work, under /dashboard/account, never beside a site.
UTILIZATION: design-review, api-contract-checker.
BEHAVIOR: Plan, wait for approval, implement with component tests, a Playwright flow, and axe in both themes.
```

*Hand-off from PP5.19a:* `GET`/`PUT /api/v1/account/profile` with `{ displayName }`; null clears it; a 400 names
`displayName`, and 409 `changed-elsewhere` is sent again. No `Idempotency-Key`, so it is an explicit save rather than an
autosave, which would also rename the person mid-word everywhere. The allowance is the signed-in account's 30 a minute, shared
with password and two-step changes. Build it before PP5.20, whose picker is nameless until people have names.

*PP5.19b delivery note (2026-11-30):* delivered as planned, plus the reviewers' fixes below. No server code changed.

- **The screen.** `/dashboard/account` (`features/account/your-name.*`, `ppa-your-name`), the account's own address beside
  no site; `account/security`, which account emails link to, is still unbuilt and still meets the dashboard's not-found
  screen. One box, one **Save**, and **Undo changes** while there is a change. `ProfileClient` (`core/session/`) is the
  typed client, reading `displayName` alone and nothing else.
- **The menu.** `Your name` in both of `AccountMenu`'s layouts, marked as where the reader is; the shell's existing
  close-on-press now covers the drawer's account block too, or the modal menu would stay over the screen it opened.
- **The decisions.** Saving is a press, not an autosave (PP5.19a's hand-off), with the leave guard
  (`unsavedNameGuard`), a `beforeunload` prompt, and no local draft - so a reload drops an unsaved name, as the auth forms
  do; and emptying the box plus Save is how a name is removed. Both were put to the owner in the plan and approved.
- **The library.** One new icon, `account`, and `PP_ICON_NAMES` exported so the showcase lists every icon from the
  library's own set rather than a hand-kept copy (it had already fallen one behind).
- **Reviewers.**
  - `api-contract-checker`: no blockers or majors. Taken: `account-not-found` (404) now goes to sign-in like a 401,
    rather than offering a Try again that can never work; the duplicate `validation-failed` and `changed-elsewhere`
    constants are gone (the code is imported from `account-client`); the browser flow answers 401 and 429 too. **Recorded,
    not changed:** the box states no character count and `Retry-After` is not reworded, because the server's titles say
    both in words and `form-feedback` deliberately restates no rule of the API's.
  - `design-review`: no blockers. Taken (the major): nothing had said a name was unsaved - a note now goes as soon as the
    box changes, so "Your name is saved." cannot sit over a name that is not; **Undo changes** puts the saved name back;
    and the leave question names the name the posts would keep. Taken (minors): `maxlength` of 100 and `(optional)` on the
    box, the drawer link marked visibly and not only to assistive technology, the notice's spacing on the house pattern,
    a superseded leave question answered rather than left hanging, and tests for the unload prompt and for the drawer
    closing without device emulation. **Declined:** a "Posts will say: By …" preview, because the public byline's wording
    is PP8's and inventing one here would promise a format that does not exist yet.
  - Also fixed while reading: a save no longer writes over words typed while it was on its way.
- **Tests.** `core/session/profile-client.spec.ts` (6) and `features/account/your-name.spec.ts` (23: every state, the
  address nowhere on the screen, spaces kept, the clear, the no-change answer, the 409 resend and a second refusal, 401,
  the account gone either way, undo, the stale note, the question's words, the unload prompt, both leave answers, and
  axe); two added to `features/dashboard/dashboard.spec.ts` (the menu's item and the narrow drawer closing); and
  `e2e/account.e2e.ts` (13 per browser: reached from the menu by keyboard, saved as typed with no idempotency key, read
  back on a new document, cleared, refused, resent, 401, 429, offline, the leave question, axe with contrast in both
  modes, and the phone's menu).
- **Verification.** `npm run lint` clean; `npm test`: ui 193, admin 896, site 1. `npm run build` of the library and the
  admin app, then `check:admin-build`: 7 documents, no inline script. Playwright `account.e2e.ts`: 25 passed, 1 skipped
  (the phone test outside Chromium) in Chromium and WebKit. The whole browser suite in those two: 273 passed, 10 skipped,
  5 failed - every one of them proven pre-existing by re-running them on a stash of this work (`post-publish` in both, and
  `block-editor` Alt+F10 and the showcase's focus ring in WebKit).
- **Not verified or left.** Firefox will not launch on this machine at all ("Could not find profile folder", before any
  test runs, and it fails `dashboard.e2e.ts` the same way), so the flow is unproven there. `npm ci` had to be run first:
  `@tiptap/*` was missing from `node_modules`. No walk-through under `aspire run`. A name still has no version, so
  `changed-elsewhere` resent blind writes over a name set on another device a moment earlier - the hand-off asks for
  exactly that.
- **Hand-off** (written into its prompt): PP5.20.

### PP5.20 Choosing a post's author - done

```text
SCOPE: Let an Editor or Owner choose a post's author in the editor, from PP5.19's names.
CONSTRAINT: POST-004, POST-006; Template H; add-admin-component.
RESTRICTION: An Author's byline stays a sentence. The readiness item "Choose who this post is by" (author-missing) must lead
to this box from the publish panel, and not be shown to a person who cannot act on it without saying who can.
UTILIZATION: design-review, api-contract-checker.
BEHAVIOR: Plan, wait for approval, implement with component tests and a Playwright flow.
```

*Hand-off from PP5.18:* the panel's `targetOf` gives `authorId` no place today. The Worker's missed outcome is not on the post,
so a missed schedule's reason is worded as likely; putting it there is a schema change that needs a prompt of its own if
wanted.

*Hand-off from PP5.19:* `GET …/post-authors` (`posts-read`, a page of up to 100 by `nextCursor`; read every page) gives
`{ id, name }`, unsorted, and `name` is null until PP5.19b's box is used, so the picker words a nameless person without an
address ("Someone with no name yet") and offers "Your name" to the caller. A post already by someone who left is not in the
list: keep it selected, shown by `authorName`. An Author is offered themself, but a **new** post of theirs is refused if it
sends any `authorId`, their own included (`PostEditor.TrySettleAuthor`, SITE-010's rule, left as it stands); an Author's
editor sends none, or what it read. A save answers with the new `authorName`.

*Hand-off from PP5.19b:* people can have names now, so the picker's "Someone with no name yet" is for an account that has
not set one, never for a screen that does not exist; **Your name** at `/dashboard/account`, offered from the account menu,
is where the caller sets their own, and a link to it is the way to answer "my name is wrong here". `ACCOUNT_PATH` lives in
`features/account/your-name.ts` and `AccountMenu` spells the same address itself, since importing it would pull the screen
into the menu's chunk; a third user of that address owes a shared constant.

*PP5.20 delivery note (2026-11-30):* delivered as planned, with the two decisions below taken by the owner before any code
was written. No server code changed; one server test gained the assertions the client now leans on
(`PostAuthorsApiContractTests`).

- **The decisions.** "No one" is offered **only while the post has none** (so choosing a writer is a step forward and
  never a step back; taking a byline off a post on purpose is nobody's prompt yet), and the box sits in **a card of its
  own**, so the readiness item has a heading to land on and the sidebar says where the writer is set.
- **The PP5 audit's high 2 is half closed:** `author-missing` has a screen behind it now, so the check no longer tells a
  blogger to choose something nothing offers. POST-004's other half, the featured and pinnable images, stays PP6.1's.
- **The screen.** The sidebar's **Who it's by** (`post-byline-heading`), after Summary, which gave up the byline sentence
  it held.
  - An Owner or Editor gets `pp-field label="Writer"` over a native `select pp-select` (`data-field="authorId"`): the
    caller first as themself ("Robin Baker (you)", or "You" while their own name is not known), the blog's other people
    by name, then "Someone with no name yet" for an account that has set none - never an address - and, when the post is
    already by somebody the blog no longer offers, that person last, by the post's own `authorName`, kept selected -
    with the hint saying so, but only when the list was read, since a list that failed knows nothing about anybody.
    "No one yet" is first while there is no writer and gone once there is one.
  - An Author reads a sentence (`bylineWords`): "Written by you.", "Written by Sam Crumb.", "Written by another member of
    this blog." for someone with no name, "No one is named as its writer yet." - and `WHO_CHOOSES`, the one sentence
    saying whose choice it is, which the publish panel says too.
  - No picker before the post exists: a new post is its maker's (PP5.6) and sends no `authorId`, their own included,
    which is exactly what an Author's new post needs; the writer the first save settled on fills the box as the address
    does (`PostAutosave.saved`, `created`). Without that, the next save would have sent none and cleared the byline.
  - **Your name** is linked as the answer to "my name is wrong here": beside the picker always, and in the sentence only
    where the name in it is the reader's own, so it never reads as an offer to change somebody else's byline.
    `ACCOUNT_PATH` moved to
    `core/navigation/account-path.ts` - the third user of that address, which PP5.19b said owes a shared constant - and
    `AccountMenu` and `YourName` read it from there, with no screen pulled into another's chunk.
- **The seam.** The byline became a real form field (`PostFields.authorId`, `''` for nobody), so it rides what posts
  already have: a choice autosaves, `post-changed` keeps the person's own choice over a newer copy (`withFields`), a
  refusal lands on the box (`placeErrors`, which no longer lists it apart), and the trash disables it as it does the
  chips. `contentOf` sends the form's byline and lost its unused `base`. `restoreFields` takes the byline the post has,
  so a draft kept on a device before this prompt keeps the post's writer rather than clearing it.
- **The panel.** `authorId` joined `BOXES`, so **Show me** closes the drawer and focuses the box, and `placeWords` says
  "Who it's by". `whoFixes(code, role)` is new: for an Author the `author-missing` item is still listed - it is why their
  post's search result is thin - with `WHO_CHOOSES` and no way on, since they have no box for it. `showMarked` skips it
  for them too.
- **The client.** `PostsClient.postAuthors` (limit 100, cursor) and `allPostAuthors` (every page, the `allTerms` shape),
  with `readPostAuthorPage` accepting `{ id, name }` and nothing else. The order the route gives says nothing, so the
  screen sorts; `bylinePicker` is pure and tested on its own.
- **States.** Loading says so beside the box; a failed read says it in a notice with **Try again** and still offers the
  caller and the post's own writer, so a post can be taken on without the list; a 401 goes to sign in with
  `next`; an Author's screen reads no list at all.
- **Reviewers.**
  - `design-review`: no blockers; two majors and eight minors. **Taken:** moving a byline moves who can open the post
    (SITE-010), which nothing said - the field's hint now says "An author can only open a post they're named on", and
    says "once it's published" of where the name shows; the kept-writer caveat moved into that hint, so a screen reader
    meeting the box by **Show me** hears it with the box; an Author reading somebody else's name is no longer offered
    "Change your name", which read as an offer to change the byline; the inline link takes a finger's target under a
    coarse pointer, as the panel's links do; the Playwright flow now proves Tab reaches the box and no longer calls
    `selectOption` a key press. **Recorded, not changed:** several people who have set no name all read "Someone with no
    name yet" and are told apart only by position, since `post-authors` gives `{ id, name }` and nothing else by
    design - telling them apart needs a field on that route, which is a prompt of its own; no way back to "No one yet"
    (the owner's decision above) and no Undo for a byline; the picker stays live while the list loads, so an early
    choice is honoured and a label may settle under it; `role="status"` on the loading note is created with its text, as
    the categories note beside it is; and arrowing a closed list can save an intermediate writer if the hand rests
    there for a second and a half.
  - `api-contract-checker`: no blockers or majors; seven minors. **Taken:** the "doesn't write here now" line was
    claimed from a list that had not been read, so a failed read called every other member departed - `keptAuthor` is
    now only told when the list is known, with the writer's option kept either way, and both specs assert it; the page
    reader is tested directly and refuses an empty id, which is the editor's own word for nobody; a spec proves an edit
    to a post by a departed writer sends their id back; `PostAuthorsApiContractTests` now pins the page's `items` type
    and its nullable `nextCursor`, and that the ceiling is 100, the number the client sends. **Recorded, not changed:**
    the `limit` parameter carries no range in the document (the rule is the validator's, said in the 400), so pinning it
    there would be a server change; a 429 from the writers read offers Try again without reading `Retry-After`, exactly
    as the categories read does; and `allPostAuthors` stops after 50 pages, as `allTerms` does. It confirmed the role
    cases: a new post sends no `authorId` for anybody, an Author re-sends only what they read, and an unchanged byline
    is never asked about, which is what makes a departed writer's post safe to save.
- **Tests.** `byline.spec.ts` (the options, their order, the kept writer, the unread list, the sentences),
  `post-form.spec.ts` (the byline as a field, the draft written before it), `post-autosave.spec.ts` (the writer a create
  settled on, the older draft), `publish-panel-state.spec.ts` (`targetOf`, `placeWords`, `whoFixes`),
  `posts-client.spec.ts` (the paged read, the page reader field by field, and what each refuses), `post-editor.spec.ts`
  (ten new: the options, no one yet and a save, the writer who left - with the save that keeps them and the hint the box
  is described by - the failed read and Try again, an Author's sentence, no picker before a post exists, a refused
  byline, the trash, a session ending, axe, and in the panel's own block the item leading to the box and an Author being
  told who can), and `PostAuthorsApiContractTests` (the page's items and nullable cursor, and the ceiling the client
  sends).
- **Verification.** `npm run lint` clean; `prettier --check` clean; `npm test`: ui 193, admin 928, site 1. `ng build` of
  the library and the admin app, then `check:admin-build`: 7 documents, no inline script. `dotnet build`: 0 warnings, 0
  errors; `dotnet format --verify-no-changes` clean; `PostAuthorsApiContractTests` 6 of 6, the one C# file this prompt
  touched (the whole C# project could not be got green on this machine today - see below). Playwright in Chromium and
  WebKit: 279 passed, 10 skipped, 5 failed - every one of them pre-existing, each proven by running it with this work
  stashed (`post-publish` "finds what must be fixed" in both, `block-editor` Alt+F10 and the showcase's focus ring in
  WebKit; `recipe-editor` "makes a recipe by keyboard" failed in Chromium on one run, was proven pre-existing the same
  way, and passed on the next). The new flows pass in both: `post-editor` "chooses who the post is by, by keyboard" and
  `post-publish`'s two PP5.20 tests. Four mutations, each caught: the "No one" option always offered, the writer who
  left dropped from the list, the writer a create settled on not taken, and `whoFixes` never answering.
- **Not verified or left.** Firefox still will not launch on this machine (PP5.19b's note), so the flow is unproven
  there. No walk-through under `aspire run`.
  - **The whole C# suite is not green on this machine today, and this change is not why.** Four runs of all 5,829:
    1,429 failed, then 1,516, then 22 with this work stashed, then 107 with it back. Every failure is a database one -
    `SqlConnectionFactory.TryGetConnection` under `AccountApiFixture.RegisterAsync`, or `MigratedDatabase`'s fixture
    finding the migration job exited 1, which fails its whole collection at once and is what makes the counts swing so
    wide. None is in Posts, the byline, or the one test file this prompt touched (`PostAuthorsApiContractTests`, absent
    from every failure list, and 6 of 6 when run alone). The owner's `aspire run` had been up for 45 hours and its SQL
    container was OOM-killed (exit 137) during the first run: Docker here is given 7.7 GB, and the suite starts SQL
    containers of its own beside it. Worth settling before the next prompt leans on the suite - more memory for Docker,
    or the local run stopped first - and the 22-failure run is the floor to measure against, since those 22 fail without
    this work.
  - An Owner or Editor cannot take a byline off a post once it has one, by the decision above, and there is no Undo for
    a byline beyond choosing again.
  - Two people who have both set no name read the same in the picker and are told apart only by their place in it, which
    cannot be mended in the client: the route gives `{ id, name }` on purpose.
  - A name posing as somebody else's is still the operator console's (PP19). The admin app's `block-editor.css` budget
    warning is pre-existing (the file is untouched).
- **Hand-offs** (each written into its prompt): PP5.22 (whether a list row says who a post is by), PP18.6 (who a post
  made by a publishing key is by, since a key has no caller account and a post made with no `authorId` is the caller's).

### PP5.21 Put back with a new address - done

```text
SCOPE: Let a post whose address was taken while it was in the trash be put back at another: the restore route takes an
optional slug, and derives a free one when asked to.
CONSTRAINT: POST-007, PP5.6, PP5.15; Template B; add-endpoint.
RESTRICTION: One address, settled as a save settles one (reserved, taken, redirected-from). A post never published owes no
redirect; one that was owes it only when it is next published. Additive: no body is today's behavior.
UTILIZATION: site-isolation-auditor, api-contract-checker.
BEHAVIOR: Plan, wait for approval, implement with two-site and twin-id tests.
```

*PP5.21 delivery note (2026-11-30):* the plan put three judgment calls to the owner, who approved all three
recommendations (the route answers the post; a settled address counts up from the post's own, not its title; a put-back that
moves the post keeps the move in history). Delivered as planned, plus the reviewers' fixes below. No screen changed.

- **The route.** `POST .../posts/{postId}/restore` takes an optional `RestorePostRequest { slug, deriveSlug }`
  (`[FromBody(EmptyBodyBehavior.Allow)]`): **no body is the answer it always was**, a `slug` is settled as a sent address is,
  and `deriveSlug` has the server settle one. Both together is a `slug` field error. No new error code.
- **Breaking, on purpose and recorded:** the success answer is **200 with `PostDetail`**, not 204, because a put-back that
  may land where nobody chose has to say where it landed; 415 joins its declared answers because it takes a body at all.
  Admin v1 is pre-release, so the decision-log row, the contract tests, the OpenAPI document, and the admin client change
  with it (api-contract.md).
- **Settling, in the facade** (`PostsFacade.SettlePutBackAsync`): a sent address is checked against the site's posts alone,
  as a save's is, and is accepted where a redirect leads from it; otherwise the post's own address when it is free and not a
  word the blog has since kept - a redirect from it is no obstacle either, which is what a save keeping its post's address
  does; and only then, if the caller asked, the first free address counting up through `PostSlugs.Candidates`, passing over
  reserved words, the addresses the site's posts hold, and the ones its redirects lead from. Exhausted is a `slug` field
  error. `PostEditor.PutBack` writes the address and clears the trash date, and says whether the post moved.
- **History and redirects.** A move writes the draft revision it owes through the same coalescing a save follows (the slug is
  part of `PostSnapshot`, and compare shows it); a put-back at its own address writes nothing, as before. Neither writes a
  redirect: the address a 301 is owed from is the one readers were last shown, so a post never published owes none and one
  that was leaves it behind at its next publish, which `PostRedirects.Plan` already decides.
- **Not a rename.** A put-back of a post that is not in the trash changes nothing, whatever the body asks for, and the route
  takes no version, because nothing in the trash is edited.
- **Reviewers.**
  - `site-isolation-auditor`: **no hole.** Five minors, all taken: the twin-id test is now a theory where site B holds the
    very address A counts up to - as a post in one leg, as a redirect's in the other - and `IgnoreQueryFilters()` on either
    read fails the matching leg; it also asserts the new revision landed under A's site and B's history did not grow; the
    redirect repository joined the "no site throws" test; the sweep gained a sent-address put-back. The fifth was a
    behaviour nuance, now decided and pinned: the post's **own** address is taken back though one of the blog's redirects
    leads from it (`A_put_back_goes_back_to_its_own_address_though_a_redirect_leads_from_it`), recorded in `content.md` and
    the facade's own words.
  - `api-contract-checker`: one **major**, fixed - the admin client's `'new'` sentinel for "settle one" collided with
    `/new/`, a perfectly legal post address, and would have sent `deriveSlug` for it. The argument is now
    `PostPutBackAddress` (`{ slug } | { derive: true }`), with `{ slug: 'new' }` tested. Minors taken: the binder's own 400
    is described, the 400 and 409 say a corrected put-back needs a new `Idempotency-Key`, `deriveSlug: false` is defined,
    the answer's `revision` is described, and an HTTP test now covers the body-less call (the one layer
    `EmptyBodyBehavior` lives in). **Recorded, not changed:** Recipes' own `restore` still answers 204 - a different job,
    and the decision log says why the put-back must say where it landed; and the convention-added 422 carries no
    description on any admin route, which is uniform and pre-existing.
- **Tests.** `Posts/PostsFacadeTests` (nine put-back cases: sent, settled, own-when-free, a word the blog since kept, the
  redirect it passes over and the sent one it does not, taken, the three field errors, history kept, and the live post that
  changes nothing), `Posts/PostEditorTests.A_put_back_writes_its_address_and_says_whether_the_post_moved`,
  `Posts/PostRedirectsFacadeTests` (three: no redirect from the put-back, the next publish leaves it, a post never published
  owes none, and the own-address case), `Api/PostsApiContractTests.Putting_back_says_how_its_address_is_settled`,
  `TwoSite/PostsApiTwoSiteTests` (the twin-id theory, an address only the other site holds, the key replay, the body-less
  call), `TwoSite/PostsTwoSiteTests`, and `posts-client.spec.ts`.
- **Verification.**
  - `dotnet format --verify-no-changes`: clean. `npm run lint`, `npm run format:check`: clean. `npm run build` and
    `check:admin-build`: 7 documents, no inline script.
  - `npm test`: ui 193, admin 929, site 1, all passed.
  - Every Posts and two-site suite, and the posts' contract suites (`~Posts|~TwoSite|~Api.Post`): **1,835 of 1,835**.
  - Two mutations, each caught by the leg that owns it: `IgnoreQueryFilters()` on the address read
    (`PostRepository.HeldSlugsAsync`) and on the redirect read (`PostRedirectRepository.HeldFromSlugsAsync`).
  - The whole C# project: 5,761 of 5,849, and **not one of the 88 is a Posts, Recipes, or Sites test**. Eighty-six are
    the Identity and session suites (registration answering 500 from their shared fixture) and they pass when those
    suites run on their own, 93 of 95: the full suite's parallel SQL fixtures exhaust Docker's 8 GB beside a running
    `aspire run`. A second full run was worse and was abandoned for that reason, and the test containers it orphaned were
    removed. The other two are `MigrationWorkerTests`, which fail alone with Docker idle too, and sit in no path this
    change touches - nothing of this prompt is under `MigrationService/`, `Managers/Persistence/`, or
    `Tests/Persistence/`; their loopback endpoint's reset is not seen as a transient SQL error on this machine, so no
    retry is logged and the two-minute backstop fires.
  - **Not verified:** those two against a clean checkout - `main` carries no `src/` and a `dev` worktree would not
    compile here, and the tree's other uncommitted work was not set aside to get a baseline; a walk-through under
    `aspire run`; Playwright, which has no trash flow to run (the trash is still reachable only through the API, so no
    screen exercises any of this yet).
- **Hand-off to PP5.22:** the screen. `post-autosave.restore()` still dead-ends on `RESTORE_TAKEN` though the route now
  offers a way out, and `PostsClient.restore` takes the address nobody passes yet; the editor and the trash tab are where
  "Put it back" learns to offer another address, and the frontend spec's sentence about the trash is PP5.22's to extend. A
  moved put-back inside the five-minute coalescing window leaves the revision unwritten, as any save in that window does;
  no test pins that, and PP5.4's rule is why.

### PP5.22 Deleting posts, and the trash - done

```text
SCOPE: Delete a post from its editor and from the list, and add the trash tab with put back - at a new address when the old
one is taken (PP5.21) - and search by title on the list.
CONSTRAINT: POST-004, SITE-010; Template H; add-admin-component.
RESTRICTION: Deleting asks first and offers Undo; a post readers see, or are about to, says to take it down first. The trash is
never emptied. No cursor crosses lists (PP5.18).
UTILIZATION: design-review, api-contract-checker.
BEHAVIOR: Plan, wait for approval, implement with component tests, a Playwright flow, and axe in both themes.
```

*Hand-off from PP5.20:* a post's writer can be chosen in its editor now, but no list row says who a post is by, though
`authorName` has been on every summary since PP5.19. The list is this prompt's to change, so decide here whether a row
names its writer (and, for an Owner or Editor looking at a blog with several, whether that is worth a column of its own);
an Author's rows are all their own, so it would say nothing to them.

*PP5.22 delivery note (2026-12-01):* the plan put three judgment calls to the owner, who approved all three recommendations
(the writer in the row's meta line for an Editor or Owner; one question offering a nearby address when a put-back's own is
taken; Delete as a quiet button in the editor's header). Delivered as planned. PP5.20's hand-off above is answered by the
first of them. No server change: every route this screen uses was already there (PP5.6, PP5.21).

- **The list** is now `post-list.{ts,html,css}` with its first spec, `post-list.spec.ts`, and three tabs: **All posts**,
  **Waiting for review** (an Editor's or Owner's, as before), and **Trash** (`?deleted=true`), which everyone has - the API
  answers an Author only their own posts (SITE-010). **Search by title** is the server's (`?q=`), with "No posts match" and
  Clear the search, and a refused search said in the API's words with the same way out.
- **The address holds the tab and the search, never the page.** Changing list drops the cursors as it changes rather than
  when a page lands, so a list whose first read failed is tried again from its own start: no cursor crosses lists (PP5.18).
- **A row names its writer** for an Editor or Owner, after the date it was edited, with the dot between them drawn in CSS so
  it is seen and not read out.
- **Deleting asks first**, in an alert dialog whose default is Cancel, from a row or from the editor's header; a post readers
  see, or are about to, is told to take it down or cancel its time first and pointed at the post or the Publish panel, with
  no delete offered and the API's `post-not-draft` as the backstop for a status moved in another tab. A post that goes to the
  trash says so in a toast with **Undo**. The trash is never emptied, and nothing deletes a post for good.
- **The editor** keeps the post on screen after a delete, read-only under its own "This post is in the trash" notice, which
  is the second way back; `PostAutosave.trashed()` stops saving exactly as the next save's answer would, and every word typed
  stays on the device until the put-back saves it over the post (`post-autosave.spec.ts` proves both).
- **Putting back** asks for no address. Once another post is found at it (`post-slug-taken`), one question offers the one way
  on - a nearby address the server settles (PP5.21) - and the toast names where the post landed, because its address changed.
  `RESTORE_TAKEN`'s dead end is closed in the editor too.
- **Client.** `PostsClient.delete` (204) and `PostAutosave.restore(address?)`. `PostPutBackAddress` moved beside the list's
  own contracts, where PP5.21 had left its doc comment orphaned from `POST_SLUG_TAKEN_CODE`.
- **Reviewers.**
  - `design-review`: **no blockers**, three majors, all taken. (1) A question's toast and its move of focus waited on
    nothing, so they ran while the modal still held the page inert: focus had been landing on `<body>` after every
    dialog-driven delete and put-back, and the jsdom `showModal` stand-in - which has neither inertness nor native focus
    return - had been passing it. Both now wait for the close, as the version flow already did, and three focus
    assertions moved into the browser, where they can fail. (2) A row's action was `disabled` while it worked, so the
    press blurred it and the question it opened had no opener to return focus to; it keeps `busy` and disables only the
    *other* rows. (3) The editor's half was unproven: five component tests and an axe run with its question open.
    Wording taken: the missed-schedule case, the editor saying where a moved post landed, the reason moved inside the
    trash notice (so it is not said twice, nor read before the button), "Not now" for the one "Close", "Show all posts"
    for the one "Clear", an empty All tab that no longer claims a first post, a tab-aware description, the Undo toast
    taken away before the next action, and the separator as a real character spaced by a margin rather than generated
    content, which some screen readers read out. Left as noted: the recipe library shares the `disabled` pattern where
    no question follows it.
  - `api-contract-checker`: **no blockers**, two majors, both taken. A put-back the server settled refuses at its `slug`
    field - the sentence that says every address along the post's own is taken - and the screen was discarding it for a
    validation title that names nothing; and a delete's **Undo** ignored `post-slug-taken`, a code the same call answers
    for the Trash tab, so it now goes through the same put-back and gets the same question. Minors taken: a client-seam
    test for `delete` and for the `deleted` and `review` options, the dead `POST_NOT_DRAFT_CODE` dropped, the 409's
    meaning widened in the copy, and `ListPostsQuery`'s missing `Review` parameter doc (PP5.17's). It confirmed the
    doc-comment audit this prompt asked for: every post code carries its own, and nothing was lost in PP5.21's move.
- **Tests.** `post-list.spec.ts` (23 cases: the tabs by role, the writer's name and its absence for an Author, the address's
  tab and search, searching and emptying the box, no match, a refused search, no cursor across lists, the delete question
  and its cancel, the trash with Undo, a key per press, a live post told to be taken down, `post-not-draft`, the put-back and
  its taken-address question, the field-said refusal, an Undo that meets a taken address, the trash's own empty state and
  no pills, Try again, the 401 hand-off, and axe with a question open and without); `post-editor.spec.ts` (five new: the
  question cancelled, the trash with Undo and where focus goes, the take-down hand-off to the panel, the new-address
  put-back and what it says, and axe with the question open - and its author-queue case now expects the trash tab it has);
  `post-autosave.spec.ts` (two, for `trashed()`); `posts-client.spec.ts` (`delete`, and the trash and queue options);
  `post-trash.e2e.ts` (7 flows: delete with Undo and the Trash tab by keyboard, the new address, search, the live post,
  delete from the editor, and axe in light and dark).
- **Verification.**
  - `npm run lint`, `npm run format:check`: clean. `npm run build` and `check:admin-build`: 7 documents, no inline script.
  - `npm test`: ui 193, admin 961 (32 new), site 1, all passed.
  - Playwright in Chromium: `post-trash` 7 of 7, including the three focus assertions jsdom cannot make; with
    `post-editor` and `post-history` beside it, 20 of 20.
  - Two mutations, each caught: a put-back refusal read from the title rather than its field, and an Undo that put the
    post back without asking about the address.
  - **Pre-existing, not this prompt's:** `post-publish.e2e.ts`'s "finds what must be fixed…" fails on the block editor's
    caret after **Show me** - typing lands at the end of the first paragraph instead of the named block, so the placeholder
    stays and the check still says "Must fix". It fails identically with this prompt's editor changes stripped out, so it
    belongs to the uncommitted PP5.19/PP5.20 work in the tree; `block-editor.spec.ts`'s Alt+F10 case flaked once in the same
    area and passed on its own and on every rerun.
  - **Not verified:** a walk-through under `aspire run`; Firefox and WebKit, and the phone projects, for the new flow.
- **Left for later, deliberately:** no status filter on the list (the client has one; no prompt asks for a screen), no
  "empty the trash" (never), and no address box in the put-back question - the editor's Address field is where a particular
  address is typed, once the post is back.

## PP6 — Media library

### PP6.1 Media module and asset entity - done

```text
SCOPE: Create Modules/Media/ and add MediaAsset (SiteId, original blob pointer, hash, type, dimensions,
alt text, caption, credit, focal point, status).
CONSTRAINT: MED-001, MED-003; Template C; add-media-feature.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

*PP6.1 delivery note (2026-12-01):* the plan was approved with its five recommendations: the PP5 hand-offs split into PP6.1a
and PP6.1b, the original is the bytes as uploaded, a site may hold the same file twice, no uploader is recorded, and posts
check photos through a contract, never a foreign key.

- **Shipped.** One site-owned, private table in `Modules/Media/` (PP-D06), and no route, upload, blob, scanner, or UI.
  - `MediaAsset` (`ISiteOwned`): file name, type, size, SHA-256, original blob name, width and height, alt text (500, a
    post's own limit, held by a test), caption (500), credit (200), focal point in whole thousandths (the middle until
    moved), status, times, and a `rowversion`. Key `(SiteId, Id)`; no other index and no foreign key in or out.
  - `Contracts/`: `MediaAssetId`, `MediaType` (Jpeg 1, Png 2, WebP 3, Heic 4), `MediaStatus` (Staged 0, Accepted 1, Ready 2,
    Rejected 3), `MediaLimits`.
  - Name, type, size, hash, and created time are settled once the row is made: a save that changes one is refused. A bulk
    update is not.
  - Eleven checks. An original is kept exactly while Accepted or Ready; dimensions exactly while Ready; a closed list of
    types and statuses; a file name is never a path.
  - Migration `MediaAssets` (`20261201120442`) adds one table. Its rollback refuses while any photo exists (`THROW 51029`,
    under `TABLOCKX, HOLDLOCK`).
- **What differs from the plan.**
  - The original's name is exactly `{siteId}/{assetId}`, not any name under the site's folder (from review): no two photos
    share one, and a refused photo's file is still found. The check is an equality, so no name shape is left to get wrong.
  - `Accept`, `MakeReady`, and `Reject` are the only moves of status, pointer, and dimensions (from review): each checks the
    step before it, and a refusal is final.
  - The hash is `varbinary(32)` with a length check, not `binary(32)`, which pads a short or missing value with zeros.
  - `AddMedia()` exists and registers nothing: a boundary test requires every module's registration. No host calls it. No
    repository yet (add-site-entity step 5): PP6.1a brings the first reader.
  - Comments in Posts, one in the admin app, and `content.md` that named PP6.1 now name PP6.1a or PP6.1b. No behavior moved.
- **Found while testing.** SQL Server read `[^a-z0-9/-]` as a range from `/`, so valid names were refused; the equality check
  removed that pattern.
- **From review** (`site-isolation-auditor`, `architecture-reviewer` as Template K, `test-gap-analyzer`; no blockers): the two
  changes above; the missing cases test-gap found (a missing value per column, the migrated key, every type kept, the
  migration's checks held to the model's, one-character words, a full-width slash, what a refusal keeps); and the hand-offs
  below. The reviewers read the version before these fixes and were not run again.
- **Recorded, not changed.** Photo ids in a post stay unchecked until PP6.1a. The app's picker has no photos, so only a
  direct API call can name one.
- **Hand-offs** (each written into its prompt): PP6.1a, PP6.1b, PP6.2, PP6.3, PP6.5, PP6.6, PP6.7, PP6.8, PP7.11, PP19.11a.
- **Tests.** `Media/MediaAssetModelTests`, `Persistence/MediaAssetSchemaTests`, `TwoSite/MediaAssetsTwoSiteTests` (the floor;
  the same id and file on two sites; B never pointing at A's file by insert, save, or bulk update). `IdentityModelTests`,
  `MigrationServiceRegistrationTests` (twenty-fourth migration), and `SiteOwnershipModelTests` list the asset. Mutation: eight
  changes to the migration, the configuration, and the entity, each caught (16 failures).
- **Not verified or left.** The owner's `aspire run` was up throughout and was not restarted, and the local database was not
  looked at. If its migration job ran while the migration was being revised, a fresh local database gets the reviewed form.
  The skill's malicious-file and URL-fetch tests have nothing to test yet (PP6.2, PP18.8).
- **Verification.** `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  `dotnet test`: 5,983 of 5,983. No pending model changes. `dotnet format --verify-no-changes` on the changed files, and
  ESLint and Prettier on the one changed TypeScript file: clean.

### PP6.1a The photos a post names are its site's own - done

```text
SCOPE: Check every photo a post's body names as the site's own, through a Media contract, where a save, a restore, a
publish, and a scheduled publish are made.
CONSTRAINT: POST-002, MED-001, ARCH-015; content.md; Template D.
RESTRICTION: Unknown, another site's, and unusable photos are one answer, at the photo's own JSON path. No foreign key from
Posts to Media. No site parameter on the contract: the entered site is the only one asked about.
BEHAVIOR: Plan, wait for approval, implement with two-site tests.
```

*Split from PP6.1 (owner-approved, 2026-12-01):* one seam per prompt. It takes these hand-offs from PP6.1:

- *PP5.6, PP5.8:* a photo a body names is checked where the save is made, as a recipe card is; `BlockReferences.Media` finds
  them.
- *PP5.12:* a restore is a save, so it checks them too.
- *PP5.14:* published revisions freeze the photo ids their body names, unchecked. Check them where a publish is made, beside
  the recipe-card backstop, under the post's lock.
- *PP6.1:* the first reader of `MediaAssets` brings the repository, `AddMedia`'s registrations, the `["Posts"]` edge to Media
  in `ModuleBoundaryTests`, and `AssertReadPathIsolatedAsync<MediaAsset>`. Decide whether "may be named" means any of the
  site's rows or `Ready` ones only, and what a draft already holding an unchecked id is told. Two-site: B saves, restores,
  publishes, and schedules with A's real id and hears exactly what a random id hears; the same id on both sites reaches each
  site's own.

*PP6.1a delivery note (2026-12-01):* the plan was approved with its five recommendations: only `Ready` photos may be named; a
save judges the photos it adds; a publish refuses through readiness; photo rows are not locked; and the check is per site, not
per member.

- **Shipped.** No route, table, or migration.
  - Media's first reader: `IMediaReferences.FindUsableAsync` (ids in, ids out, the entered site's `Ready` photos), its facade,
    data layer, and repository, and `AddMediaReferences()` for ApiService (through `AddMedia`) and the Worker. The ids are one
    parameter however many there are. `["Posts"]` gains Media in `ModuleBoundaryTests`.
  - `PostPhotos` (facade-level, beside `PostRecipeCards`) and `BlockReferences.UnknownPhotos`. A save and a restore answer a
    400 at `doc.content[i].attrs.mediaId` or `.images[g].mediaId`, one sentence for unknown, another site's, staged, accepted,
    and refused, at most 50 told and every photo judged.
  - `PostReadinessCode.PhotoUnavailable` (`photo-unavailable`), blocking, at the end. Publish, approve, schedule, submit, and a
    schedule's time come refuse with `post-not-ready` (or miss), before a recipe is frozen; a publish asks again under the
    post's lock, of the body as it then stands.
- **What differs from the hand-offs.** A publish's refusal is readiness's, not a 400 beside the recipe-card backstop, so the
  publish panel names the block. A photo the working copy already names is passed over by a save and a restore.
- **From review** (`site-isolation-auditor`, `architecture-reviewer`, `api-contract-checker`, `test-gap-analyzer`; no hole in
  the code):
  - A stale save hears `post-changed` before its photos are judged: which photos it adds depends on the row it has not seen.
  - Readiness lists every unusable photo in reader order; only a save's field errors are capped, after the filter.
  - The stored body is read again only when the new one names a photo.
  - The editor says in plain words that a version's photo is why it can't be put back (`post-editor.ts`), found by the
    contract check; and the admin client's code list has the new code.
  - Descriptions: the photo places, that a refusal is replayed for its key, and that undoing a restore fails when the kept
    version shows a photo the blog can no longer use.
  - Tests: the cap, the lock (the second look is inside the publish's transaction), a body saved meanwhile, an unchanged
    republish and an approval under the lock, the Worker's own delivery, kept beside added, published versions, stale reads,
    and positive controls. The reviewers read the version before these fixes and were not run again.
- **Recorded, not changed.**
  - A restore that takes a refused photo out cannot be undone from history, which follows from the approved rule.
  - A key replays a 400 for 24 hours, so a photo that becomes ready needs a new key; the admin's autosave already sends one.
  - A live post with a refused photo answers `post-not-ready` rather than `changed: false`, as with an archived recipe.
  - Revisions published before this prompt hold unchecked ids and are never rewritten (PP7.11).
- **Hand-offs** (each written into its prompt): PP6.1b, PP6.3, PP6.6, PP6.7 (no Media to Posts edge), PP7.11.
- **Tests.** `Media/MediaReferencesTests`, `Posts/BlockReferencesTests`, `Posts/PostPhotosFacadeTests`,
  `TwoSite/PostPhotosTwoSiteTests` (the floor; A's real id and a random id indistinguishable on create, update, restore,
  publish, schedule, submit, and approve, and on readiness and a due schedule; twins both ways; a member of both sites), and
  `PostScheduleWorkerTests`. Mutation: seventeen changes, one at a time, all caught; one survived first (`EF.Parameter`
  removed, because EF Core falls back by itself), and is now pinned by the query's text.
- **Not verified or left.** The owner's `aspire run` was up throughout and was not restarted, and the new words in the editor
  were not looked at in a browser. `add-media-feature`'s malicious-file and URL-fetch tests have nothing to test yet.
- **Verification.** `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  `dotnet test`: 6,053 of 6,053. No pending model changes. `dotnet format --verify-no-changes` on the changed files: clean.
  Admin app: 955 of 955 tests; ESLint and Prettier (line endings aside) clean.

### PP6.1b Featured and pinnable images - done

```text
SCOPE: Add a post's featured and pinnable images: its columns, its save, its published snapshot (a new published format),
and the readiness check.
CONSTRAINT: POST-004, POST-006, MED-003; content.md; Template D.
RESTRICTION: Checked as PP6.1a checks a body's photos. Golden snapshot bytes of formats 1 and 2 never move.
BEHAVIOR: Plan, wait for approval, migrate, implement with two-site tests.
```

*Split from PP6.1 (owner-approved, 2026-12-01).* It takes these hand-offs from PP6.1:

- *PP5.14, PP5.4:* the featured and pinnable images join the published snapshot under a new published format, keeping every
  earlier format's arm.
- *PP5.13:* the readiness check reports `featured-image-missing` (and the recipe's `image-missing`, which the post's image
  supplies), a new code added to the end of `PostReadinessCode`.
- *PP5.15:* decide whether a new featured image is a material change (`PostPublishing.IsMaterial`).
- *PP6.1:* the columns hold ids with no foreign key; `Post`'s own comment says so now.
- *PP6.1a:* `PostPhotos.UnknownAsync` passes over a photo the body already names, so decide whether the two columns count as
  naming it (and the body for them). `PostReadinessInput.UsablePhotos` and `photo-unavailable` cover the body alone: add the
  two fields' own paths. A new code goes after `PhotoUnavailable`.

*PP6.1b delivery note (2026-12-02):* the plan was approved with its seven recommendations: each image is `{ mediaId, alt }`;
neither is a draft revision's words; `featured-image-missing` is a warning; a photo the post already names anywhere is passed
over by a save; a new image is not material; format 3 with format 2 read as no images and a cross-format repeat; and a guarded
rollback.

- **Shipped.**
  - `Posts` gains `FeaturedImageId`/`FeaturedImageAlt` and `PinnableImageId`/`PinnableImageAlt` (`MediaAssetId`,
    `nvarchar(500)`, together or neither, no empty id, no foreign key, no index). Migration `PostImages`; its rollback refuses
    while a post holds an image (51030) or a published revision is in format 3 (51031).
  - Contracts: `PostContent` and `PostDetail` gain `featuredImage` and `pinnableImage` (`PostImageInput`, `PostImage`); a save
    that leaves one out clears it. Validation: an id that is none or all zero is `UnknownPhoto`, the words are held to a body
    photo's (`AltBroken`, `AltTooLong`).
  - `PostImages` (Business): the two images, which photos a post names (images first, then the body, each once), and where an
    unusable one is told (`featuredImage.mediaId`, `pinnableImage.mediaId`, then the body), capped after the filter.
    `BlockReferences.UnknownPhotos` gave way to it. `PostPhotos` judges images and body together and passes over a photo the
    post names anywhere.
  - The save's no-op compares the images; a save of an image alone moves the version and keeps no revision. A restore leaves
    both and counts them as named.
  - Readiness: `featured-image-missing` (warning, last code, at `featuredImage`; a second message when the post has a card);
    `photo-unavailable` at either image; `image-alt-missing` at `featuredImage.alt`; `placeholder-left` in both images' words.
  - Publishing: format 3 freezes both images; `ReadPublished` reads format 2 as neither; a publish compares a format-2 latest
    in today's format, so an unchanged republish is still a repeat; `IsMaterial` ignores images.
  - Admin app (beyond the plan's server seam, because without it every autosave would clear the images): the client's types
    and reader, the code, the form carrying both images as read, a kept draft without them taking the post's, and a refusal
    at an image listed apart until the images have a box. No new screen.
- **What differs from the hand-offs.** The recipe's `image-missing` is not a second item: the featured-image item's message
  says it once. The pinnable image has no missing item and its words no alt warning.
- **From review** (`site-isolation-auditor`, `architecture-reviewer`, `api-contract-checker`, `test-gap-analyzer`; no isolation
  hole):
  - The rollback also refuses while a format-3 revision exists (51031), since the build before cannot read one.
  - The decision-log row, which was missing.
  - In the admin app, a refusal at an image was filed in a slot no box shows, and a draft kept before this change would have
    cleared the post's images on its first save; both fixed and tested.
  - Descriptions: a publish's `changed: false` names images; an all-zero id; the readiness paths at the images. Contract tests
    pin them, and that both images are always written, nullable.
  - Tests: both images on every two-site route, approval and a due schedule included; a post already naming A's photo as an
    image; twins through readiness and publish; an image-only save landing before the lock (`post-changed`, draft and live);
    approvals; a schedule refused under the lock; a format-2 post taken down and published again; a restore past a refused
    image; the save's retry, empty words, and a swap; `IsMaterial` rows. The reviewers read the version before these fixes and
    were not run again.
- **Recorded, not changed.**
  - A client that does not know the two fields clears them; admin v1 allows it pre-release, and PP18 decides the publishing
    API's rule. An idempotent answer stored before the deploy lacks them, and the admin app reads it as malformed.
  - Compare shows no difference between two published revisions that differ only in an image, as with filing.
  - No test of a failed commit for an image-only save (Template D's rollback case); the save's commit path is unchanged.
  - The Worker's own delivery of a due schedule with an image is covered through `PublishDueAsync`, not through the outbox.
- **Hand-offs** (each written into its prompt): PP6.5, PP6.6, PP6.7, PP6.9, PP7.6, PP7.10, PP7.11, PP8.7, PP18.4.
- **Tests.** `Posts/PostImagesTests`, `Posts/PostImagesFacadeTests`, `Persistence/PostImagesSchemaTests`, the PP6.1b section of
  `TwoSite/PostPhotosTwoSiteTests`, and additions to `PostReadinessCheckTests`, `PostPublishingTests` (format-3 golden;
  format 2's bytes and hash unchanged), `PostContractTests`, `PostRedirectsTests`, the model and migration tests, and the
  readiness tests whose posts now hear `featured-image-missing`. Admin: `posts-client`, `post-form`, `post-autosave`, and
  `post-editor` specs. Mutation: seventeen changes, one at a time, all caught (one rewritten first, because `if (false)` does
  not compile under warnings as errors).
- **Not verified or left.** The owner's `aspire run` was up throughout and was not restarted, and the migration was not seen
  applied to the local database. Nothing was looked at in a browser.
- **Verification.** `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  `dotnet test`: 6,128 of 6,128. No pending model changes. `dotnet format --verify-no-changes` on the changed files: clean.
  Admin app: 965 of 965 tests; ESLint and Prettier (line endings aside) clean on the changed files.

### PP6.2 Upload to staging - done

```text
SCOPE: Add direct upload to a private staging container through the BFF with type sniffing and size limits.
CONSTRAINT: MED-001; add-media-feature.
RESTRICTION: Originals are never publicly reachable.
BEHAVIOR: Plan, wait for approval, implement with malicious-file tests.
```

*Hand-off from PP6.1:* the facade mints the id and makes the row `Staged`, with the sniffed type, the size, and the SHA-256,
which never change afterwards. Staging has no column: its blob name follows from the entered site and the id, never from the
file's name or the request. Any upload address is for one exact blob. `storage.tf` has no staging container. A path in the
name a browser sends, a control character, and text that is not well-formed UTF-16 are the validator's, so no 547 is reachable
from a request. Deduplication, if any, never looks past the site. Decide whether a row keeps who uploaded it (it does not
today): an Author limited to their own photos needs it (SITE-010, PP6.6). Two-site: B cannot complete, overwrite, or read A's
staged upload.

*PP6.2 delivery note (2026-12-02):* the plan was approved with its ten recommendations: the body is the photo's raw bytes and
the name a `fileName` query parameter; 20 MiB; 415 `photo-type-unsupported`; the uploader recorded; not idempotent; no
deduplication; a 7-day staging lifecycle; its own allowance; any member, no confirmed address, not audited; no UI.

- **Shipped.**
  - `POST /api/v1/sites/{siteSlug}/media?fileName=…` (`MediaController`, `SiteAuthor`, `media-upload`). Every step runs in
    a fixed order. The name is checked, then the declared size, both before a byte is read. The type comes from the first
    128 bytes (`MediaSniffer`) before anything is written. The bytes stream once through `MeteredUpload`, which counts them,
    hashes them, and stops one byte past the limit. They go to `media-staging/{siteId}/{assetId}` (`If-None-Match: *`,
    `application/octet-stream`, `attachment`). Only then is the `Staged` row saved. The answer is
    `{ id, fileName, type, sizeBytes, status, createdAt }`, never a hash or a place.
  - Media: `IMediaUploadFacade`, `MediaUploadDataLayer` (it reads the entered site itself), `MediaUnitOfWork`,
    `IMediaStaging` with `AzureBlobMediaStaging` (the only file that names the blob SDK, checked by a scan) and
    `MediaStorageUnavailableException`, `MediaFileNames`, the validator, `MediaErrors`, `MediaStorage`, and
    `MediaLimits.MaxUploadBytes`.
  - `MediaAssets.CreatedByAccountId` and migration `MediaUploader` (the twenty-sixth); its rollback refuses while any
    photo records an uploader (51032).
  - Edge: `RequestLimits` takes a route's own ceiling from its endpoint (`[RequestSizeLimit]`) or from a method-and-path
    `RequestBodyAllowance`, and never none. The gateway names the upload in `GatewayRoutes.PhotoUpload`. The ceiling is
    `PhotoUploadBodyBytes` (21 MiB).
  - Two new error kinds, `TooLarge` (413) and `UnsupportedContent` (415), on both hosts. `MediaType.WebP` is `webp` on the
    wire.
  - AppHost: the `media-staging` container and ApiService's `blobs` reference. Terraform: the container, the
    `expire-staged-uploads` rule, and per-container roles.
- **What differs from the plan.**
  - The route's ceiling is a mebibyte above the module's limit, not one byte. The server reads a little ahead of what it
    hands on, so with one byte its own 413 answered first.
  - A declared size over the limit is the module's `photo-too-large`, so `request-too-large` means only the route's
    ceiling.
  - The 201 has no `Location` (`[CreatedWithoutLocation]`) until PP6.6's read route.
  - A Terraform change beyond the plan: roles are now per container. The public site reads `pagedata` alone, ApiService
    writes `media-staging` alone, and the Worker keeps the account.
- **Found while testing.** MVC's form value providers read the whole body of a request labelled `multipart/form-data`
  before the action ran. `[DisableFormBinding]` removes them for the route. xUnit writes theory data out as text, so a lone
  surrogate in it arrived as U+FFFD; those cases are a `[Fact]`.
- **From review** (`site-isolation-auditor`, `api-contract-checker`, `integration-reviewer`, `architecture-reviewer`,
  `test-gap-analyzer`; no blockers, no isolation hole):
  - The store's own failures, timeouts included, are a 503 `photo-storage-unavailable` with `Retry-After`, never a
    provider exception.
  - The SDK's retries are set: 3, with 30-second tries. There is no breaker, since a body cannot be replayed.
  - At most 2 uploads stream at once per account. A 429 with no window says `Retry-After: 5`.
  - A retried commit that landed recognises its own file by a mark in the file's metadata.
  - A failed save removes the file only once the row is known absent, and a cleanup that fails never hides the save's
    own failure. Once the file is whole, the save is not cancelled with the request.
  - The staging data layer reads the site; no caller passes one.
  - `fileName` is required in the document.
  - YARP logs at `Warning`, so file names in the query are not logged.
  - The upload's path moved from ServiceDefaults to the Gateway.
  - The rules and specs (`gateway.md`, `aspire.md`, `media.md`, the gateway and API contract specs) and the decision log
    were brought into step.
  - New tests: outsiders refused on every upload shape; an asset id smuggled in the request; content types; an ignored
    Idempotency-Key; hostile names end to end; concurrency; a body arriving a byte at a time; a cancelled upload; a cut-off
    upload and a store that cannot be reached, against Azurite; staging stopping short; every kept name kept by the table;
    more polyglots and the signatures' edges; every error kind's status; health without storage; and the raised ceiling
    on real Kestrel.
- **Recorded, not changed.**
  - In Azure, a removed staged file stays recoverable through account versioning and soft delete; this is handed to
    PP6.3.
  - Uncommitted blocks of a failed upload are invisible, and the service drops them after 7 days.
  - There is no global cap on uploads at once; this is handed to PP6.8.
  - The gateway's own path for a chunked body far over the ceiling was not exercised through YARP: the gateway tests'
    forwarder never reads the body.
  - A 201 without `Location` names the request's own address under RFC 9110, until PP6.6.
- **Hand-offs** (each written into its prompt): PP6.3, PP6.6, PP6.8, PP19.11a.
- **Tests.**
  - New: `Media/MediaSnifferTests`, `MediaUploadRequestValidatorTests`, `MeteredUploadTests`, `MediaUploadFacadeTests`,
    `AzureBlobMediaStagingTests` (Azurite), `MediaStorageWiringTests`; `TwoSite/MediaUploadTwoSiteTests` (the API into
    Azurite); `Api/PhotoUploadLimitTests`, `MediaApiContractTests`, `ErrorKindStatusTests`;
    `Gateway/PhotoUploadGatewayTests`.
  - The rollback test was added to `Persistence/MediaAssetSchemaTests`.
  - Model, migration, boundary, and OpenAPI inventories were updated.
  - Fakes: `InMemoryMediaStaging`, `ScriptedBody`.
- **Not verified or left.**
  - The owner's `aspire run` was up throughout and was not restarted. Its migration job may already have applied
    `MediaUploader` to the local database, and its Azurite gets the container on its next start.
  - Terraform was not validated (`terraform` is not installed here): run `terraform init -backend=false && terraform
    validate` in `docs/infrastructure/terraform/pantrypress` before applying.
  - Nothing was uploaded through a browser; there is no UI until PP6.9.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - `dotnet test`: 6,312 of 6,312.
  - No pending model changes.
  - `dotnet format --verify-no-changes` on the 52 changed C# files: clean, but for the line endings of an untouched
    comment block in `AppHost.cs`.

### PP6.3 Malware scanning gate - done

```text
SCOPE: Scan staged files (Defender for Storage malware scanning or an approved alternative) and accept only
clean files.
CONSTRAINT: MED-001, PSEC-006; Template F.
RESTRICTION: Fail closed. Fake scanner in default CI.
BEHAVIOR: Verify the current service contract, plan, wait for approval, implement.
```

*Hand-off from PP6.1:* `Accept`, `MakeReady`, and `Reject` are the only moves. Compare the bytes kept with the row's
`ContentHash` and `SizeBytes`, which were settled before the scan. `Reject` clears the pointer, so the save that refuses a
photo stages a `SiteScope.Current` outbox message to remove its file, found by `MediaAsset.OriginalBlobName`. A scan result
names only a blob: the site comes from our own message or a verified sender, and the blob must be the one the row's ids give.
`Reject` is allowed from `Ready` (a late detection): decide what a photo already published then shows.

*Hand-off from PP6.2:* a staged file is `media-staging/{siteId}/{assetId}` (`MediaAsset.OriginalBlobName`), written once with `If-None-Match: *`, `application/octet-stream`, `attachment`, and read by nothing yet: `IMediaStaging` writes and removes only, so the scan adds its read (and the move to `media-originals`) to that gateway, through `MediaUploadDataLayer`. The Worker has no blob client or `blobs` reference yet (`AddMediaReferences` needs none); the scan's host brings both, and its Terraform role already exists. Anything left in staging is removed after `MediaStorage.StagingRetentionDays` (7) by the storage lifecycle rule, so a `Staged` row whose file is gone is refused, never waited on. An upload's row is saved only after its file is whole, so a `Staged` row always had a file; a crash between the two leaves a file no row names, which the same rule removes. No outbox message is staged by an upload yet: decide whether the scan is started by one (staged with the row's save) or by Defender's own event. From review: the account
keeps versions and soft-deleted blobs (`storage.tf`), so a removed staged file - one refused as malware included - stays
recoverable to the operator for up to the version and soft-delete windows; decide whether staging moves to containers or
an account without them. Uncommitted blocks of an upload that failed partway are invisible to listing and are dropped by
the service after 7 days. The staging gateway takes the site only from `MediaUploadDataLayer`, which reads the entered site;
the scan's handler enters the site from its message and calls through the same data layer, never naming a site itself. The
Worker keeps account-wide Contributor for this; narrow it to the containers it works in when its work is known.

*Hand-off from PP6.1a:* a post that names a photo refused since is still saved, and can't be published, scheduled, or submitted
until the photo is out (`photo-unavailable`). A publish reads the photo's row under the post's lock without locking it, so a
refusal may land between that read and the publish's commit; only showing `Ready` photos (PP7.11) catches it. Whatever locks
both takes the post first, then the photo.

*PP6.3 delivery note (2026-12-03):* the service contract was verified first (Defender for Storage on-upload malware scanning,
December 2026: scans on blob commit, results in blob index tags or an Event Grid topic, tags not tamper-resistant, filters GA
since `2025-06-01`, `2026-09-01` the latest GA settings API). The plan was approved with its eight recommendations: Defender
for Storage; the result read from tags, believed because no PantryPress identity or code can write one; every result but clean
refuses for good; only malware audited; one storage account; the Terraform through `azapi` with every other container
excluded; originals never rescanned; a Development-only stand-in that refuses the EICAR test string.

- **Shipped.** No route, table, column, migration, or module edge.
  - The upload's save stages `media.scan-due { assetId }` (`SiteScope.Current`, held 15 seconds) with the row, once.
  - The Worker's `MediaScanDueHandler` asks `MediaScanFacade` on the delivery's site. The result comes through
    `IMediaScanVerdicts` for that site's file alone: `DefenderMediaScanVerdicts` reads the `Malware Scanning scan result` tag
    between two reads of the file's ETag. On `No threats found`, exactly, the scanned version is read `If-Match` its ETag,
    streamed through `MeteredUpload` into `media-originals/{siteId}/{assetId}` (`IMediaOriginals`, `If-None-Match: *`,
    `application/octet-stream`, `attachment`), and `Accepted` under the row's lock only when the size and SHA-256 are the
    row's; the staged copy is then tidied. Everything else is `Rejected` in a commit that stages `media.file-removal` and, for
    malware, `media.malware-found` (`MediaAudit`). No result an hour after upload, or at the outbox's last attempt, is a
    refusal too (`MediaScanning`, `MediaScanRules`).
  - The Worker gains `blobs` (`Aspire.Azure.Storage.Blobs`, 3 retries, 30-second tries, no readiness check) and
    `AddMediaScanning`; the AppHost declares `media-originals`. Locally `DevelopmentMediaScanVerdicts` stands in, in Development
    and against the emulator's account only.
  - Terraform: `azapi_resource` `Microsoft.Security/defenderForStorageSettings@2026-09-01` (on-upload scanning, 1,000 GB cap,
    tags, no automated response, every container but `media-staging` excluded); a `tags/read`-only custom role for the Worker
    on `media-staging`; the Worker's account-wide Contributor narrowed to four containers; the account ignores changes to the
    resource access rules Defender adds.
- **What differs from the hand-offs.** The scan reads and copies through a data layer of its own (`MediaScanDataLayer`) and an
  originals gateway of its own (`IMediaOriginals`), not through `MediaUploadDataLayer`; `IMediaStaging` gained the read. The
  handlers take the facade class, not a contract interface: nothing outside Media, and no route, reaches it.
- **From review** (`integration-reviewer`, `site-isolation-auditor`, `architecture-reviewer`, `test-gap-analyzer`; no blocker in
  the code, no isolation hole, no path where the gate fails open):
  - A decision reads its row under `UPDLOCK, ROWLOCK`, so two deliveries of one look take turns; a delivery that finds the photo
    accepted by the other answers `Accepted`.
  - A refused photo's leftover original is removed when its look comes again; an original already kept is judged before
    staging is read again; the copy's outcome has an explicit accept and a refusing default.
  - The SDK's `AggregateException` after its retries, and failures partway through a read (`BlobReadStream`), leave every Media
    gateway as `MediaStorageUnavailableException`. PP6.2's upload had the same gap - a store refusing connections answered 500,
    not 503 `photo-storage-unavailable` - and is fixed with it.
  - Only Defender's exact words are clean; the stand-in's second guard; the EICAR halves are read-only fields, which the compiler
    does not fold into one literal; the Worker's tries went from 60 to 30 seconds.
  - Tests: replay after a decision; a refusal and an acceptance each finding the other made meanwhile; two deliveries at once;
    the same size with another hash; a file larger than any photo; a clean result with the file gone; a tidy that fails; a
    removal for an accepted photo; no site; the real store end to end with Defender's tag; every gateway call against a store
    that cannot be reached, with and without retries; the read-path floor for the locked read; twins' removal and audit on
    their own site; the Program's scanner choice; more tag-write and Terraform pins. The reviewers read the version before
    these fixes and were not run again.
- **Recorded, not changed.**
  - A photo with no result yet is a retried failure in the outbox's logs and metrics (`MediaScanPendingException`), usually
    once or twice an upload. A "not yet" outcome is the outbox's own change (`Managers/`), for a prompt of its own.
  - No circuit breaker in front of the blob SDK: a store that is away holds an outbox batch for up to two minutes a call. A
    403 (the tag role missing) is a store failure like any other, so a misconfigured deploy poisons every scan quietly.
  - A store that never answers, or a Worker that dies on the last attempt, poisons the look with the photo left `Staged`:
    never accepted, but nothing tells the blogger (PP6.9) and no operator re-queues it yet (PP19).
  - Defender's ETag check before and after the tags is not exercised by a test (it cannot be raced against Azurite); the
    `If-Match` read and the hash comparison stand behind it.
  - Photos already `Staged` before this deploy have no scan message and stay `Staged`.
  - A refused file stays recoverable to the operator for the soft-delete window (approved).
- **Hand-offs** (each written into its prompt): PP6.4, PP6.6, PP6.9, PP6.10.
- **Tests.** New: `Media/MediaScanWorkerTests` (the Worker's composition and outbox processor, in memory), `Media/AzureBlobMediaScanTests`
  (Azurite), `Media/MediaScanRulesTests`, `TwoSite/MediaScanTwoSiteTests`; fakes `InMemoryMediaOriginals`, `ScriptedScanVerdicts`.
  Changed: `MediaUploadFacadeTests` (the scan message), `MediaStorageWiringTests` (the SDK's files, the Worker's package and
  reference, both containers, no tag write in code or Terraform, the Defender settings, the tag role, the Program's scanner
  choice), `InMemoryMediaStaging`.
- **Not verified or left.**
  - The owner's `aspire run` was up throughout and was not restarted; the Worker gets `blobs` and the stand-in on its next start.
  - Terraform was not validated (`terraform` is not installed here). Before applying: `terraform init -upgrade` (the lock file
    has no `azapi` yet), `terraform providers lock -platform=linux_amd64 -platform=windows_amd64`, and `terraform validate`.
  - The tag key `Malware Scanning scan result` is Microsoft's documented name; confirm it on the dev account's first scanned
    upload before relying on it. Register the `Microsoft.Security` and `Microsoft.EventGrid` resource providers on the
    subscription if they are not.
  - Nothing was uploaded through a browser; there is no UI until PP6.9.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - `dotnet test`: 6,403 of 6,403 (6,379 before the review's fixes).
  - Mutation: seven changes, one at a time, all caught - the refusal's guard, a size-only comparison, the copy without
    `If-Match`, the decision without its lock, the stand-in without its guard, a lenient clean match, and an aggregate of the
    provider's failures left unmapped (rewritten once, because the first form did not compile).
  - No entity or column changed, so no model change. `dotnet format --verify-no-changes` on the changed C# files: clean, but for
    the line endings of the untouched comment block in `AppHost.cs` PP6.2 recorded.

### PP6.4 Normalization and HEIC conversion - done

```text
SCOPE: Normalize accepted images (orientation, color profile, HEIC to JPEG) and strip EXIF location data.
CONSTRAINT: MED-001, MED-002; Template G.
BEHAVIOR: Verify the image library's current support, plan, wait for approval, implement.
```

*Hand-off from PP6.3:* an accepted photo's original is `media-originals/{siteId}/{assetId}` (`MediaAsset.OriginalBlobName`), the bytes exactly as uploaded, read through `IMediaOriginals.OpenAsync` (a `BlobReadStream`, whose failures are `MediaStorageUnavailableException`). Nothing starts this prompt's work yet: `MediaScanFacade`'s accept commits no message, so stage this prompt's own (`SiteScope.Current`) in that same attempt, under the row's lock, and say what becomes of photos accepted before it, which have none. Read the original only once the row is `Accepted`, and move it with `MakeReady` under `FindLockedAsync`, as the scan's decisions are. The Worker's blob roles already cover `media-originals` and `media-public` (storage.tf).

*PP6.4 delivery note (2026-12-03):* the library's support was verified first, by running it rather than from its notes: Magick.NET-Q8-AnyCPU 15.1.1 (ImageMagick 7.1.2-36; Apache-2.0, no license key, its bundled native libraries under their own permissive and LGPL licences, used unmodified) decodes a real HEIC on win-x64 and on the `aspnet:10.0` runtime image (Ubuntu 24.04). ImageSharp 4.x has no HEIC or AVIF and refuses to build without a paid Six Labors key; NetVips.Native's binaries leave out the HEVC decoder; SkiaSharp has no HEIC on Linux. The plan was approved with its three recommendations: a private normalized copy, 50 megapixels, transparency kept as PNG.

- **Shipped.** No route, table, column, migration, or module edge.
  - The scan's acceptance stages `media.normalize-due { assetId }` (`SiteScope.Current`) in its own commit, under the row's lock.
  - The Worker's `MediaNormalizeDueHandler` asks `MediaNormalizeFacade` on the delivery's site. Only an `Accepted` photo is read: a copy already kept is measured from its header (`NormalizedHeader`), or the original is read through `IPhotoNormalizer` (`MagickPhotoNormalizer`) as the type sniffed at upload - header against `MediaLimits.MaxPhotoPixels` (50,000,000) and `MaxPhotoSide` (20,000) first, then the first frame, turned upright once, into sRGB through its own profile, every piece of metadata stripped - and kept once in `media-normalized/{siteId}/{assetId}` (`IMediaNormalized`), a JPEG (quality 92, 4:4:4) or, with any see-through pixel, a PNG with no ancillary chunk. `MakeReady` saves the seen size under `FindLockedAsync`. Unreadable, too large, or an original gone is `Rejected` with `media.file-removal` in the same commit, which now removes the copy too; not audited.
  - `AddMediaNormalizing` (the Worker alone) loads ImageMagick's security policy as it registers - read JPEG, PNG, WebP, HEIC; write JPEG, PNG; no delegates, `@` paths, or memory maps; an empty delegate map - and proves it holds (an SVG is refused) and that all four types read, or the Worker does not start.
  - `WriteOnceBlobContainer` now holds the write-once blob logic for the originals and the copies; `OriginalWrite` is `FileWrite`.
  - The AppHost declares `media-normalized`; Terraform adds it to the containers, with the Worker's Contributor on it, and Defender's exclusion takes it by its `for` expression.
- **What differs from the hand-offs.** Photos accepted before this deploy have no reading and stay `Accepted` - unusable, never refused - until uploaded again or an operator re-drive exists (PP19); outside a developer's machine none should exist, since PP6.3 shipped the same day. The Worker roles needed one more container, not only `media-originals` and `media-public`.
- **From review** (`architecture-reviewer`, `site-isolation-auditor`, `integration-reviewer`; no blocker, no isolation hole):
  - A slow scan delivery that found its photo accepted meanwhile removed the original whenever it was not exactly `Accepted`, so once reading made it `Ready` seconds later a live photo could lose its original. PP6.3's condition, made reachable here: now only a refused photo's (or a vanished row's) original goes, with a test.
  - The 1 GiB pixel budget exceeded dev's 0.5 GiB Worker: a 50-megapixel photo was OOM-killed in a 512 MiB container. Pixels past 16 megapixels now spill to a temporary file (`ResourceLimits.Area`; memory maps refused, since ImageMagick tries one before the disk), memory 256 MiB, disk 1 GiB, and the JPEG is written in one pass (optimized coding held every coefficient, about 300 MB). Measured on the runtime image in 512 MiB: 50 megapixels peaks at 141 MiB in 0.85 s; the 12-megapixel sideways HEIC at 124 MiB in 0.36 s.
  - The host's failures were refusing photos: memory, temporary file, or a reader missing from the build after the header passed now throw `PhotoReaderUnavailableException`, retried, and poison with the photo left `Accepted`.
  - A profile that does not fit the pixels is set aside, as browsers do; a policy refusal leaves as `InvalidOperationException`, never an ImageMagick type; the reader is waited for before the original is read; the refusal mapping moved to Business (`PhotoNormalizing.Refusal`); WebP writing waits for PP6.5; three more two-site checks (B's removal never takes A's copy, B's reading of A's refused photo removes nothing, the acceptance's message is the accepting site's).
  - Tried and removed: a per-read deadline through Magick.NET's progress event (it raises none for these operations) and ImageMagick's time limit (it never stops a read). The pixel cap and `jpeg:max-scan-number` (100) bound a read instead.
- **Recorded, not changed.**
  - A read cannot be interrupted once started, and a native crash in a decoder kills the Worker: the attempt is counted as delivery starts, so after `MaxAttempts` crashes the message is poisoned, but each one restarts the Worker. A reader in a separate process is not built.
  - A HEIF file may hold AV1, JPEG 2000, HTJ2K, H.264, or uncompressed items, which libheif decodes with plugins bundled in Magick.NET (aom, openjpeg, openjph, openh264, libde265) beyond the coder policy's reach.
  - Magick.NET's native libraries ship in every host that references Domain (ApiService, Site, MigrationService), though only the Worker loads them, pinned by `MediaStorageWiringTests`. A Worker-only assembly would keep them out.
  - The site's status is not re-checked before the facade (as PP6.3): a suspended or deleted site's photo is still read.
  - One photo is read at a time per Worker; others' deliveries wait behind it while the outbox's other slots go on. A 50-megapixel HEIC's own decoding buffers are libheif's, outside ImageMagick's limits, and were not measured.
  - A HEIC that states its colour only as nclx (HDR, BT.2020) is read as sRGB. The size of a kept copy is read from a streamed download aborted after 64 KiB.
  - Decoding HEVC may carry patent-licensing questions no software licence answers: the owner's.
- **Hand-offs** (each written into its prompt): PP6.5, PP6.6, PP6.7, PP6.8, PP6.9, and PP19's erasure.
- **Tests.** New: `Media/MagickPhotoNormalizerTests` (orientations 1, 3, 6, 8; EXIF, XMP, IPTC, and comment stripped; a profile applied, and one that does not fit set aside; CMYK and grey; transparency; an animated WebP; the HEIC; a polyglot; unreadable files, SVG and MVG under photo types; pixel bombs and exactly the cap; the policy for the process), `Media/PhotoNormalizingTests`, `Media/MediaNormalizeWorkerTests` (the Worker's composition and outbox processor; competing Workers, a dead Worker, a stopped one, retries, poison, the host's failures, replay, a kept and a damaged copy, the race with a refusal, the real store through Azurite), `TwoSite/MediaNormalizeTwoSiteTests`; fixtures `Media/TestPhotos` and `Media/Photos/` (a 10 KB HEIC made with libheif's `heif-enc`, a 230-byte animated WebP), fake `InMemoryMediaNormalized`. Changed: `MediaScanWorkerTests` (the message, the removal, the ready race), `MediaScanTwoSiteTests`, `MediaStorageWiringTests` (the container, the role, only the reader names ImageMagick, only Domain carries the package, only the Worker registers it).
- **Not verified or left.**
  - The owner's `aspire run` was up throughout and was not restarted; the Worker gets `media-normalized` and the reader on its next start.
  - Terraform was not validated (`terraform` is not installed here). Consider the Worker at 1 vCPU / 2 GiB in dev before PP6.5 adds encoding to the same process; nothing was resized.
  - No photo from a real phone was read: the HEIC is libheif's own, rotated as phones rotate. linux-arm64 was not tried.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - `dotnet test`: 6,489 of 6,489 (one earlier run had one unrelated failure, `SitesApiContractTests`' zone check throwing `ObjectDisposedException`, which passed on every run after).
  - Mutation: four changes, one at a time, all caught - the scan's removal condition put back, the strip removed, the header check removed, ready from any status.
  - The reader on the `aspnet:10.0` runtime image, in a 512 MiB container, as above.
  - `dotnet format --verify-no-changes` on the changed C# files: clean, but for the untouched comment block in `AppHost.cs` PP6.2 recorded.

### PP6.5 Public derivative specification and generation - done

```text
SCOPE: Generate public derivatives (AVIF and WebP at responsive widths, JPEG fallback, 1000×1500 pinnable image
respecting the focal point) into media-public/{siteId}/{assetHash}/{variant}.
CONSTRAINT: MED-002, RND-006; Template G.
RESTRICTION: Content-addressed names; idempotent.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Hand-off from PP6.1b:* the 1000×1500 pin is made from the post's pinnable image when it has one (`Posts.PinnableImageId`,
format 3's `pinnableImage`); decide whether a post with none gets one cropped from its featured image, or none.

*Hand-off from PP6.1:* a site may hold the same file twice with different focal points, and one row's focal point moves, so
`{assetHash}/{variant}` collides for any crop made from it: such a variant carries the focal point (whole thousandths) in its
name. Decide whether publishing the original's own SHA-256 in an address is wanted. Two-site: the same file on both sites, and
generating or removing B's leaves A's alone.

*Hand-off from PP6.4:* make every derivative from the normalized copy (`media-normalized/{siteId}/{assetId}`, `IMediaNormalized`), never the original: upright, sRGB, no metadata, a JPEG or - when the photo has transparency - a PNG; its first bytes say which (`NormalizedHeader`), and the row's `Width`/`Height` are its size. Only `MagickPhotoNormalizer` names ImageMagick, and its security policy writes JPEG and PNG alone: add `WEBP` and `AVIF` write rights there on purpose (and the `filter` domain if resizing needs it), with `MagickPhotoNormalizerTests`' refusals updated, never a second policy. Keep the memory lessons: pixels past 16 megapixels spill to a file (`ResourceLimits.Area`, memory maps refused), one image at a time per process, and no encoder setting that holds the whole photo (JPEG optimized coding or progressive scans); measure a 50-megapixel photo in a 512 MiB container on the runtime image, as PP6.4 did. A `Ready` photo already has its copy; one stuck `Accepted` (a poisoned reading) has none and gets no derivatives.


*PP6.5 delivery note (2026-12-03):* the library's writing was verified first, by running it rather than from its notes.
Magick.NET-Q8-AnyCPU 15.1.1 writes AVIF (valid `ftypavif`, RMSE 0.021 at quality 55 - past a JPEG at 80 for a quarter of the
bytes) and WebP, keeps alpha in both, and does so on `aspnet:10.0` on **both** linux-arm64 and linux-amd64, with
byte-identical output sizes across the two. `avif:speed` has to be set on purpose: 0 takes 40.7 s for one 1200x800 and no
fewer bytes, 9 is a seventh larger, 6 is both the library's default today and the knee. Resizing needs no `filter` policy
rights after all - that domain governs ImageMagick's process modules, not a resize filter - so one fewer loosening than the
hand-off allowed for. The plan was approved with its eight decisions.

- **Shipped.** No route, table, column, migration, or module edge.
  - `MediaDerivatives` (Media's Business, pure) is the specification: the ladder 320, 640, 960, 1280, 1920 in AVIF (q55,
    speed 6), WebP (q78) and JPEG (q80, 4:2:0, one pass), Lanczos, taking every rung below the photo's own width plus its own
    width capped at `MaxWidth`, with a rung within a twentieth of that top left out - so nothing is stretched and no photo is
    kept twice at all but the same size. Plus one pin, 1000x1500 JPEG alone, the largest 2:3 region holding the focal point in
    whole-number arithmetic, clamped to the edges, shrunk when larger and left at its own size when smaller.
  - A file's name is `media-public/{siteId}/{folder}/{variant}`, written once with its image type and
    `Cache-Control: public, max-age=31536000, immutable`. The folder is 160 bits of
    `SHA-256(siteId || assetId || contentHash || SpecVersion)` in lower-case base 32. `w960.avif` is a width; `pin-500-500.jpg`
    is the pin, carrying the focal point because that moves within one row.
  - `MakeReady`'s commit stages `media.derivatives-due { assetId }` (`SiteScope.Current`). The Worker's
    `MediaDerivativesDueHandler` asks `MediaDerivativesFacade` on the delivery's site, which plans from the row's size, focal
    point and hash, lists the folder once, and keeps only what is missing. It writes files and **never a row**, so it takes no
    lock and uses no unit of work.
  - `MagickPhotoNormalizer` now also answers `IPhotoDerivatives`, registered once as itself with both interfaces resolved from
    it (`AddPhotoLibrary`), so one process holds one photo at a time across both jobs. The security policy gains `write` for
    WEBP and AVIF and `read` for AVIF, on purpose; HEIC write stays unauthorized and unavailable, and SVG, MVG, Text, PS, GIF,
    `@` paths, delegates and memory maps stay refused. `AddMediaDerivatives` (the Worker alone) proves the policy holds and
    that this process can write all three shapes, or the Worker does not start.
  - `WriteOnceBlobContainer` now takes a blob name and its headers and can list a prefix, so all four containers share one
    implementation. A refusal's `media.file-removal` takes the photo's public folder too.
  - The AppHost declares `media-public`; the container and the Worker's Contributor role were already in the Terraform (PP6.3),
    whose comments are brought up to date.
- **What differs from the plan and the hand-offs.**
  - **The folder carries the photo's own id**, which the approved plan left out. Two reviewers found that from opposite ends.
    `architecture-reviewer` found silent data loss: two rows of one site holding the same file shared a folder (which
    `media.md` and PP6.2 allow, since nothing is deduplicated at upload), so refusing the second - for a reason that says
    nothing about the bytes, such as Defender's monthly cap or a scan that never answered - deleted the first's whole set of
    files while it stayed `Ready`, with nothing to rebuild them. `site-isolation-auditor` found the privacy claim was false:
    with the id out, every digest input is available to an outsider (the site id leads every blob name, `SpecVersion` is the
    constant 1, and the content hash is what anyone holding the file computes), so the address was exactly the oracle it
    claimed not to be, over a private library including photos never published. The one change fixes both. Weighed against the
    HMAC under a platform secret the auditor proposed: the id needs no Key Vault entry, no parameter, and nothing that can be
    lost or rotated into orphaning every file. The price, recorded: a site uploading one file twice keeps two sets of files.
    This answers PP6.1's hand-off differently from the way it expected - the folder is not shared - and more thoroughly.
  - A ready photo whose copy is gone or will not read is **not** refused, as PP6.4 refuses one whose original is gone. It is an
    `OutboxPermanentFailureException` with the photo left `Ready`, because readers may already be seeing it and a vanished copy
    is an operator's anomaly, not the photo's fault. That is also what licenses the lock-free, unit-of-work-free facade.
  - Reading the normalized copy needed a limit of its own, `MediaLimits.MaxNormalizedBytes` (64 MiB): the first version reused
    the 20 MiB upload cap, but a copy is not the original and is often larger - a detailed 50-megapixel JPEG copy measures
    43.5 MiB. A copy past the limit reports its size rather than being called unreadable.
  - A post with no pinnable image gets no pin shown (POST-004 makes it deliberate, and a 2:3 crop of a landscape featured image
    throws away two thirds of it). The file exists for every ready photo, so PP8 may decide otherwise without a change here.
  - A transparent photo's JPEG comes down onto white, through `BackgroundColor` plus `Alpha(Remove)`: `ColorAlpha` asks for the
    `XC` pseudo-reader, which the policy rightly refuses.
  - Photos made ready before this deploy have no files until the making is staged for them again (PP6.4's own note, one prompt on).
- **From review** (`architecture-reviewer`, `site-isolation-auditor`, `integration-reviewer`; no blocker, no isolation hole):
  - The folder change above, which both the architecture and isolation reviews reached independently.
  - `MaxNormalizedBytes` is read into one pre-sized buffer: a doubling `MemoryStream` held the old array, the new one and the
    answer at the limit - three times the file on the large-object heap before a pixel was decoded. The fix helps PP6.4's path
    identically.
  - The one-photo-at-a-time gate is now `static`, which is what the gateway, `IPhotoDerivatives` and `media.md` all promise:
    ImageMagick's resource limits are the process's own statics, and an instance field let a second instance hold two photos'
    pixels against one budget. The gateway is therefore no longer `IDisposable` at all, which also removes the
    three-registrations-dispose-it-three-times trap. Asserted structurally, because a timing test could only suggest it.
  - The start-up proof now **writes** a one-pixel PNG (built here byte by byte, since the policy refuses blank canvases) as
    each of the three shapes, rather than reading `SupportedFormats`: the policy's write rights are enforced at the write and
    not in that list, so a slip in either would have let the Worker start and then fail on every photo.
  - The top rung no longer resamples at 1:1, which every photo 1920 wide or narrower - most phone photos - was paying for in
    softening; a crop takes `CloneArea` of its own region instead of cloning the whole photo.
  - A copy whose size is not the one the photo is recorded at is refused rather than stretched to a plan that is not its own
    (`RenderAsync` now takes the expected size).
  - "Too many bytes" is told apart from "too many pixels" in the operator's log, because only the first is one an operator can
    act on; `Made` counts what the delivery actually wrote rather than what it planned; `MediaFileRemovalHandler`'s comment
    named only three files.
  - Tests the reviews asked for and got: one site, two rows, the same file, each keeping its own files and a refusal taking
    only its own; a copy of another size not stretched; the gate across both interfaces and two instances; the two-site
    assertion that `media.derivatives-due` carries the site it was staged under; and a pin on `SpecVersion` with every constant,
    the resize filter and the chroma that decide a file's bytes, so changing one has to move the version deliberately.
- **Recorded, not changed.**
  - A see-through photo past about **24 megapixels** of fine detail produces a lossless PNG copy over `MaxNormalizedBytes`
    (20 MP measures 55.4 MiB, 27 MP measures 74.8 MiB), so it gets no files and waits for an operator. Raising the limit would
    push the Worker's peak past what 512 MiB holds. The root cause is PP6.4's rule of writing a lossless PNG for any photo with
    a single see-through pixel, which is PP6.4's to revisit.
  - Who may build a public blob name is not pinned by a boundary test. `MediaDerivatives.Folder`, `Prefix` and `BlobName` take a
    bare `SiteId`, as `MediaAsset.OriginalBlobName` and PP6.3's and PP6.4's gateways already do; every caller today reads
    `siteContext.Required`. Pinning it would implicate those two prompts' gateways as well.
  - A removal computes the folder at **today's** `SpecVersion`, so files a photo holds under a previous version survive a
    refusal unreachable by name. No isolation consequence - they stay under their own site's prefix - and PP6.7's sweep is where
    they go. A `SpecVersion` bump before PP6.7 exists is therefore a conscious decision.
  - A photo refused between a delivery's render and its keeps can leave files with nothing to clean them, because that delivery
    reports success. Nothing moves a photo from `Ready` to `Rejected` today; PP6.6's delete and PP7.11 make it reachable.
  - `MagickPolicyErrorException` is kept as the `InnerException` of the `InvalidOperationException` a policy slip throws, as
    PP6.4 does. It is a bug path, `external.md`'s rule is about provider DTOs, and `OutboxRules.Describe` stores only the type
    name, so no provider text reaches a log or an operator row.
  - The site's status is not re-checked before the facade (as PP6.3 and PP6.4): a suspended or deleted site's photo is still
    sent. Derivatives are not counted against the quota (PP6.4 settled that for the normalized copy; PP6.8 settles it for these).
- **Hand-offs** (to be written into each prompt): PP6.6 (re-stage the making when a focal point moves; a reason column that
  covers a copy over the byte limit; order a delete's folder removal after the derivative message is settled), PP6.7 (sweep a
  bumped `SpecVersion`'s old folders, and list `media-public/{siteId}/` beside the other containers), PP6.8 (whether these files
  count against the quota), PP6.9 (a photo that is `Ready` but has no files), PP7/PP8 (the `srcset`, `sizes` and pin rendering,
  and what a photo with no files shows), and O-04.
- **Open item O-04 is now load-bearing.** These names identify the site by path, so serving them from the blob origin resolves no
  host and runs no `SiteStatusFilter`: any host could hotlink another site's images, and a suspended, offline or deleted site's
  images would keep serving for up to the year-long immutable TTL. The addresses are unguessable, which stops enumeration but not
  a copied URL. O-04 must answer the address shape, host resolution and status before `media-public` is served.
- **Verification.**
  - `dotnet build PantryPress.slnx`: 0 warnings, 0 errors. `dotnet format --verify-no-changes`: clean.
  - `dotnet test`: 6,586 of 6,588. The two failures are `MigrationWorkerTests`'
    `Stopping_mid_run_exits_with_failure_and_logs_a_cancellation_not_an_error` and
    `Transient_errors_are_retried_then_fail_when_retries_run_out`, both older than this prompt: confirmed by stashing every
    change here and running them on a clean tree, where they fail identically. Nothing in this prompt touches the migration
    service.
  - `ModuleBoundaryTests` caught what all three reviewers passed: the facade named `Media.Gateways`, because the rendering's
    answer types were put there. They moved to `Business/PhotoRendering.cs`, beside PP6.4's `PhotoNormalization`, which is the
    shape the module already used.
  - The library on `aspnet:10.0` in a 512 MiB container, on both architectures, as above.
  - In a 512 MiB container, each the whole sixteen-file plan: a 50-megapixel opaque copy (43.5 MiB, the largest a JPEG copy
    gets at the pixel cap) 7.9 s at 266 MiB on linux-arm64, and the same on linux-amd64 under emulation at 361 MiB; a
    20-megapixel see-through copy (55.4 MiB, the PNG path) 8.6 s at 369 MiB, the tightest at 72% of the container; a copy over
    the byte limit refused in 0.02 s at 194 MiB. All are well inside the outbox's five-minute lease. PP6.4's note about sizing
    the dev Worker above 512 MiB before this prompt added encoding stands, and 369 MiB is the number for it.
  - O-10 is closed: MED-002 and `media.md` now say "on upload, asynchronously, by the Worker", and nothing is generated at
    request time.

### PP6.6 Media endpoints - done

```text
SCOPE: Add list, read, update metadata, and delete endpoints for media.
CONSTRAINT: MED-003, MED-004; Template B.
RESTRICTION: Deleting an in-use asset is refused with the list of uses.
BEHAVIOR: Plan, wait for approval, implement with two-site tests.
```

*Hand-off from PP6.1a:* which photos a post may name is per site, not per member: an Author may name any of the site's. If
Authors are limited to their own here, decide whether naming follows. A delete takes the post's lock before the photo's (PP6.7).

*Hand-off from PP6.1b:* a post names a photo as its featured or pinnable image too, so "the list of uses" a refused delete
answers with names those places beside the body's. The image's words are the post's, not the photo's: editing the library's
alt text changes neither.

*Hand-off from PP6.1:* the list brings its own index, led by the site. `OriginalBlob` and `ContentHash` are never answered
with. The words are refused blank by the table (none, never empty), so the validator answers first. Decide what an Author may
change (SITE-010); see PP6.2. A delete stages the file's removal with the same save.

*Hand-off from PP6.2:* `MediaAssets.CreatedByAccountId` records who uploaded each photo (none for the few made before it, and for the publishing API's and imports'), so an Author may be limited to their own here. The photo's read route is this prompt's: once it exists, the upload's 201 gains `Location` and `MediaController.Upload` drops `[CreatedWithoutLocation]` (`api-contract-spec.md`). The answer's shape is `MediaUploaded` (`id`, `fileName`, `type`, `sizeBytes`, `status`, `createdAt`); keep a read's names the same.

*Hand-off from PP6.3:* `media.file-removal { assetId }` (`MediaFileRemovalHandler`) removes a photo's staged file and its original, but only while its row is `Rejected`: a deleted row is no row through the filter, so a delete's removal would remove nothing. Either widen that condition with the delete's own state, or stage a message of its own. A refused photo has no reason on its row (malware, not checked, too late, gone, other bytes): decide whether the blogger is told which, which needs a column. `MediaAudit.MalwareFound` is the only audited media action so far.

*Hand-off from PP6.4:* a photo has a third file now, its normalized copy (`media-normalized/{siteId}/{assetId}`), which `media.file-removal` removes with the others, still only while the row is `Rejected`; a delete removes it too. A refusal at reading (`MediaNormalizeRefusal`: unreadable, too large - over `MediaLimits.MaxPhotoPixels` or `MaxPhotoSide` - or the original gone) is not on the row either: decide it with the scan's reasons. `Width` and `Height` are the photo as seen, upright, and exist only once `Ready`.

*Hand-off from PP6.5:* a photo has a fourth set of files now, what readers are sent, in
`media-public/{siteId}/{folder}/{variant}` where the folder is `MediaDerivatives.Folder(site, assetId, contentHash)` - the
photo's own, so no other row's delete reaches it. `media.file-removal` takes the whole folder while the row is `Rejected`, so
a delete owes the same (and the same widening this prompt decides for the other three). Two more things are this prompt's:
**a focal point that moves changes the pin's name**, so a metadata save that moves one must stage `media.derivatives-due`
again - the handler makes only what is missing, so that is the whole mechanism, and the old pin is left for PP6.7's sweep;
and **a reason column** should cover a copy over `MediaLimits.MaxNormalizedBytes` beside the scan's and the reading's
reasons, because such a photo is `Ready` with no files at all and today the only trace is a poisoned outbox row. Order a
delete's folder removal after any derivative message is settled, or stage a removal again: a delivery that renders and then
keeps can otherwise leave files behind that nothing cleans.

*PP6.6 delivery note (2026-12-06):* the plan was approved with four owner decisions: the reason column is this prompt's,
not split out; a delete removes the row and stages a message of its own; "in use" is a post's working copy - either image or
its body, the trash included - or a live post's latest published revision; and an Author changes and deletes only the photos
they uploaded, while every member lists, reads, and may name any.

- **Shipped.**
  - Routes (`MediaController`, `IMediaLibraryFacade`): `GET .../media` (cursor, `limit` to 100, `status` by name alone,
    `mine`), `GET`, `PUT` (`[Idempotent]`, `media-change`), and `DELETE .../media/{mediaId}` (`[Idempotent]`, `media-delete`).
    The upload's 201 carries `Location`; `[CreatedWithoutLocation]` is gone. `MediaPhoto` keeps `MediaUploaded`'s names and
    adds the blogger's words, focal point, size, `problem`, `uploaderId`, and `version`; never the hash or a blob name.
  - Words are kept exactly (empty is none, blank refused); a change takes the row's lock and checks `EditVersion`
    (`photo-changed`); one that changes nothing answers 200 whatever version it sent. A focal point moved on a `Ready` photo
    stages `media.derivatives-due` with the save.
  - `MediaAssets.Problem` (migration `MediaLibrary`, with `IX_MediaAssets_List`): the scan's and the reading's refusal
    reasons, and `CopyTooLarge`/`CopyUnusable` for a ready photo the making could not prepare (cleared when a later making
    succeeds), told as `MediaPhotoProblem` (`unsafe`, `not-checked`, `unreadable`, `too-large`, `not-prepared`).
  - Delete: `IPhotoUses` (Media's contract, Posts' answer) lists the uses; 409 `photo-in-use` carries them as a `uses`
    extension (new kernel `Error.Extensions`), an Author's view redacting posts they cannot open. Otherwise the row goes and
    `media.photo-deleted { assetId, contentHash }` is staged twice (at once and after `SecondLook`, 15 minutes); the Worker
    removes the staged file, original, normalized copy, and public folder only while no row of that id is on the site.
  - Module edge Media -> Sites (the caller's role); a boundary test holds that a module naming a photo registers
    `IPhotoUses`.
- **What differs from the plan, from review.**
  - `EditVersion` (migration `MediaEditVersion`): `architecture-reviewer` found the Worker's accept, reading, and problem
    writes moved the row version a blogger saves against, so alt text written while an upload was still being checked would
    always be `photo-changed`. Only the blogger's change moves it now; the row version stays the backstop under the lock.
  - The making re-reads the row once its files are kept and removes them for a photo gone or refused (closing PP6.5's
    recorded leak); it is not poisoned for a photo deleted mid-making; and it clears a problem only for the focal point it
    planned from. The scan and the reading, delivered again with the row gone, remove by ids what a failed removal left.
  - Deletes have their own allowance (30 a minute); the site-lookup ceiling is 1,500 over a sum of about 1,360.
  - The published-revision use query is split across its two repositories; both match the id with a binary collation.
  - `status` is bound as text: enum binding took `status=3` and combined `accepted,ready` into `rejected`.
  - A list cursor holding padding was thrown on (a 500) and is now refused.
  - Two-site floor added for the list's keyset branch, both use queries, and `media.photo-deleted` under the other site
    (`site-isolation-auditor`: no isolation hole). `api-contract-checker`: no blocker; the upload's description no longer
    says no route reads a staged photo, extension names are checked when the error is made, and the spec documents both.
- **Changed outside Media and Posts.** `PostSchemaTests.Rolling_back_proceeds_when_no_post_exists` deleted every post of the
  shared database, which fails once any post revision exists (append-only); it passed only by running before the classes
  that make revisions. It now sets aside the keys that point at posts inside its rolled-back transaction.
- **Recorded, not changed.**
  - Nothing locks a post against a photo's delete: a post saved at that moment names a photo no longer there, which blocks
    its publish (`photo-unavailable`). The post's lock before the photo's, and race tests each way, are PP6.7's.
  - Until PP6.7's index, a delete reads the site's post bodies and published snapshots with `LIKE`.
  - `PostListCursor` has the same decoding code, so it likely answers a padded cursor with a 500 (not tried).
  - `IPhotoUses` is resolved for every library call, list and read included; a lazy resolution was not worth a wrapper yet.
  - A focal point moved on a photo whose copy is too large stages a making that poisons again.
  - A refused photo from before this prompt has no problem; the public site's host writes no error extensions.
- **Hand-offs** (written into each prompt): PP6.7 (the post-before-photo lock and race tests; replace the `LIKE` uses
  with the index; sweep a moved focal point's old pin and a deleted photo's folder a failed removal left), PP6.9 (`problem`,
  `EditVersion` as `version`, and `photo-in-use`'s `uses` for the library and picker).
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
    `dotnet format --verify-no-changes` on the changed C# files: clean.
  - `dotnet test`: 6,697 of 6,702 on the final production code; the five failures were in this prompt's new tests (a
    mangled regex, a tuple holding an array, a timing tolerance, an unsaved row, and one PP6.4 two-site assertion that the
    new by-id removal made stricter than it needed). Each was fixed in the tests alone and those classes rerun: 137 of 137;
    then the whole project again on the final tree: 6,702 of 6,702.
  - The migrations reach the owner's local database when its migration service next starts; `aspire run` was not
    restarted, and no mutation testing was done.

### PP6.7 Usage tracking and cleanup - done

```text
SCOPE: Track asset usage from post and recipe revisions, and clean up public derivatives no published revision
uses after a grace period.
CONSTRAINT: MED-004; Template G.
RESTRICTION: Dry-run mode first; never delete within the grace period (DECIDE 7 days).
BEHAVIOR: Plan, wait for approval, implement with race tests against a concurrent publish.
```

*Hand-off from PP6.1a:* Posts already depends on Media (`IMediaReferences`), so Media never names Posts: whether a photo is in
use is a contract Media declares and Posts (and Recipes) answer, or the index is written through Media's contract. Photo rows
are not locked by a save or a publish, so a delete that asks "is it in use?" can interleave with one: post first, then photo,
and a race test each way. A post may name a photo it may not use (kept from before), which counts as naming it.

*Hand-off from PP6.1b:* the featured and pinnable images name photos too: `Posts.FeaturedImageId` and `PinnableImageId` (no
index yet; add `(SiteId, …)` ones if "in use" is asked of the table), and format 3's `featuredImage` and `pinnableImage` in
a published revision. Format 2 revisions hold neither.

*Hand-off from PP6.1:* "unused" is never decided from a hash or an id alone: ids repeat across sites, and every row of the
site holding the same file counts. List blobs by `{siteId}/`, slash included.

*Hand-off from PP6.4:* the normalized copies in `media-normalized` are files of the site's too: "unused" cleanup and erasure list that container's `{siteId}/` folder beside the originals'. A copy is made once per photo, never per use.

*Hand-off from PP6.5:* what readers are sent lives in `media-public/{siteId}/{folder}/`, so "unused" cleanup and erasure
list that container's `{siteId}/` folder beside the other three. A folder belongs to one photo, so it is unused when that
photo is gone or no published revision names it - never decided from a hash, and never shared with another row holding the
same file. Two sweeps are owed that nothing else does: a **bumped `MediaDerivatives.SpecVersion`** leaves every photo's
previous folder unreachable by name, since a removal computes today's; and a **moved focal point** leaves the old
`pin-{focalX}-{focalY}.jpg` beside the new one. Both are files of a photo that is otherwise in use, so the grace period is
theirs too. A file is written once and served `immutable` for a year, so nothing is ever replaced - only added and swept.

*Hand-off from PP6.6:* where a photo is used is `IPhotoUses` (Media's contract, `PostPhotoUses` in Posts), asked by the
delete and locking nothing, and today it reads the site's post bodies and latest published snapshots with `LIKE`: the index
replaces that behind the same contract. The delete takes only the photo's lock; take the post's first, and add the race tests
each way. A moved focal point leaves the old pin, and a removal of a making's files that failed after a delete leaves a folder
no row names (the delete's held second look usually takes it): both are this sweep's. A deleted photo has no row, so "unused"
for its files is "no row of that id on the site".

*PP6.7 delivery note (2026-12-06):* the plan was approved with three owner decisions: **"unused" is stale files only** - a pin
a moved focal point left, a folder an earlier `MediaDerivatives.SpecVersion` made, and what is left of a photo gone or refused -
never a living photo's current files, whether or not a published post shows it, because MED-002 makes them on upload and the
library shows them; **the sweep ships in dry run everywhere** until an operator sets `Media:Sweep:Remove`; and **one prompt**
carries the index and the sweep. The grace is the DECIDE default, 7 days (`MediaSweep.GracePeriod`).

- **Shipped.**
  - The uses index `PostPhotoUses (SiteId, PostId, MediaAssetId, Place)` (migration `MediaUsageTracking`, with
    `IX_PostPhotoUses_Photo`), site-owned and keyed by site with its post. A create, a save, and a restore write the working
    copy's places; a publish (now, scheduled, approved) writes `published` as the revision it makes live; an unpublish removes
    it; the trash keeps its rows. `PostPhotoUses` answers Media's `IPhotoUses` from it, replacing PP6.6's `LIKE` reads, and the
    migration backfills it with `OPENJSON`, read the way a save and a publish read a body and a snapshot.
  - Locks: `IMediaReferences.LockUsableAsync` holds the photos a create, a save, or a restore names anew (`UPDLOCK, ROWLOCK`,
    one at a time in id order) to its commit, after the post's lock. The delete takes the photo's lock and only then asks where
    it is used. A publish takes no photo lock: everything it shows is in its working copy, already indexed.
  - The sweep: `media.sweep-due { assetId, contentHash }`, held, staged by a focal move (dated by the new
    `MediaAssets.FocalMovedAt`), by a delete as a third look, and by itself. `MediaSweepRules` (pure) decides from one listing
    per folder with the store's times; the Worker removes one file at a time (`IMediaPublic.ListKeptAsync`, `RemoveAsync`),
    with nothing of the store inside a transaction. In dry run it logs each file and counts it
    (`pantrypress.media.sweep.files`, `action=would-remove|removed`).
- **What differs from the plan, from review.**
  - `architecture-reviewer`: a dry run looked again only for files not yet due, so what it reported would never have been
    removed once removing was turned on. It now looks again a grace period on whenever it reported something. A create judged
    its photos twice, the first time locking outside any transaction; that first look is now a plain read. The grace's
    comments claimed to protect a deleted photo's files, which its own delete removes at once; corrected.
  - `site-isolation-auditor`: no isolation hole. The store's removal now takes only a name of a plan's own shape (lower-case
    letters, digits, hyphens, single dots), and the locking read and B naming A's photo id have floor tests.
  - `test-gap-analyzer`: added the real-store tests (Azurite), the Worker's wiring and its `Media:Sweep` switch, the report's
    logs and counter, an approval's and an image-only save's index, a restore racing a delete, and the fallback to the row's
    last change for a point with no date. Its finding that a refusal stages no sweep is by design: a photo is refused before it
    is ever `Ready`, and only a ready photo has files readers are sent.
  - The two-site floor check skips "a row passed off as A's is refused on update" for an entity whose every column is its key
    (`PostPhotoUses`), since EF Core writes no statement to refuse; every other entity's floor is unchanged.
- **Recorded, not changed.**
  - Nothing stages a sweep for a `SpecVersion` bump. The sweep removes an earlier specification's folders once today's is whole
    and past the grace, but the bump owes a backfill that stages every ready photo's making and a sweep held past it. Latent
    while `SpecVersion` is 1.
  - Focal moves made through PP6.6's route before this deploy staged no sweep and have no `FocalMovedAt`; their old pins stay
    until that photo's point moves again. Development data only.
  - A redelivered sweep whose commit landed stages its next look twice; each look decides from what is there.
  - Locking is one query per photo named anew, under the post's lock: a first save of a large gallery makes that many round
    trips.
  - The grace guards a focal move's and a specification's files. A delete removes its photo's files at once, and an unpublish
    or a republish that drops a photo stops it counting as used before readers' cached pages are rebuilt (as under PP6.6):
    PP7.11 and PP9.5's.
  - Recipes name no photo yet (step images have no owner); one that does must answer `IPhotoUses` and lock as a post's save
    does.
- **Hand-offs** (written into each prompt): PP7.11 (a page built before a focal move must be rebuilt and purged within the
  grace), PP19.11a (erasure lists `PostPhotoUses` and every media container's `{siteId}/`).
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
    `dotnet format --verify-no-changes` on the changed C# files: clean.
  - `dotnet test`: 6,753 of 6,753 before review; after the review's changes the changed classes (255 of 255), then the whole
    project on the final tree: 6,783 of 6,783.
  - Mutation: with the photo lock removed from `LockUsableAsync`, all three race tests fail.
  - The migration reaches the owner's local database when its migration service next starts; `aspire run` was not restarted.

### PP6.8 Storage quota - done

```text
SCOPE: Meter storage per site and refuse uploads over the quota (configuration constant until PP14).
CONSTRAINT: MED-005, BILL-003.
BEHAVIOR: Plan, wait for approval, implement.
```

*Hand-off from PP6.1:* `SizeBytes` is the original's and stays on a refused row, whose file is gone. Say what `Staged` and
`Rejected` rows count for.

*Hand-off from PP6.2:* an upload's own concurrency is capped per account (2 at once) but not across accounts; decide with
the quota whether a global cap on uploads streaming at once is owed, sized to ApiService's memory. An upload is refused over
the quota before a byte of it is written: the facade already checks the name and the type first, so the quota check goes beside them, with the declared length when there is one and the bytes actually read (`MeteredUpload.BytesRead`) when there is not. Two uploads at once can each fit alone and not together; decide whether that is checked again when the row is saved.

*Hand-off from PP6.4:* the normalized copy is not counted (owner-approved): it is PantryPress's working file, a fraction of the original's size, made once per photo. `SizeBytes` stays the original's.

*Hand-off from PP6.5:* decide whether what readers are sent counts against the quota. It is not the blogger's file but it is
made from it, it is roughly a twentieth of a worst-case original (2.9 MiB of files from a 43.5 MiB fifty-megapixel copy, far
less for a real photo), and a site uploading one file twice now keeps two sets, because a folder belongs to one photo. The
plans document's own costing assumed "originals plus about 50% more for derivatives", so counting only the original already
prices them in.

*PP6.8 delivery note (2026-12-07):* the plan was approved with its eight recommendations: per site, one configured number until
PP14 (`Media:Quota:SiteBytes`, 2 GiB); only originals count, while `Staged`, `Accepted`, or `Ready`; a sum, never a counter; a
check before a byte is read and again at the save under the site's own lock; 409 `storage-full`; a storage read route; a cap on
uploads at once per instance (16); a library past a smaller allowance keeps everything.

- **Shipped.**
  - `MediaStorageRules` (Business, pure): `Counts`, `CountedStatuses`, `Fits` (exactly to the limit fits; never overflows),
    and `FitsBeforeReading` (the declared size, or one byte when none was declared).
  - `IMediaStorageAllowance` (internal, `MediaQuota.cs`), answered by `ConfiguredMediaStorageAllowance` from
    `MediaQuotaOptions` (`Media:Quota:SiteBytes`, validated positive at start, set in ApiService's `appsettings.json`).
  - The upload checks the storage after the name and the declared size and before a byte is read; the save
    (`MediaUploadDataLayer.AddAsync`) finds a landed commit's own row first, then takes `sp_getapplock` on
    `media-storage:{siteId}` (five seconds, `51034` if not granted), counts again with the bytes really read, and stages nothing
    when it no longer fits; the facade then takes the staged file back out and answers `storage-full`.
  - `MediaAssetRepository.StoredBytesAsync` (a sum through the site filter) and `LockStorageAsync`; the index
    `IX_MediaAssets_Storage (SiteId, Status, SizeBytes)`, migration `MediaStorageQuota` (the thirtieth; an index alone).
  - `GET /api/v1/sites/{siteSlug}/media/storage` (`SiteAuthor`, `media-read`), `IMediaStorageFacade`, `MediaStorageUsage
    { usedBytes, limitBytes }`; `MediaErrors.StorageFull` (409 `storage-full`) declared on the upload.
  - ApiService's `GlobalLimiter`: at most `PhotoUploadsAtOncePerInstance` (16) uploads streaming at once, and of those at most
    `PhotoUploadsAtOncePerSite` (4) for one site, before the route's own allowance.
- **What differs from the plan, from review.**
  - `site-isolation-auditor`: the instance's places were one pool any site could fill (tenancy.md rule 8). A per-site
    partition keyed by `SiteCacheKey` now sits under the instance's, and `tenancy.md` records instance-wide limits as a written
    exception that always sits beside a site's or an account's partition. The lock test moved under `TwoSite/`; the sum test
    plants every status on both sites and reads an empty site beside a full one; two near-full sites upload at once.
  - `api-contract-checker`: the upload's 429 in the admin document now names both caps; a refusal by a cap (no window) says
    "We're busy just now. Please try again in a moment." (`ApiRateLimits.BusyTitle`) with the same `too-many-requests`
    code, rather than "wait a minute"; the site-lookup ceiling's note records the storage read.
  - `architecture-reviewer`: the pre-read rule moved from the facade into Business (`FitsBeforeReading`). A lock not granted
    stays a 500, as Sites' 51011 is.
  - `test-gap-analyzer`: added each site held to its own allowance (a per-site fake), the checks' order on a full library, a
    size said smaller than the file, a failed cleanup still answering `storage-full`, a refused upload giving its place back,
    the storage read sharing the library's allowance, the real store emptied after a refusal at the save, and start refusals
    for `-1` and the per-site cap.
- **Recorded, not changed.**
  - A slow body holds its place for as long as Kestrel's minimum request body data rate allows (240 bytes a second, about a
    day for 20 MiB): a number for the owner, handed to PP19.9.
  - The caps find the upload by its `media-upload` policy, so a second upload route must join them (PP18.8).
  - That the sum reads its index alone is a performance claim no plan test pins.
  - Pro's 100 GB across three sites - each site's or shared - is PP14.10's; shared would need an account's count and lock,
    never a filter-ignoring query outside `Modules/Platform/`.
- **Hand-offs** (written into each prompt): PP6.9 (show usage; say before upload that files will not fit; a 429 is the
  server's), PP14.9 (usage against limits reads the storage route), PP14.10 (answer the allowance from entitlements; shared or
  per site; history), PP18.8 (the API's upload and fetch go through the facade and join the caps), PP19.9 (a minimum body rate).
- **Tests.** New: `Media/MediaStorageRulesTests`, `Media/MediaStorageQuotaTests` (SQL; the race with the first save held
  after its count), `TwoSite/MediaStorageTwoSiteTests` (the API into Azurite, and the facades). Changed:
  `Api/MediaApiContractTests` (the 409, the 429's words, the storage route and names, start refusals, the shipped allowance),
  `Api/ApiServiceHostTests` (the path), `TwoSite/MediaUploadTwoSiteTests` (the instance's and a site's caps, a refusal giving
  its place back), `Media/MediaAssetModelTests`, `Persistence/MediaAssetSchemaTests`, `Persistence/MigrationServiceRegistrationTests`.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
    `dotnet format --verify-no-changes` on the changed C# files: clean.
  - `dotnet test`: 6,819 of 6,820 before review (the one, a pinned path list, fixed); the affected classes after review's
    changes (153 of 153), then the whole project on the final tree: 6,835 of 6,835.
  - Mutation: with the storage lock removed from `AddAsync`, both lock tests fail (the race and the lock test).
  - The migration reaches the owner's local database when its migration service next starts; `aspire run` was not restarted.

### PP6.9 Media library UI and picker - done

```text
SCOPE: Add the media library screen, upload with progress, metadata editing with focal point, and the picker
used by editor blocks.
CONSTRAINT: MED-001–004; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

*Hand-off from PP6.1b:* the post sidebar's "Featured and pinnable images arrive with your photo library" becomes two picks,
each with a box for the post's words (the featured image's describe it; the pinnable image's are what Pinterest shows). Until
then the form carries both as read (`PostFields.featuredImage`, `pinnableImage`). `featured-image-missing` and the two images'
`photo-unavailable` and `placeholder-left` paths (`featuredImage`, `featuredImage.alt`, `…mediaId`, `pinnableImage.…`) have no
box to take the person to yet: add them to the publish panel's `BOXES`. A save sends both images back, since one left out is
cleared.

*Hand-off from PP6.3:* a photo whose scan is poisoned (the store never answered, or a Worker died on its last attempt) stays `Staged` for ever, never accepted. Show it as still being checked for a while, then as not checked, with upload again as the one way on; a refused photo's words are the same whatever refused it, until PP6.6 decides a reason. Malware is never named to the blogger beyond "this file isn't safe to use".

*Hand-off from PP6.4:* a photo is usable only once `Ready`, a second or two after it is accepted. One whose reading is poisoned (the store or the reader never recovered) stays `Accepted` for ever, like a poisoned scan's `Staged`: show it as still being prepared for a while, then upload again as the way on. Photos accepted before PP6.4 was deployed have no reading and stay `Accepted` the same way. A refusal at reading reads to the blogger as one that will not open ("we couldn't open this photo"), never as unsafe. A photo larger than 50 megapixels or 20,000 pixels a side is refused for good: say so before upload if the browser can tell.

*Hand-off from PP6.5:* a photo is `Ready` a second or two before the files readers are sent exist, and a few photos never
get them: one whose normalized copy is over `MediaLimits.MaxNormalizedBytes` - a very large see-through photo, from about 24
megapixels of fine detail - and one made ready before PP6.5 shipped. Each is `Ready`, nameable in a post, and has nothing to
show, with only a poisoned outbox row to say so. Until PP6.6 gives it a reason, show such a photo as still being prepared and
then offer upload again, as a poisoned reading's is shown; never say anything about bytes or limits.

*Hand-off from PP6.6:* the library's routes are `GET .../media` (`status` by name, `mine`, cursor), `GET`, `PUT`, and `DELETE
.../media/{mediaId}`. A photo answers `problem` - `unsafe`, `not-checked`, `unreadable`, `too-large` for a refused one, and
`not-prepared` for a ready one with nothing readers are sent - which replaces guessing from status and time where it is set;
a photo stuck `Staged` or `Accepted` still has none. `version` is the blogger's own and the photo's processing never moves it,
so autosave of the words does not conflict with the pipeline. A refused delete is 409 `photo-in-use` with `uses` (post id and
title, or neither for an Author's view of someone else's post, `inTrash`, and places `featured-image`, `pinnable-image`,
`body`, `published`): show it, with a way to each post the caller may open. An Author changes and deletes only their own
uploads (`photo-not-yours`).

*Hand-off from PP6.8:* `GET .../media/storage` answers `{ usedBytes, limitBytes }` (every photo but a refused one, as an
upload counts them): show it in the library, in the blogger's words ("1.2 GB of 2 GB used"), never naming a plan until PP14.
An upload over it is 409 `storage-full` before a byte is sent when the browser declares the size, which it does: say before
upload, when the picked files' sizes are known, that they will not fit, and offer deleting photos as the way on - a refused
photo frees its room at once. A 429 from an upload is also the server's own cap on uploads at once, whoever sends them: try
again after `Retry-After`, never as an error the blogger caused. `usedBytes` past `limitBytes` (a smaller allowance) keeps
every photo usable; only new uploads are refused.


*PP6.9 delivery note (2026-12-07):* the plan was approved with two owner decisions: **add a preview route first** (delivered
here as PP6.9a, its own backend seam, reviewed on its own), because nothing served `media-public` while O-04 is open and the
library and the picker would otherwise have no pictures; and **one delivery, built in order**, rather than sub-prompts.

- **Shipped, PP6.9a (back end).**
  - `GET /api/v1/sites/{siteSlug}/media/{mediaId}/preview` (`SiteAuthor`, its own `media-preview` allowance, 300 a minute per
    account; the site-lookup ceiling 1,500 → 1,800): `IMediaPreviewFacade` → `MediaPreviewDataLayer` →
    `MediaAssetRepository.FindAsync` and `IMediaPublic.OpenAsync` (new). The JPEG at `MediaDerivatives.PreviewName` (the first
    ladder rung of at least 640, else the photo's own width), only for a `Ready` photo, from the folder the entered site, the
    row's id, and its hash settle. `photo-preview-not-ready` (404) and `photo-preview-unavailable` (503, `Retry-After` 30).
  - Strong `ETag` (folder and file name) with `Cache-Control: private, no-cache` and a 304 when `If-None-Match` holds it, decided
    after every refusal, so no file is read for a copy still good and no copy outlives a sign-out, a removal, or a suspension.
  - Terraform: ApiService gets Storage Blob Data Reader on `media-public` alone (`MediaStorageWiringTests` pins it).
  - OpenAPI: the 200 is a binary `image/jpeg` string with `ETag` and `Cache-Control`, the 304 is declared, and every declared
    503 documents `Retry-After` (the upload's too).
  - Gateway: any forwarded admin-API answer that sets or clears a cookie is `no-cache, no-store` (`SessionIdentity`), as the
    gateway's own files already were.
- **Shipped, PP6.9 (admin app).**
  - `ApiClient.upload` (progress, stop by `AbortSignal` → `upload-cancelled`, antiforgery retry), the one way a file leaves the
    app; `readProblem` keeps a problem's extension members (`extensions`), which `usesOf` reads for `photo-in-use`.
  - `MediaClient` (`core/media`), every route with checked readers; `MEDIA_LIBRARY` is now its client: ready photos with no
    `problem`, 48 a page, each with its preview address and own words. `PhotoDrafts`, forgotten on signing out.
  - Photos (`/dashboard/sites/{siteSlug}/media`, nav "Photos"): `photo-library`, `photo-details` (drawer), `focal-point`
    (`FocalPointControl`: two sliders, a click on the picture, and the 2:3 pin crop drawn as the server makes it, `pinCrop`),
    `photo-uploads` (two at a time, a 429 waited out), `photo-checks` (room, pixels), `photo-words` (standing and sizes), and
    `leavingPhotosGuard` with `beforeunload` while photos are still being sent.
  - The photo dialog shows pictures, pages with Show more photos, offers a photo's own words (not for the Pinterest image),
    and with none ready links to Photos in a new tab and offers Look again.
  - Post sidebar: `PostImagePick` for the featured and Pinterest images (form controls `featuredImage`, `pinnableImage`);
    `BOXLESS` is gone and the publish panel's `BOXES` and words name both.
- **DECIDE defaults (stated, not resolved silently).** A photo still staged after 75 minutes reads "Not checked" (the server
  refuses a scan at an hour) and one accepted after 15 minutes "Couldn't be prepared"; both offer uploading again. A ready
  photo whose picture fails to load is never told to upload again unless the server says `not-prepared`; it is looked at again.
- **What differs from the plan, from review.**
  - `site-isolation-auditor` and `api-contract-checker` (PP6.9a): both found the planned `private, max-age=86400` let a copy
    outlive a sign-out or a membership; it became `no-cache` with an ETag and a 304, and the gateway's cookie rule now covers
    forwarded answers (`GatewayApiCachingTests`). Added: refusal on revalidation for a suspended member and a deleted photo,
    another site's photo at every status, the same id with the same file on both sites, the 200's binary schema, and the
    contract spec's preview bullet; `photo-preview-not-ready`'s title lost its "yet".
  - `design-review` (PP6.9): a leave guard while uploads run; the picker no longer offers a `not-prepared` photo; focus goes to
    the list after a delete and to OK after an in-use answer; a picture that failed to load is no longer "upload it again";
    the pin's crop is drawn with "Put the subject back where it was"; Cancel takes first focus and is disabled while deleting;
    the server's own failures are an info toast; filters renamed (Ready, Not checked yet, Not prepared yet, Refused); used
    storage rounds down; Clear the list for finished uploads; Look again in the picker; no Pinterest words pre-filled.
  - The post e2e stand-ins had answered posts without `featuredImage`/`pinnableImage` since PP6.1b, which the client's reader
    refuses, so the post editor's Playwright flows were already failing before this prompt; the stand-ins now carry both.
- **Recorded, not changed (handed on).**
  - No `pp-meter` primitive: storage is drawn with `pp-progress`, which announces as a progress bar (`@pantrypress/ui`).
  - A photo waiting out a 429 says only "Waiting": `PpUploadItem` has no note to say why.
  - The uploader's own refusals (type, size) and the screen's (room, pixels) are two notices, worded differently.
  - The chosen featured or Pinterest image is not named, only pictured, and a refusal of its photo sits on its words box.
  - The stuck-photo times use the browser's clock against the server's `createdAt`.
  - No "where is this photo used" view outside a refused delete: no route answers it (MED-004 is met by the refusal).
  - A preview is the 640 JPEG alone; `srcset` and other formats are PP7/PP8's, served once O-04 settles.
- **Hand-offs.** PP6.10 (audit the preview route and its caching with the rest of PP6), PP7/PP8 (O-04: readers' files from the
  edge; the admin's preview stays ApiService's), PP14.9 (storage against limits reads the same storage route).
- **Tests.** New: `TwoSite/MediaPreviewTwoSiteTests`, `Gateway/GatewayApiCachingTests`, `core/media/media-client.spec`,
  `features/media/photo-library.spec`, `features/media/photo-helpers.spec`, `features/posts/post-image-pick.spec`,
  `e2e/media-library.e2e`. Changed: `Api/MediaApiContractTests`, `Api/ApiServiceHostTests`, `Media/AzureBlobMediaPublicTests`,
  `Media/MediaDerivativesTests`, `Media/MediaStorageWiringTests`, `TwoSite/TwoSiteHarness`, `api-client.spec`,
  `block-dialogs.spec`, `post-form.spec`, `publish-panel-state.spec`, `dashboard.spec`, and the post e2e stand-ins.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors. `dotnet format
    --verify-no-changes` on the 21 changed C# files: clean.
  - `dotnet test`: the whole project, 6,857 of 6,858; the one (`PhotoUploadLimitTests`' chunked body on Kestrel, a socket
    test this prompt does not touch) passed alone, 15 of 15. The preview's own classes after review: 10 of 10 two-site, 12 of
    12 contract, gateway caching and pages green.
  - `npm run lint`: clean. Prettier on the changed files (line endings aside, which a Windows checkout differs in): clean.
    `npm test`: ui 193, admin 1,010, site 1, all passing. `ng build pantrypress-admin`: clean but for `block-editor.css`'s
    existing 179-byte budget warning.
  - Playwright, all three engines: the full suite 441 of 452 before review's fixes, the 11 being the byline test (the new tab
    order, fixed) and eight WebKit recipe-editor and showcase runs that pass alone (load); after the fixes, the media, post
    editor, block editor, and publish suites 121 passed, 8 skipped (phone, Chromium-only).
  - `aspire run` was not restarted; the preview route reaches the owner's local stack when ApiService next starts. No
    migration.

### PP6.10 Media audit

```text
SCOPE: Audit PP6 against MED-001–005 and PSEC-006. Report only.
CONSTRAINT: Template L.
UTILIZATION: site-isolation-auditor, public-site-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```


*Hand-off from PP6.3:* check against a real account that Defender's result tag is `Malware Scanning scan result` with the values `DefenderMediaScanVerdicts` names, that `media-staging` alone is scanned, and that no identity can write a tag. Recorded for a decision: no operator re-queue for a poisoned scan; no circuit breaker in front of the blob SDK; a 403 from the store is a store failure like any other; a waiting scan is a retried failure in the outbox's metrics; originals are never rescanned, so a late detection is an operator's, and `Reject` from `Ready` shows nothing new to readers until page data honours it (PP7.11).

*PP6 audit (Template L, report only, 2026-12-07):* against MED-001 to MED-005 and PSEC-006, with `site-isolation-auditor` and
`public-site-reviewer`, and the two hand-offs above (PP6.3's, and PP6.9's: the preview route and its caching). No blocker and
no isolation hole: neither reviewer, nor the suites, found a way for one site to read, list, change, render, sweep, lock, or
rate-limit another's photos, or to learn that one exists. The heading stays unmarked until the owner decides the highs.

- **High.**
  1. **Serving photos to readers has no prompt.** O-04 still says only "add a media origin group and route to PP9.2"
     (`architecture.md:739`), which is the shape PP6.5 warned against: files are addressed by `{siteId}/{folder}`, so a blob
     origin resolves no host, runs no `SiteStatusFilter`, and serves `immutable` for a year. PP6.5's and PP6.9's hand-offs
     ("to be written into each prompt": `srcset`, `sizes` and the pin, what a photo with no files shows, O-04's address shape,
     host resolution and status) are in none of PP7.6, PP7.11, PP8.7, or PP9.2. Also unowned: an edge purge on a delete or a
     refusal (nothing in Media stages one), the CSP placeholder's `img-src 'self' data:` (`SecurityHeaders.cs:156`), and a
     public Media contract naming a photo's files (`MediaDerivatives` is internal), which PP7.11 needs. PP7.14's checkpoint
     needs all of it.
  2. **PP-D06 and PP6 disagree.** ADR 0006 (line 25) and the requirements call public media derivatives published data,
     "removable on unpublish"; PP6.5 and PP6.7 (owner-approved) make them for every photo on upload and keep them. The
     preview's `ETag` is the photo's public folder (`MediaController.cs:225`, `MediaPreviewDataLayer.cs:32`), so every
     member's browser holds the future address of every photo, never-published ones included, and a member removed later
     keeps them. Both reviewers reached this on their own. Amend PP-D06, or have O-04 serve only what live page data names
     (and make the tag opaque).
  3. **The Terraform did not validate.** `time_sleep.rbac_propagation` (`main.tf:38`) named
     `azurerm_role_assignment.worker_blob_access`, which PP6.2 added and PP6.3 folded into `blob_access`; and the Worker's tag
     reader (`worker_scan_results`, `storage.tf:184`) was not waited for, so a first deploy could scan before its role was
     honored and poison uploads with the quiet 403 PP6.3 recorded. No PP6 prompt could run `terraform validate`. Fixed after
     the audit (below).
- **Medium.**
  1. **A `Ready` photo with nothing readers are sent counts as usable** (`MediaAssetRepository.cs:23`, readiness at
     `PostReadinessCheck.cs:147`): a copy too large or unusable, one made ready before PP6.5, and the seconds after `MakeReady`.
     The picker hides `not-prepared`; the API, readiness, and publish do not, so PP7 would write images for files that are not
     there. Fix: Media answers "prepared", and readiness and PP7.11 ask it.
  2. **Media's operator work has no owner.** No PP19 prompt re-drives a poisoned scan, reading, or making (the photo stays
     `Staged` or `Accepted` for ever), takes down a `Ready` photo found unsafe while a post uses it, turns the sweep out of dry
     run (`Media:Sweep:Remove`, so MED-004's cleanup runs nowhere yet), or alerts on a poisoned media message.
  3. **MED-004's "shows where each image is used"** is met only by a refused delete's `photo-in-use`; no route or screen
     answers it otherwise (PP6.9 recorded it).
- **Low.**
  - `IMediaPublic` checks the file name but not the folder before building a blob name (`AzureBlobMediaPublic.cs:23-82`);
    every caller is right today.
  - The sweep logs folder names (`MediaSweepDueHandler.cs:55-74`), the secret part of an address once O-04 serves them.
  - No `Clear-Site-Data` at sign-out, so a preview stays in a shared device's disk cache (the same site only; every request
    still revalidates).
  - The instance-wide upload place is taken before the site's share (`ApiRateLimits.cs:518-539`): another site may be refused
    for a moment, never held out.
  - The renderer's metadata test does not assert `ProfileNames` empty per format (`MagickPhotoRendererTests.cs:103-125`), and
    no WebP original carries EXIF or XMP in a test.
  - Three comments say the folder follows from the bytes alone: `AppHost.cs:49-50`, `storage.tf:53`, `MediaDerivatives.cs:141-143`.
  - No 304 is sent through the gateway in a test (`GatewayApiCachingTests` covers 200s).
  - Caption and credit are kept per photo, but the image block holds `mediaId` and `alt` alone and no prompt says whether
    readers see them.
  - No test carries one photo through upload, scan, reading, making, and preview; each stage starts from the state the one
    before leaves.
- **PP6.3's decisions.** The re-queue and the late detection are medium 2; a 403 as a store failure was made worse by high 3,
  now fixed; no circuit breaker and the waiting scan in the outbox's metrics stand, with no owner. `Reject` from `Ready` is
  PP7.11's (its hand-off says only a `Ready` photo is shown).
- **Traceability.**

  | Requirement | Standing | Evidence |
  | --- | --- | --- |
  | MED-001 | Met | `MediaLimits.cs:16`, `GatewayRoutes.PhotoUpload`, `MediaSniffer`, `DefenderMediaScanVerdicts.cs:34`; `MediaUploadFacadeTests`, `PhotoUploadLimitTests`, `AzureBlobMediaScanTests`, `MagickPhotoNormalizerTests` (HEIC) |
  | MED-002 | Met in storage; not served (high 1) | `storage.tf:12-14,62`, `WriteOnceBlobContainer.cs:42`, `MediaDerivatives.cs:52-61`, `MagickPhotoNormalizer.cs:204,511`; `MediaDerivativesTests`, `MediaDerivativesWorkerTests`, `MagickPhotoRendererTests`, `MediaStorageWiringTests` |
  | MED-003 | Met; caption and credit unshown (low) | `MediaLibraryFacade`, `PostReadinessCheck.cs:128,241`; `MediaLibraryTwoSiteTests`, `PostReadinessCheckTests` |
  | MED-004 | Partly (mediums 2 and 3) | `PostPhotoUses`, `photo-in-use`, the race tests, `MediaSweepTwoSiteTests` |
  | MED-005 | Met to PP14.10, by design | `MediaQuota.cs:18`, `storage-full`; `MediaStorageQuotaTests`, `MediaStorageTwoSiteTests` |
  | PSEC-006 | Met for uploads; the API's and imports' are PP18.8's and PP20.5's | the scan gate's tests above |

- **Checkpoint** ("images upload, scan, get alt text and focal points, and produce public derivatives without exposing
  originals"): each part is shown by its own suite against real SQL and Azurite, and nothing serves an original, a staged
  file, or a copy (both reviewers: private containers, no Front Door storage origin, no blob reference on the Site host, the
  gateway proxying `/api/v1` alone). No single run joins the parts.
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors.
  - `dotnet test`: 6,858 of 6,858.
  - `npm run lint`: clean. `npm test`: ui 193, admin 1,010, site 1, all passing. Playwright `media-library.e2e.ts` in Chromium:
    4 of 4, against the stand-in API.
- **Not verified.** Defender against a real account (the tag's name and values, `media-staging` alone, no identity writing a
  tag; PP9 brings the subscription); `terraform validate` (not installed); a walk-through under `aspire run` (the owner's
  PantryPress processes date from 2026-11-27, before PP6, and were not restarted); Playwright in Firefox and WebKit; whether
  the AVIF and WebP encoders add boxes of their own; HEAD on the preview; a real phone's HEIC. The reviewers read and ran
  nothing.

*After the audit (2026-12-07):* the owner asked for the audit to be recorded and the Terraform fixed (high 3).
- `main.tf`: `rbac_propagation` waits for `worker_scan_results` in place of the undeclared `worker_blob_access`, and its comment
  says why every app role is waited for.
- New `Hosting/TerraformStackTests`: every resource and data source the stack names is declared, and every role an app's
  identity holds is in `rbac_propagation`. On the tree as it was, both fail, naming the two; with `worker_scan_results` taken
  out of the wait alone, the second fails. 47 of 47 with the other tests that read the stack (`ReservedSlugsTests`,
  `MediaStorageWiringTests`); `dotnet format --verify-no-changes`: clean. `terraform validate` itself still has not run.
- Highs 1 and 2 and the mediums wait for the owner.

## PP7 — Renderer and first theme

### PP7.1 Rendering module and page-data identity - done

```text
SCOPE: Create Modules/Rendering/ in PantryPress.Domain with a PageDataVersion identity (published revision IDs, settings version,
page-data schema version) and its hash.
CONSTRAINT: ARCH-005, ARCH-006; rendering.md.
RESTRICTION: No builder or templates yet.
BEHAVIOR: Plan, wait for approval, implement with hash stability tests.
```

*PP7.1 delivery note (2026-12-11):* the plan was approved as shown, with one addition to the prompt's list (the site's id is
part of the identity) and the settings version `none` until a setting reaches page data.

- **Shipped.**
  - `Modules/Rendering/` with `RenderingServiceCollectionExtensions.AddRendering()`, which registers nothing yet: the identity
    is pure, and PP7.11 to PP7.13 register here.
  - `PageDataSchema.Version = 1` (Business): part of every version, so a bump moves every site's at once, as
    `MediaDerivatives.SpecVersion` moves every photo's folder.
  - `SiteSettingsVersion` (Business): `None` (the default), or `FromSettingsHash` of a SHA-256, written as lower-case hex.
  - `PageDataVersion` (Business, pure): the schema version, the site, the settings, and the set of published `PostRevisionId`s,
    one per live post (a post's published revision pins its recipe revisions, so they have no part of their own). Its
    canonical text is UTF-8 with one tagged line per part, each ending in a line feed - `pantrypress-page-data-version`,
    `schema {n}`, `site {32 hex}`, `settings {none | 64 hex}`, then `post-revision {32 hex}` in ordinal order - and its name
    is that text's SHA-256. The order revisions are given in never matters; one named twice and an empty id are refused as
    bugs; an empty set is a version.
  - `PageDataVersionId` (Contracts, public): the name as 64 lower-case hex characters. `TryParse` takes that spelling alone,
    so one version has one spelling in every path, key, and pointer that holds it (PP7.11 to PP7.13); a `default` id throws
    rather than print, so no path is built with an empty segment.
  - `ModuleBoundaryTests`: the edge `Rendering -> Posts`, for `PostRevisionId`, with its reason.
- **Why the site is in it.** Two sites with nothing published and no settings would otherwise share a name, and a name copied
  from one site's pointer to another's would name something there. With it, a version is one site's alone, as a photo's
  folder is (`MediaDerivatives.Folder`).
- **Tests.** `Rendering/PageDataVersionTests` (12): the canonical text and hash of a fixed identity, and of an empty one, pinned
  to values worked out apart from this code; the name is the text's SHA-256; every order of the same revisions names the same
  version; each part moves the name; two sites with the same inputs differ; the schema is today's; the refusals; settings are
  content-addressed; a name reads back only in its own spelling (upper case, a prefix, a non-hex digit, and every wrong length
  refused); and Rendering's Business names no clock, chance, machine, or current culture.
- **Verification.**
  - `dotnet build PantryPress.slnx` (artifacts path, beside the owner's `aspire run`): 0 warnings, 0 errors - with
    `-p:NuGetAudit=false`, because restore now fails on advisories published against packages this prompt did not touch
    (`Microsoft.Bcl.Cryptography` 10.0.14, high, GHSA-jhxf-6qff-p2jg; `Microsoft.AspNetCore.Identity.EntityFrameworkCore` and
    `Microsoft.Extensions.Identity.Core` 10.0.14, moderate, GHSA-47j5-f64q-w7xc). The owner then had them raised the same day,
    in a change of their own: every 10.0.14 reference and the `dotnet-ef` tool to 10.0.16, Identity's patch needing EF Core's
    and Extensions' too, and `Microsoft.Bcl.Cryptography` 10.0.16 pinned beside `System.Security.Cryptography.Pkcs` wherever
    Aspire's SQL Server packages (13.6.5) bring 10.0.14; restore then passes with the audit on.
  - `dotnet test --filter "Category!=Integration"`: 4,771 of 4,771. No entity, column, or migration changed, so the integration
    suites were not run.
  - `dotnet format --verify-no-changes --no-restore`: clean.
- **Not in it.** No builder, page-data contract, blob, pointer, or template (the restriction). No two-site test: nothing reads
  or writes site-owned data; that the site keys the name is tested.
- **Review.** `architecture-reviewer`: no blocker; layering, purity, the edge, and the encoding hold. Its major finding (the
  name does not hold every input a build reads) is the PP7.11 hand-off below. Fixed: a constructor taking an older schema
  number was removed (it wrote today's layout under an older number, a name no build ever made); a `default` id no longer
  prints as empty; the sort works each id's hex out once; the id's comment no longer promises the prefix before PP7.11
  decides. Recorded: settings named by input `settingsHash` alone (PP11.4 hand-off), and the two guarantees the build owes
  (PP7.11 hand-off). Kept: the text's layout is versioned by `PageDataSchema.Version` alone, since any bump moves every
  name anyway.

*Hand-off to PP7.11 (from PP7.1):* the identity holds what the prompt named, and that does not settle every byte a build
writes. A byline's name (`IAccountNames`), whether each photo is still `Ready` (and its folder), `Posts.UpdatedOn` and
`FirstPublishedAt`, the redirects, and the canonical host (a custom domain becoming canonical moves every canonical URL) are
read at build time and are not in it, so two deliveries naming one version could write different bytes - against "duplicate
delivery writes identical bytes" and a version written once. Decide before writing a blob: **(a)** add a tagged part for each
such input (nothing has been written under a version yet, so moving every name costs nothing), or **(b)** name a version by
a digest of what the build actually read. Decide too whether one prefix holds the whole site's routes or only those a build
touched, since the pointer (PP7.12) names one version per site. The identity cannot tell a draft revision from a published
one, nor two revisions of one post (`PostRevisionId` carries neither its kind nor its post): the build guarantees that it
passes only published revisions, the latest of each live post, and a test there holds it.

### PP7.2 Angular SSR site application and budget spike - done

```text
SCOPE: Build out projects/pantrypress-site (scaffolded in PP0.7) as a zoneless Angular 22 application served
per request by @angular/ssr's Node app engine, with one hello-world route whose resolver loads page data from
a fake source, and one @defer (hydrate on interaction) island. Measure the compressed JavaScript and CSS it
ships and the SSR render time.
CONSTRAINT: PP-D02, PP-D08, RND-007, ARCH-005; frontend.md and rendering.md.
RESTRICTION: Do not touch the admin application. The route resolver is the only data access; components never
inject HttpClient. Use only @pantrypress/ui/themes styles; never import admin components.
BEHAVIOR: Verify the current Angular 22 SSR, zoneless, and incremental hydration APIs, plan, wait for
approval, implement, and report the measured budget against RND-007 with a recommendation on the PP-D08
fallback. Stop for the owner's decision if the budget does not fit.
```

*PP7.2 delivery note (2026-12-11):* the plan was approved as shown. Angular 22's APIs were checked against the installed
packages (`@angular/core` 22.2.3, `@angular/ssr` 22.2.4): zoneless is the default (no zone.js in the workspace), and
incremental hydration is on by default - `withIncrementalHydration()` is deprecated, to be removed in v24, so the site
now calls `provideClientHydration()` alone, which also turns on event replay.

- **Shipped.**
  - `pantrypress-site`: one route (`''`, lazy `HelloPage`, `resolve: { page }`), `withComponentInputBinding({
    queryParams: false })` so a reader's query string binds nothing. The page's `h1` hydrates with the page; its words are
    `@defer (hydrate never)` (`HelloBody`, whose code is never sent); its one island is `ServingSwitch` in `@defer (on
    idle; hydrate on interaction)`, switching between amounts precomputed in page data with `aria-pressed` buttons, 1× with
    JavaScript off.
  - `page-data/`: spike types (`HelloPageData`, `ServingVariant`; PP7.2b replaces them), `PageDataSource` (abstract,
    provided only in the server config, so the browser cannot fetch), `FakePageDataSource` (one page at `/`), and
    `pageDataResolver`, the one data access. On the server it loads the path (query and fragment cut) and leaves `{ path,
    data }` in `TransferState` (`ng-state`); in the browser it reads that back and never fetches. When the page arrived
    without it, or for another path, it logs and **leaves the navigation unfinished**: a failed navigation let hydration
    clear the server's page in all three browsers (the review's finding, proven by e2e and by putting the `throw` back),
    while an unfinished one never claims or removes the server's view, so the reader keeps the page as rendered.
  - `angular.json`: the site's production build turns critical-CSS inlining off (`inlineCritical: false`, as the admin's
    does), which removes Beasties' inline script and `media="print"` swap.
  - `scripts/check-site-budget.mjs` (`npm run budget`, now also the last step of `npm run build`): starts the built server
    (`scripts/site-server.mjs`, `NG_ALLOWED_HOSTS=localhost` for the run alone) and, per page, counts the inline scripts and
    styles, every script and stylesheet named (module preloads, preloads, prefetches), their static and CSS imports, and
    every chunk reachable by dynamic import (the islands, all woken). Each file is counted as the edge sends it: gzip, or
    raw under 1 KB, which Front Door does not compress. It fails over 100,000 bytes gzip, on any absolute script or style
    address (no third-party script before PP-D11's allow-list, and a first-party file named that way would drop out of the
    count), and when the cold render, the next, and one with a query string are not byte-identical. It reports brotli,
    `ng-state`'s bytes, and the `sha256-` hash of each inline block.
  - `scripts/measure-site-render.mjs` (`npm run measure:site`): loads the built request handler in-process behind a timer,
    so the loopback's delays are not counted, and reports the cold render, 500 renders' mean and percentiles, throughput at
    10 at once, and CPU per page. A measurement, not a gate.
  - Tests: Vitest 12 (the resolver both sides, including never fetching and the unfinished navigation; the fake; the page's
    two deferred blocks; the island's switching, labels, and empty list). `playwright.site.config.ts` with `e2e-site/`
    (`npm run e2e:site`, the production build, Chromium, Firefox, WebKit, 12): complete with JavaScript off; axe on the
    server HTML with every script refused and on the hydrated page; the island's chunk requested only on the first click,
    which is replayed, and `HelloBody`'s never; no console error; the page kept when its page data is missing.
- **Measured (RND-007).** The spike's page, every island woken: **82,802 bytes gzip, 73,264 brotli** (initial 81,559 /
  72,084), 82.8% of the budget: `main` 80,170, the route chunk 983 and the two deferred chunks 502 and 741 (sent raw or
  compressed as above), the event-replay contract 318 and its bootstrap call 88 inline. `ng-state` carried 849 bytes.
  Where `main` goes, measured on the empty app: the client router alone is about 24.5 KB gzip (72,243 with it, 47,697
  without); the HTTP transfer cache costs nothing (already tree-shaken). The same hello page built without the router -
  the page chosen by its page data's `kind`, the data loaded by an app initializer - measured 58,761 gzip with every chunk
  counted.
- **Measured (render).** On this machine (Windows, Node 24.18.0): about 1.5 ms of CPU per page (server and client
  together, an upper bound), 865 to 942 pages a second at 10 at once; a lone render answers in 22.6 ms mean (p50 25.3,
  p95 31.9, p99 33.4), the cold one 65 ms. The lone render's time is waiting, not work: Angular renders once the app is
  stable, after its scheduler's timers, and Windows' event loop wakes on a ~15.6 ms clock. Measure again on the Linux
  runtime image (PP19).
- **Recommendation (PP-D08).** It fits, so D-08 closes on its default: keep Angular incremental hydration, no vanilla
  fallback. The headroom is about 17 KB gzip for the theme's CSS (PP7.4 to PP7.7, PP11) and seven islands, which is thin.
  Before any fallback, the cheaper lever is the client router: the Site API must resolve a path to its page anyway
  (redirects, PP8.9; not found, PP7.13a), so the app could render by page-data kind with no router at all, about 23 KB
  back with one framework. That departs from ADR 0008's "a route resolver fetches", so it was the owner's decision.
  **Owner (2026-12-11): keep the client router**; the budget is tested again at the end of PP7, with every page the phase
  builds. A second lever is the review's: precomputed variants could switch with native radio inputs and CSS and need no
  island (PP7.8).
- **Review.** `public-site-reviewer`: no blocker. Fixed: query parameters bound to page inputs; a failed browser resolver
  blanked the page (above); absolute addresses skipped by the gate, files under 1 KB counted compressed, preloads and CSS
  `@import` not followed, the cold render never compared (the start-up probe now asks for `favicon.ico`); an empty list of
  amounts broke the island; the resolver's comment about not-found answers; `ng-state` and inline hashes now reported; the
  port check now on every interface. Recorded below.
- **Verification.** `npm run build` (all three, then the admin check and the budget: pass), `npm run budget` (82.8%),
  `ng test pantrypress-site` 12/12, `npm run e2e:site` 12/12, `npm run lint` (all three clean), `npx tsc -p e2e-site`,
  Prettier on every file touched, `npm run measure:site`. `npm run format:check` still fails on 64 files in the admin app,
  the library, and `e2e/`, none touched here. The admin CSS budget warning (`block-editor.css`) is pre-existing. No .NET
  change, so no `dotnet` run.
- **Not in it.** The AppHost resource (PP7.2a), contracts (PP7.2b), the real page-data fetch and host forwarding (PP7.13),
  tokens (PP7.4), `server.ts` (PP7.13a), CSP (PP9.6). No two-site test: nothing reads site data; the fake has one page.

*Hand-offs from PP7.2:*

- **End of PP7:** the router stays (owner, 2026-12-11); `npm run budget` is run again over every page PP7 builds, and the
  router comes back to the owner only if a page no longer fits.
- **PP9.6 (a conflict to reconcile):** the event-replay contract's hash moves with the Angular version, and the bootstrap
  call's with the events a page listens to; neither comes from settings, so `public-endpoints.md`'s "generated per site in
  the theme snapshot" cannot hold them alone. Likely: the build and the render supply script and style hashes, the snapshot
  only the integrations' origins. Components with styles will add `<style ng-app-id>` blocks needing `style-src` hashes.
  The budget prints every hash; make it fail on an inline block not on a known list once the list exists.
- **PP7.13a:** a missing page is a failed navigation, which `server.ts` passes to Express's plain 404 (no `Cache-Control`,
  `X-Powered-By`); a page-data source that fails must answer a 5xx with `no-store`, never that path, or the edge could
  cache an outage as "not found".
- **PP7.2b, PP7.6:** `ng-state` carries the whole page data, so a post would send its body and every recipe variant twice.
  Keep everything not interactive in `hydrate never` and transfer only what hydrating components bind; watch the
  reported bytes.
- **PP7.8:** without JavaScript the amount buttons do nothing yet announce `aria-pressed`; say what a reader without
  JavaScript gets (or use radio inputs and CSS, no island). Give each amount a spoken label from page data ("1×" can be
  read as "1 multiplied by"), derive the heading's id from a page-data key (several cards on a page), and style the pressed
  state from tokens (PP7.4a). (Closed at PP7.8: the island stayed, a `<noscript>` says what a reader without JavaScript
  gets, the spoken labels are `recipe-words.ts`'s until page data carries words in the site's language, the controls'
  labels are named under the card's anchor, and the pressed state is the primitive's own accent fill.)
- **PP7.4:** check the four-font rule (rendering.md) beside the budget. **PP8:** attribute chunks per route, or the budget
  counts every lazy route's chunk once there are several. **PP7.5/PP7.14:** golden HTML files (ARCH-005); the budget's
  byte comparison is not one. **PP7.5/PP11:** `index.html`'s fixed `<title>` and `lang` come from page data. **PP19:** no
  CI exists; `npm run build` is the gate until it does.

### PP7.2a SSR server in the AppHost - done

```text
SCOPE: Add pantrypress-site (the Node SSR server built from projects/pantrypress-site) to the AppHost as a
JavaScript app with a reference to PantryPress.Site, health checks, OpenTelemetry, and local *.localhost
routing so {slug}.localhost reaches it.
CONSTRAINT: PP-D08, SITE-009; aspire.md; add-aspire-resource skill.
RESTRICTION: Node holds no secrets beyond the internal service token and, from PP9.3, the edge secret (PP2.14), and
has no SQL, Redis, or blob access.
It forwards the host the reader asked for to the site API - in X-PP-Reader-Host, with the internal service token
(PP7.13; PP2.14) - and never chooses a site itself.
UTILIZATION: add-aspire-resource; aspire-monitoring.
BEHAVIOR: Verify the current Aspire JavaScript hosting API, plan, wait for approval, implement, and show it
healthy in the dashboard.
```

*Delivery note (2026-12-12):*

- **The API, verified.** Aspire 13.6.5's `Aspire.Hosting.JavaScript` (`AddJavaScriptApp`) gives a Node app the OTLP
  variables (gRPC to the dashboard, with its key), `NODE_ENV=development`, and trust of the development certificate. A
  newer Aspire (17.0) exists; upgrading is not this prompt's.
- **Shipped.** `site-ssr` (the Terraform's name), in local Development only like `admin`, so publishing has none (a test).
  - It runs `npm run serve:site:local`, which builds the development configuration into a temporary folder of its own
    and runs the built `server.mjs` with `telemetry/telemetry.mjs` loaded first. That is the server that ships, never
    `ng serve`; only the configuration differs (no optimization, development mode, hosts `localhost` and `*.localhost`).
    A folder per run means a test's AppHost never replaces a running server's files and `npm run budget` never measures
    a development build. An owner file beside each folder names the wrapper and the server; a graceful stop removes the
    folder, and a later start clears one whose processes are gone. **No live reload under Aspire:** restart the resource,
    or use `npm run start:site` outside it.
  - It references `site` alone (`services__site__http__0`, as the Terraform sets), listens on `HOST=127.0.0.1`, waits
    for the migrations and for `admin-installer` - the one `npm install` in `src/web`; Aspire's own `site-ssr-installer`
    starts only by hand - and never for `site`, as the gateway never waits for the API.
  - Its environment is allow-listed by a test: `PORT`, `HOST`, `NODE_ENV`, `NG_CLI_ANALYTICS`, the Site's address, and
    `OTEL_*`. No connection string or PantryPress secret, including inside an expression; Aspire's local dashboard key
    reaches it as it reaches every resource.
  - **Probe:** `GET /_pp/health`, `200 Healthy`, `no-store`, before static files, Angular, and its host check, mapped only
    when `NODE_ENV` is `development` (as ServiceDefaults maps its own). No post or page slug can hold `_`, which settles
    PP0.7's worry that `/health` would shadow a blogger's address. One route, not `/health` and `/alive`.
  - `server.ts` pins `trustProxyHeaders: false`, so `NG_TRUST_PROXY_HEADERS` can never widen it.
  - **OpenTelemetry** (`@opentelemetry/sdk-node` 0.302.0, HTTP and undici instrumentation, OTLP gRPC or protobuf as the
    environment says) is loaded with `node --import`, and does nothing without an endpoint. `reader-privacy.mjs` runs
    first among the span processors and removes the reader's address, User-Agent, the host a client claims (the
    instrumentation reads `X-Forwarded-Host` first), any query or fragment in a URL or an error's text, and any captured
    header. A span keeps the method, path, status, and timing. The server roots its own traces: a reader's `traceparent`
    and `baggage` are never believed, and only W3C trace context goes onward. The exact probe path is not traced. The
    server refuses to start with `OTEL_CONFIG_FILE`, which would replace all of that. ESM loader hooks are not needed and
    not registered.
  - `MigrationServiceTests` holds every project and app to the migration wait as a rule, apart from the tooling Aspire
    hangs beneath them (PP0.8's note). `EphemeralAppHost` drops `site-ssr` unless a test asks for it.
  - `npm run check:site-server` (also at the end of `npm run build`) starts the production server with
    `NG_TRUST_PROXY_HEADERS` set and proves `/_pp/health` is not answered there and a forwarded host changes nothing.
- **Shown healthy.** `aspire start`: every resource healthy, `migrationservice` finished with exit 0, `site-ssr` healthy
  in 24 seconds at `http://localhost:{port}` ("Sites answer at {slug}.localhost"), `site-ssr-installer` not started.
  `apple-pie.localhost` on its port answered 200, and `aspire otel spans site-ssr` showed that request's server span with
  only `http.request.method`, `url.scheme`, `network.protocol.version`, `url.path`, and `http.response.status_code`;
  the health probes left no span. The run was then stopped and its folder removed.
- **Review.** `architecture-reviewer` and `public-site-reviewer`: no blocker. Fixed: `OTEL_CONFIG_FILE` bypassing the
  privacy step; reader trace context and baggage believed and forwarded; User-Agent, claimed host, headers, and error text
  exported; the probe matched by prefix (`/_pp/../pie` went untraced); `NG_TRUST_PROXY_HEADERS` able to trust forwarding
  headers; the server listening on every interface; the owner file naming the wrong process and written after the build;
  the gateway's localhost cookies untested here (the integration test now proves cookies and forwarding headers change no
  byte); the secret test blind to expressions; nothing proving the probe absent in production; stale `PP7.2a` pointers in
  PP7.2's scripts; comments that claimed more than was true. Mutation checks: each privacy rule, the propagator, the exact
  probe path, event scrubbing, the migration-wait rule, and both production checks fail when broken.
- **Verification.** `dotnet build` (0 warnings), `dotnet format --verify-no-changes`, `dotnet test` (6,877 passed;
  one earlier run had a Kestrel reset in `PhotoUploadLimitTests`, untouched here, that passed on the rerun),
  `npm run lint`, `npm test` (with `npm run test:telemetry`, 5), `npm run build` (budget 82.8%, server check), `npm run
  e2e:site` 12/12, `aspire start` as above. `npm audit` reports advisories in `eslint` (cross-spawn) and `@angular/build`
  (css-what, minimatch), none from the new packages; not this prompt's.
- **Not in it.** The page-data call and the internal service token (PP7.13), the neutral 404 and caching (PP7.13a), the
  edge secret (PP9.3), the container (PP19.2).

*Hand-offs from PP7.2a:*

- **PP7.13:** forward the reader's host and the token alone - never `Cookie` (the gateway's localhost cookies reach this
  port), `Forwarded`, `X-Forwarded-*`, `X-PP-Edge`, or `baggage`. Keep the page-data call's errors free of the token.
- **PP7.13a / PP9.3:** edge middleware (the edge-secret check, PSEC-002 headers) goes after `/_pp/health`. Angular logs a
  refused host's whole URL, query included, to stdout - outside the span processor; PP7.13a's `allowedHosts: ['*']` and
  neutral 404 end that path, so check the console then.
- **PP19.2:** the image needs `telemetry/` and the `@opentelemetry/*` packages (they are not bundled into `server.mjs`)
  and must start `node --import ./telemetry/telemetry.mjs`; decide HTTP probes against the Development-only route; leave
  `HOST` unset so the container listens on every address.
- **ServiceDefaults (PP19.2 or its own prompt):** the .NET hosts' ASP.NET Core instrumentation has no matching privacy
  step, so the Site API, which readers reach directly, would export `client.address`, User-Agent, and queries.
- **Lint:** ESLint covers `*.ts` only; the `.mjs` scripts and `telemetry/` are checked by Prettier and tests alone.

### PP7.2b Page-data contracts - done

```text
SCOPE: Define versioned page-data contracts per route type (post, print, home, category, tag, archive, page,
search, error) as .NET ServiceModels with generated TypeScript types for projects/pantrypress-site.
CONSTRAINT: PP-D02, ARCH-004, ARCH-005; api-contract.md.
RESTRICTION: Contracts carry presentation-ready, sanitized data only. No member, account, or draft data, no provider IDs, no
private fields. Type generation is scripted, not hand-copied.
UTILIZATION: api-contract-checker.
BEHAVIOR: Show the contracts with full examples, wait for approval, implement with round-trip tests and a
CI check that the generated types are current.
```

*Delivery note (2026-12-12):* the owner approved the contracts as shown, with the tool project. The review changed a few
shapes before anything stored one, listed under **Review**.

- **Shipped.** Records in `Modules/Rendering/Contracts/PageData/`: `PageDataDocument { schemaVersion, site, page }`, the page
  a union by `kind` - `post`, `print`, `home`, `category`, `tag`, `archive`, `page`, `search`, `error` - with `Head`, `Link`,
  `DateText`, `Duration`, `Image` (one `srcset` per format; the component chooses `sizes`), `PostSummary`, `Pagination`,
  `SiteData`/`ThemeData` (the snapshot's renderer half: attributes, classes, light, dark, and shared tokens, fonts), and the
  `RecipeCard` with every size in every unit system made (½×, 1×, 2×, 3×, then any custom servings the build makes), steps
  per unit system, times, nutrition as entered, and a video by host and id. A post's body is sanitized `html` segments
  between `recipe-card` segments; a site page's has its own union (`html` now; sections and page blocks from PP8.4a/b); the
  home page's sections are `Section` (`post-list` now; PP8.1a adds the library). Nothing carries an internal id, a person,
  a draft, or a provider id. Two C# names differ from the wire's because a contract may not use another module's root type
  names: `SiteData` is written `site`, `CardNutritionFact.UnitText` is written `unit`.
- **`PageDataJson`** writes and reads them, and nothing else does: every property written (null, never left out), each
  union's `kind` first, enums kebab-case or a member's declared name, maps in ordinal key order whatever order they were
  filled in, sanitized HTML and the blogger's characters unescaped. Reading refuses a missing, unknown, repeated, or
  differently cased property, a null where none is allowed (in a list or a map too), an enum spelled any other way, and an
  unknown kind. Both hold what no type can: theme names `data-…` and `--L-`/`--D-`/`--` words, values with none of
  `< > { } ; \` or a control character (they are written into the site root's attributes and a style block), classes as
  words, a card's default variant a real one, a video id of `A-Z a-z 0-9 _ -`.
- **`PageDataSchema`** moved to `Contracts/PageData/`, public, and went to **2**; PP7.1's two pinned names were recomputed by
  hand from their text (the schema-1 values reproduced first as a check).
- **`PantryPress.ContractTypes`** (new project, a build tool, never deployed): `npm run generate:page-data` writes
  `pantrypress-site/src/app/page-data/generated/page-data.ts` - read-only interfaces, literal unions, no TypeScript enum, and
  `PAGE_DATA_SCHEMA_VERSION` - from the serializer's own contract model, and `page-data.examples.ts`, ten whole documents
  exactly as .NET writes them, `as const satisfies` the types. Unsupported shapes are refused (an instant, `object`, a map
  of numbers, a union's member named directly). The folder is outside Prettier and kept LF by `src/web/.gitattributes`.
- **The site** reads the generated types: `PageDataSource` returns a `PageDataDocument`, the fake source serves the post
  example at `/`, the route resolves `document`, and the PP7.2 spike page shows the post's title, excerpt, date, and its
  card's sizes in the default unit system from 1× (no-JS default). PP7.2's `HelloPageData` and `ServingVariant` are gone.
- **Tests.** `Rendering/PageDataContractTests`: every example round-trips to the same bytes, indented or not; its kind is
  first and its schema today's; 18 refusals on reading; refusals on writing (a style-block escape, a null title, a null in a
  list); maps written in ordinal order from any filling; no example holds a GUID or 32-hex value; every union member
  registered, told apart by a kebab kind, and present in an example; every contract type reachable; no property named for
  an id, a person, or a secret; enums spelled as the admin API spells them, `CardUnits` as `RecipePreviewUnits`; the
  generated files current (lines compared alike, so a CRLF checkout never fails it) and generated twice the same; the
  generator's refusals. The site's `page-data.examples.spec.ts` compiles every example against the types. Mutation checks:
  a stale or hand-edited file, an unregistered union member, a stray field and a bad enum in an example (TypeScript), and
  each strict converter removed all fail.
- **Review.** `api-contract-checker`: no blocker. Fixed: custom servings (RCP-004) had no place (`offersServings`,
  `servings`); CRLF checkouts would fail the currency test; theme names and values were unchecked though written into
  attributes and a style block, map order was the builder's alone, and `dropcap` had nowhere to go (`classes`); reading
  allowed other cases and nulls in lists and maps; a declared enum member name was ignored; the card dropped the yield's
  rounding and a step's conversion flag; the default variant and the video id were unchecked; `ErrorPage.Status` was a free
  number (now `reason: 'not-found'`: a failure without page data is never page data); `HomeSection` became `Section`;
  `FontFace` (a DOM name) became `ThemeFont`; `Duration` writes `iso` first like `DateText`; the examples lacked the null
  branches, a logo, `other-amounts`, and a custom size; no value scan. Recorded below.
- **Verification.** `dotnet build` (0 warnings), `dotnet format --verify-no-changes`, `dotnet test` (whole suite), `npm run
  generate:page-data` (no change), `npm run lint`, `npm test`, `npm run build` (budget 83.0%, was 82.8%: the island reads
  the contract), `npm run check:site-server`, `npm run e2e:site` 12/12, Prettier on every file touched.
- **Not in it.** The builder that fills these (PP7.11), the endpoint and storage (PP7.11, PP7.13), the sanitizer (PP7.3),
  JSON-LD (PP7.10), Open Graph beyond its shape (PP8.7).

*Hand-offs from PP7.2b:*

- **Owner, before PP7.8 and PP7.11 - the size of a card.** Every variant carries every line in full: 4 fixed sizes x 3 unit
  systems is 12 copies of the ingredient list, and each custom serving adds 3 more (PP4.7 suggested servings 1 to the larger
  of 12 and three times the yield: up to about 120 variants, thousands of lines on a long recipe). The example post's
  page data is already 16,757 bytes in `ng-state`. Decide how many custom servings to make, and whether a later schema
  factors lines (one line, a text per variant).
- **PP7.6 / PP7.8 (`ng-state`):** the resolver still transfers the whole document. Transfer only what a hydrating island
  binds - a card's variants and steps, keyed by its anchor - and leave the rest to `hydrate never`.
- **PP7.11:** a schema bump reaches a site only when it is rebuilt, so a bump owes a backfill that rebuilds every live
  site (as `MediaDerivatives.SpecVersion` owes one). The version identity must also hold `madeWithPantryPress` (an
  entitlement), `origin`, `navigation`, and the logo, beside PP7.1's list. Extract a video's id from its stored address
  (watch, `youtu.be`, `/shorts/`, Vimeo) and leave a card with none when none is found. Choose the custom servings (above).
  The default variant is 1x as written until PP11 adds a unit-system setting.
- **PP7.13 / PP7.13a:** generate the endpoint's own answers (redirect, coming soon, not found) with this tool rather than by
  hand. The SSR server compares `schemaVersion` with `PAGE_DATA_SCHEMA_VERSION` and answers a mismatch with a 5xx and
  `no-store`, never an empty page; decide the deploy order (Worker and SSR) so neither meets a kind it lacks. A failure to
  get page data is the SSR server's own neutral page, never `ErrorPage`.
- **PP7.3 / PP7.6:** body photos and videos are inside `html`, so their `srcset`, `sizes`, lazy loading, and
  `fetchpriority` (RND-006) are written by the .NET block renderer, not the image component.
- **Fields later prompts add, each with a schema bump:** the snapshot's text and section settings (`jumpLabel`, monogram,
  announcement, sign-off, newsletter words, post modules; PP7.6, PP11), spoken size and unit labels (PP7.8), the pinnable
  image and Open Graph details (PP8.7), nested menus (PP8.6), favicon, feed links, and verification tags (PP8.8, PP8.12,
  PP11), numbered page links (PP8.3), step images (RCP-001), and the search and 404 pages' helpful links (PP8.11, PP8.13).

### PP7.3 HTML sanitizer - done

```text
SCOPE: Add an allow-list block-to-HTML renderer and sanitizer in .NET per RND-002, applied when page data is built, with a
documented tag, attribute, and URL scheme allow-list. SSR inserts only already-sanitized HTML.
CONSTRAINT: RND-002; rendering.md.
RESTRICTION: Use a maintained library; verify its current version. No inline handlers, javascript: or data:
URLs except data:image in an allow-list, no iframes except allow-listed video hosts (DECIDE).
BEHAVIOR: Plan, wait for approval, implement with an XSS corpus test suite.
```

*Delivery note (2026-12-12):* the owner approved the plan as shown and closed the DECIDE on the default: YouTube and Vimeo,
through `https://www.youtube-nocookie.com/embed/{id}` and `https://player.vimeo.com/video/{id}?dnt=1`, and no `data:`
address at all. The two reviews changed a few details before anything shipped, listed under **Review**.

- **Shipped.** In Rendering's `Business/`, all `internal` (PP7.11 reaches them from inside Domain):
  - `BlockHtmlRenderer` turns a post's `BlockDocument` into HTML parts split at its recipe cards
    (`RenderedHtml`, `RenderedRecipeCard` with `recipe-1`, `recipe-2`, …) and reports photos it had no files for.
    - Words are encoded exactly as the sanitizer's writer encodes them.
    - Marks nest `a` > `strong` > `em`, and runs that share one address are one link.
    - Empty paragraphs, headings, quotes, callouts and galleries are left out.
    - A callout opens with its label as text (`<p><strong>Tip</strong></p>`), in the site's words (`CalloutLabels`, English
      by default).
    - Photos are `figure` > `picture` with AVIF and WebP sources and a JPEG `srcset`, width, height and the post's alt
      text. All are lazy, except that with no featured image the body's first photo, if it is among the first three
      blocks shown, loads first (`fetchpriority="high"`).
    - A video is a lazy, sandboxed frame from `VideoEmbeds`; an id no embed can take is thrown as a bug.
  - `BodyHtmlSanitizer` wraps HtmlSanitizer 11.0.88 (mganss, MIT, AngleSharp 1.11.1; no advisories). It starts from
    `HtmlSanitizerOptions.Empty()` and adds a pass of its own that holds each attribute to its tag's rule (`BodyHtmlAllowList`,
    documented in `rendering.md`). It removes a frame that lacks any of its restrictions and any id the page or a card keeps
    (`BodyAnchors.IsReserved`).
  - `SanitizedHtml` has only a private constructor, and its one maker runs the library.
  - `BodyAnchors` makes heading ids from a fixed Latin table, never the operating system's normalization. It never gives a
    heading `ShellIds` (the page's ids and the allow-listed scripts' globals) or the `recipe-N…` family.
- **The site.** `page-data/body-html.ts` (`ppsBodyHtml`) is the one place HTML is inserted, and only a page-data segment.
  - It sets `innerHTML` through `Renderer2`. Binding `[innerHTML]` would strip the frame and the photo attributes, and
    would put Angular's sanitizer into every page's bundle: 87.3% of the budget, against 83.9% this way (83.0% before).
  - When it hydrates, it keeps what the server rendered.
  - ESLint refuses `bypassSecurityTrust*`, `innerHTML`, `outerHTML`, `insertAdjacentHTML`, `setHTMLUnsafe`,
    `parseHTMLUnsafe`, `createContextualFragment`, `DOMParser` and `srcdoc` anywhere else.
  - The PP7.2 test page renders the example post's segments, and the example's tip now carries its label (regenerated).
- **Tests.**
  - `Rendering/BlockHtmlRendererTests`:
    - every block written exactly;
    - the sanitizer changes no byte of what the renderer writes, over seven bodies;
    - words that look like markup stay words;
    - a CsCheck property (2,000 samples) that any words come back exactly;
    - heading ids, reserved ids and card anchors;
    - the opening-photo rule, merged links, callout labels, missing photos;
    - builder bugs throw.
  - `Rendering/BodyHtmlSanitizerTests`:
    - the XSS corpus (`Corpus/xss-payloads.txt`, 192 payloads from OWASP, PortSwigger and published mutation-XSS bypasses)
      comes out holding only the documented tags, attributes and addresses, and unchanged when sanitized again;
    - known payloads come out as expected;
    - every value rule is tested at its edges;
    - the thread-safety and boundary checks:
      - many threads give the same output;
      - the code matches the documented table;
      - only the sanitizer names the library;
      - `SanitizedHtml`'s constructor is private;
      - nothing makes an HTML segment yet;
      - the examples' HTML could ship.
  - On the site:
    - the directive's spec, the hydration case included;
    - e2e checks that the server's response holds the segment's bytes.
  - Mutation checks. Each of these was made deliberately, and the tests caught each one:
    - turning off the per-tag pass (56 failures);
    - leaving `<` unencoded (4);
    - each of four lint leaks.
- **Review.** `architecture-reviewer` and `public-site-reviewer`: no blocker and no working bypass. Fixed:
  - Holes in the `SanitizedHtml` guarantee: the source scan is now a private constructor.
  - The public surface, now `internal`.
  - A frame stripped of its sandbox but kept: it is now removed.
  - The video address, which was not encoded or checked.
  - `<aside>` labelled only by a class (WCAG 1.3.1).
  - Two links to one address side by side.
  - A lazy opening photo after a short intro or in an opening gallery.
  - Reserved ids that the sanitizer did not hold.
  - Script globals an id could stand in for (`adsbygoogle` and others).
  - A heading "Recipe" looping until the counter overflowed (found by the tests).
  - Alt text holding `&{` lost whole: the library refuses that value as an old Netscape script entity. Found by the property
    test in the full run. `alt` and `title` now keep their words.
  - Normalization that differed between operating systems.
  - The directive rewriting server HTML on hydration.
  - Lint gaps.
  - `decoding="async"`, dropped: the Business purity scan reads the word, and the hint is minor.
- **Verification.**
  - `dotnet build`: 0 warnings.
  - `dotnet format --verify-no-changes`: clean.
  - `dotnet test`: 7,274 of 7,274 (an earlier full run timed out once in `AdminAppTests` under load, untouched here; it passes alone and in the rerun).
  - `npm run lint`: clean.
  - `npm test`: 193, 1,010, 19 and telemetry 5.
  - `npm run build`: budget 83.9% and the server check.
  - `npm run e2e:site`: 15 of 15.
  - `npm run generate:page-data`: the example regenerated.
  - `dotnet list package --vulnerable`: none.
- **Not in it.**
  - The builder that calls it (PP7.11).
  - Site pages' section and page blocks (PP10).
  - The feed's version (PP8.12).
  - The CSP's `frame-src` (PP9).
  - Affiliate `rel` (MON-003).

*Hand-offs from PP7.3:*

- **PP7.11:**
  - Make each `HtmlSegment` only from `RenderedHtml.Html.Value`, in one file. Add that file to
    `Nothing_makes_an_html_segment_of_page_data_yet`, renamed to say it is the one.
  - Pass `BodyPhoto` paths under `/media/`, and `CalloutLabels` in the site's language.
  - Log `MissingPhotos`.
  - Any change to the renderer's or sanitizer's bytes (the allow-list, the renderer, an HtmlSanitizer or AngleSharp update)
    comes with a `PageDataSchema.Version` bump and its rebuild of every site.
  - The two-site test for the build belongs here.
- **PP7.5 / PP7.6:**
  - The shell and the post page take their ids from `BodyAnchors.ShellIds`; mirror the list into TypeScript (generated, or
    tested against the templates).
  - Replace `PhotoSizes` and `GalleryPhotoSizes` with the layout's column.
  - Size `figure.video iframe` in CSS (no width or height is written).
  - Style `aside > p:first-child strong` as the label.
  - Put the body in an `article` inside `hydrate never`.
- **PP7.7:** a card may name anchors under its own (`recipe-1-steps`); headings never take them.
- **PP9:** the per-site CSP needs `frame-src https://www.youtube-nocookie.com https://player.vimeo.com` and `img-src 'self'`
  for `/media/`.
- **PP15 (MON-003):** affiliate links need `rel="sponsored nofollow"`. Add `rel` to `a` with exactly that value, here and in
  `rendering.md`, with a schema bump.
- **PP17 / PP18:**
  - Imported HTML maps into blocks. `BodyHtmlSanitizer.Sanitize` is the gate for anything kept as HTML, and it drops
    everything inside a refused tag (`div` included).
  - A template `[innerHTML]` binding is not linted. Angular would sanitize it, and the budget check would see its cost.

### PP7.4 Theme token sets - done

```text
SCOPE: Add the @pantrypress/ui/themes entry point with the token contract from customization spec section 4:
light (--L-*) and dark (--D-*) color tokens, shared tokens (fonts, weights, base size, heading scale, radius,
image radius, measure), mode resolution for auto, light, and dark, and the Market preset's values as defaults.
CONSTRAINT: PP-D07, PP-D08, PP-D17, THM-003, THM-007; design-system.md; add-theme-component skill.
RESTRICTION: No CSS framework. No remote fonts. Tokens are the only place colors live. No per-theme component
forks: later presets are values, not code. SSR-safe only.
BEHAVIOR: Plan, wait for approval, implement with a contrast check test and a library build.
```

*Delivery note (2026-12-22):* the owner approved the plan as shown. Market is the Studio preset (spec 7.3, white tone),
not 7.1's v1 theme, which is also what the Studio mockup's defaults show. Spec 5.4 is amended: dark `accent` and
`accent-text` must clear `surface` as well as `bg`. Font files stay with PP11.3, and the budget now enforces the
four-font rule. The two reviews added screen-only dark modes, the focus-ring rule, and a tighter font count, listed under
**Review**.

- **Shipped.**
  - **`@pantrypress/ui/themes`'s token sheet:** `themes/src/styles/tokens.css`. The site's build loads it before its own
    styles, and the package ships it as `@pantrypress/ui/themes/tokens.css`.
    - The defaults sit in `:where(.site)`, which has zero specificity, so a snapshot always wins (PP11.5): inline, or in
      a style block before or after the sheet. They are the 10 color roles of spec 4.1 as `--L-*`/`--D-*` pairs, and
      the 9 shared tokens of 4.2.
    - Market's colors are spec 5.4's math (as amended) on brand `#2f6b3a`, highlight `#f2c94c` and the white tone.
      Light `accent` and `accent-text` are `#2f6b3a`. Dark `accent` is `#447a4e` and dark `accent-text` is `#63906b`.
      `accent-ink` is white in both modes, and `hl-ink` is `#141414`.
    - Market's shared tokens: Bricolage Grotesque over `system-ui`, Literata over Georgia, weight 800, tracking
      `-0.02em`, 17px base, heading scale 1, radius and photo radius 10px, measure 720px.
    - Mode: `.site` is light. `.site[data-mode='dark']` is dark. Under `prefers-color-scheme: dark`, auto and no
      attribute are dark. An unknown value is light. `color-scheme` follows every mode.
    - Dark and auto hold only on `screen`, so a printed page is light. A printer drops backgrounds and would otherwise
      put dark mode's light words on white paper (CUS-STD-12).
  - **The contract's names:** `THEME_COLOR_ROLES` and `THEME_SHARED_TOKENS`, exported from `@pantrypress/ui/themes`.
  - **The four-font rule:** `npm run budget` fails a page that can load more than 4 font files or a font from another
    origin.
    - It counts every `@font-face` address in the page's inline styles and in the sheets it reaches (`@import`
      included, from inline styles too), and every font the document preloads or prefetches. The counting is
      `scripts/font-files.mjs`.
    - It refuses a face declared in a script chunk.
    - Today: 0.
  - **Test helpers:** `contrast.ts` (now with spec 5.3's `mix`, `towards` and `inkOn`) and the admin spec's
    literal-color detector moved to `projects/pantrypress-ui/testing/`. They are shared by both token specs and never
    packaged. `ng test pantrypress-ui` now includes `themes/` specs; it ran none before.
- **Measured (RND-007).** 84.5% of the budget, was 83.9%. The sheet is 1.5 KB raw and about 510 bytes gzip, an
  external stylesheet with no inline block.
- **Tests.**
  - **`themes/src/styles/tokens.spec.ts`** (22):
    - the sheet declares exactly the contract, its defaults only in `:where(.site)`, every value an opaque lower-case
      hex;
    - every role and `color-scheme` switch in light, dark and auto;
    - the exact rule list, both media preludes, and a printed page light;
    - dark and auto come after light;
    - every role is measured or exempt with a reason (`line`, `hl`);
    - WCAG AA in both modes: `ink`, `muted` and `accent-text` at 4.5:1 on `bg` and `surface`; `accent` at 3:1 on both;
      `accent-ink` and `hl-ink` at 4.5:1 on their fills;
    - the defaults equal what the amended 5.4 derives from Market's inputs, and Market's shared tokens are exact;
    - no literal color outside the light and dark values, in the sheet or in any `themes/` or site source (the generated
      page data excepted);
    - no font or import;
    - the 5.3 steps themselves, including the unamended derivation's `#598961` failing on `surface`.
  - **The site's `theme-tokens.spec.ts`** (20): every page-data example names exactly the contract's tokens and a mode
    the sheet resolves.
  - **`e2e-site/theme-tokens.e2e.ts`** (16 in each of Chromium, Firefox and WebKit, on the sheet the server sends):
    - every mode under each reader preference, a missing attribute, and an unknown value;
    - dark and auto printed light;
    - a snapshot winning inline and from a style block on either side;
    - nothing leaking outside `.site`.
  - **`scripts/font-files.test.mjs`** (5), in the new `npm run test:scripts`, run by `npm test`.
  - **Mutation checks:**
    - each of these fails a named test:
      - dark `accent-text` as unamended 5.4 (`#598961`);
      - the defaults on `.site`;
      - auto losing the no-attribute case;
      - an extra token;
      - dark outside its screen query;
    - the defaults on `.site` also fail the browser test with the snapshot block before the sheet;
    - the budget catches five faces, a remote face, and a face in a component's styles.
- **Review.** `public-site-reviewer` and `design-review` found no defect in the shipped values or cascade.
  - **Fixed in this change:**
    - The spec contradicted the decision. 5.3 and 5.4 now have the amendment. 4.1 has `line` as decoration, `hl` read
      only with its ink, and `accent-text` on both grounds. 4.3 records the as-built mode rules. The decision log has
      its row.
    - The focus ring is drawn in the ink of what it sits on, never `accent-text` on an accent fill (1:1 in light mode).
      This is in `design-system.md` and the spec's comment.
    - Dark mode no longer carries into print.
    - The font count followed neither inline `@import` nor prefetches, and was blind to faces in script.
    - The stale site `styles.css` comment.
    - The e2e test's handling of an absolute stylesheet address.
  - **Recorded below,** the rest.
- **Verification.**
  - `ng build pantrypress-ui`: the sheet is in `dist` and the export map.
  - `npm run lint`: all three clean.
  - `npm test`: 215, 1,010 and 39, telemetry 5, scripts 5.
  - `npm run build`: budget 84.5%, fonts 0, the server check.
  - `npm run e2e:site`: 63 of 63.
  - Prettier on every file touched.
  - No .NET change, so no `dotnet` run. The admin `block-editor.css` budget warning predates this change.
- **Not in it.**
  - Font files and `@font-face` (PP11.3).
  - Writing a snapshot onto the root (PP11.5).
  - The `.site` root and its container (PP7.5).
  - Primitives (PP7.4a).
  - The other tones' tests (PP11.2).
  - The page-data example's invented palette, labelled `market`, was left alone for PP11.5's goldens.
  - No two-site test: nothing reads site data.

*Hand-offs from PP7.4:*

- **PP7.4a:**
  - **Focus ring:** draw it as an offset `outline` in the ink of what it sits on. Add ring pairs to the spec if a
    primitive meets a fill the contract does not list.
  - **Controls:** a control's boundary is `muted` or `accent`, never `line` (1.30:1 on white).
  - **Links:** underline links in running text. `accent-text` against `ink` is 2.67:1 in light mode, under the 3:1 that
    color alone needs (WCAG 1.4.1).
  - **Literal-color guard:** it checks named colors only in `.css`, so `style="color:red"` in a template or a
    component's inline `styles` gets through. Its hex pattern also matches fragment links such as `#feed`. Tighten it
    before component styles arrive.
- **Owner, before PP7.4a / PP11.7 / PP7.7:**
  - The guard refuses `color-mix(`, but spec 9's grain and gingham, 12's index card (`accent` at 16%, `hl` at 70%, a
    "red" rule) and magazine shadow, and 11's overlay scrim (`rgba(10,8,6,0.78)` with white words) need mixes or literal
    colors.
  - Default proposal: allow `color-mix(in srgb, var(--<role>) N%, transparent)` alone. Make the scrim and the red rule
    fixed shared tokens, or roles.
- **PP7.5:**
  - `color-scheme` on `.site` does not reach the canvas or the scrollbar. Write `<meta name="color-scheme">` for the
    mode, or make `<body>` the root.
  - Spec 6.3's 16px base under 560px needs an element below the container, since a container query cannot restyle its
    container.
- **PP11.5 and PP9.6 (CSP):** the hash-based `style-src` refuses a `style=""` attribute unless it also has
  `'unsafe-hashes'` and that attribute's hash. Spec 3.3's inline light and shared tokens would then be dropped silently,
  and every site would render as Market.
  - Write all three token sets into the one generated `<style>` block on `.site`: one hash per snapshot, no attribute.
  - Declare the tokens on `.site` itself. A value inherited from a wrapper loses to the defaults.
  - Write only the contract's names, with values validated by form: colors `#rrggbb`, sizes in their ranges, stacks from
    the registry. Page data types them as `Record<string, string>`.
  - Test it under the real policy.
- **PP11.2:** test every tone of 5.2 (only white is tested here) and implement the amended `towards` over both grounds.
- **PP11.3:**
  - Market's registry weights are five files (Bricolage 500, 700 and 800; Literata 400 and 600). A page may declare at
    most four, so choose what a page declares.
  - Settle CUS-STD-06's "at most 2 families" against Caveat as a third face.
  - The budget does not check families or WOFF2.
  - The site build's `optimization.fonts: true` inlines only Google Fonts, which are banned; it could be turned off.
- **PP12:** rating stars in `hl` are 1.59:1 on white. Give them an outline that is measured.

### PP7.4a Reader primitives - done

```text
SCOPE: Add SSR-safe reader primitives to @pantrypress/ui/themes: button, link, responsive image, card, tag chip,
pagination, form field, and notice, each themeable through tokens only.
CONSTRAINT: THM-002, THM-003, RND-006, RND-007; add-theme-component.
RESTRICTION: No hydration inside primitives. Never import admin-only components. Within the performance budget.
BEHAVIOR: Plan, wait for approval, implement with golden, axe, and budget tests.
```

*Delivery note (2026-12-22):* the owner approved the plan as shown: one external sheet, the `ppr` prefix, golden files
written once and never rewritten, and errors in ink and words. The two reviews changed how the primitives behave on a
fill and how buttons take the later design options, listed under **Review**. One departure from the plan: the notice is a
box, not an `<aside>`, so many on a page never crowd the landmarks.

- **Shipped.** Eight primitives in `@pantrypress/ui/themes` (`themes/src/primitives/`):
  - **Directives on the browser's own element:**
    - `button[pprButton]` and `a[pprButton]`: primary or secondary (the default), `type="button"` unless set. A toggle
      follows `aria-pressed`, the pressed state PP7.2 handed here.
    - `a[pprLink]`: always underlined.
    - `a[pprChip]`.
    - `input[pprInput]` and `textarea[pprInput]`: text-like inputs only, never a checkbox or radio.
  - **Components:**
    - `ppr-image`: `<picture>` with AVIF, then WebP, then the JPEG on the `<img>`. Width and height are always written,
      `sizes` is the caller's, it is lazy unless `priority` (then `fetchpriority="high"`), and `alt=""` is kept.
    - `ppr-card`: one `<article>`. The heading, at the caller's level, is the only link, stretched over the card. The
      photo is shown above the heading and read after it. Other links and controls in the card stay usable.
    - `ppr-pagination`: a labelled `nav` with `rel` links and "Page n of m". It shows nothing for one page, and its
      words have English defaults.
    - `ppr-field`: the caller's id, then the label, hint, error and control. `aria-describedby` is written in that
      order, with `aria-invalid`, ids `{id}--hint` and `{id}--error`, and "(required)" shown but not spoken.
    - `ppr-notice`: default or highlight. Inside a highlight notice, everything takes the highlight's ink.
  - **All of them:** none listens to anything or carries styles (`ViewEncapsulation.None`), and no page holds an inline
    style. Page data's `Image` and `Pagination` fit their inputs with no mapping (checked at compile time).
  - **The sheet:** `themes/src/styles/reader.css`, loaded after the tokens and shipped as
    `@pantrypress/ui/themes/reader.css`.
    - It reads only the contract's tokens, plus three hooks a fill context sets to a role: `--ring`, `--link` and
      `--quiet`. Primary words inherit their color.
    - The focus ring is `2px solid var(--ring, var(--accent-text))` with an offset. A card's ring goes round the whole
      card where `:has()` exists, else round its link.
    - Hover is decoration only.
    - Disabled controls have a state.
    - Forced colors keep a pressed toggle's edge.
    - Option and state selectors sit in `:where()`, so `data-btn` (PP11.7) wins by value. Spec 9 now records that
      secondary looks the same in every button style.
  - ESLint holds the `ppr` prefix in `themes/`, and `.gitattributes` keeps the golden files LF.
  - `testing/literal-colors.ts` (`hasLiteralColor`, `styleTextOf`) now finds named colors in templates' `style`,
    `[style]`, `[style.x]` and `[ngStyle]` (host bindings too), in SVG color attributes, and in every string of
    `styles`. It no longer reads `#fragment` links or `&#215;` as hex. Both token specs use it, and the admin app is
    clean under it.
- **Measured (RND-007).** 85.7% of the budget, was 84.5%. The site's built sheet is 6,066 bytes raw and 1,779 gzip,
  tokens included. The primitives' script is tree-shaken out until a page uses one, so PP7.5 counts it first.
- **Tests.**
  - **Goldens (`golden.spec.ts`):** 21 states rendered on the server (`renderApplication`), each compared with
    `golden/<state>.html`.
    - A missing file is written and fails; nothing rewrites one; a file for a state that is gone fails.
    - The same bytes come out twice.
    - No script, style, event attribute, `_ng*` or `ng-reflect` appears.
    - Field ids, empty pagination, and image order and loading are each checked directly.
    - States: three buttons, link, chip, three images, two cards, three paginations, four fields, four notices
      (including a field, buttons, chip and pagination inside the highlight).
  - **`primitives.spec.ts`:**
    - all seven files present;
    - nothing listens: outputs, host or template listeners in either quote, `Renderer2`, `listen(`, `fromEvent`,
      render hooks, `effect(`, `@defer`;
    - no component styles;
    - the sheet reads only contract tokens and the three hooks, and sets the hooks only to roles;
    - every ring is the one rule;
    - tokens and sheet together under 3,000 bytes gzip (1,820).
  - **The themes token spec:** the literal-color guard's own cases.
  - **Site `reader-primitives.spec.ts`:** page data's types fit, and its examples' photos and pages are well formed.
  - **`e2e-site/reader-primitives.e2e.ts`** (15 in each of Chromium, Firefox and WebKit), every golden file on one page
    with the stylesheet the server sends:
    - axe (WCAG 2.2 AA) on `bg` and on `surface`, in light and dark;
    - no overflow at 360, 600, 900 and 1280px;
    - Tab reaches every control once, in reading order (Chromium and Firefox; WebKit keeps links out of the tab order);
    - every focused control shows a 2px solid ring in the color its context names.
  - **Mutation checks:**
    - each of these fails a named test:
      - a hint in the border color (axe);
      - the chip's ring and the image's `max-width` removed (focus test, and overflow at three widths);
      - the highlight's `--link`, `--ring` or `--quiet` removed (axe, or the ring color);
      - a label changed (golden);
      - a host listener (the scan);
    - no golden was rewritten by a mismatch.
- **Review.** `design-review` and `public-site-reviewer`: no blocker. Fixed:
  - **On a fill:** text fixed to `ink`/`muted` failed on the highlight and would on the signup band. Words now inherit,
    `--quiet` carries secondary words and boundaries, and there is a golden of controls inside a highlight notice.
  - **Buttons:** spec 9's outline style made primary and secondary look alike, and its selectors fought on source
    order. Secondary is now quiet in every style, selectors use `:where()`, and the decision is in spec 9.
  - **The chip:** it had no boundary; it now has one in `muted`, with radius `--r`.
  - **Pressed state:** it was shown by fill alone and applied to links.
  - **Field:**
    - the error weight was one the registry does not load (now 600);
    - "(required)" was spoken twice;
    - checkboxes were accepted;
    - placeholders were faint in Firefox;
    - two fields' ids could collide;
    - `pprInput` outside a field gave no clear error.
  - **Pagination:** a status that moved between pages, and short tap targets; the label "Pages", which clashes with the
    product's site pages.
  - **Card:** its overlay covered controls; its ring went missing without `:has()`.
  - **Notice:** its bar bent at large radii; `role="status"` is documented for islands.
  - **Disabled:** controls had no state.
  - **Tests:** the listener scan's gaps; no check of the ring's color; the literal-color guard's misses; a golden
    extractor a `<section>` could cut short; the budget comment.
- **Verification.**
  - `ng build pantrypress-ui`: `reader.css` is in `dist` and the export map.
  - `npm run lint`: all three clean.
  - `npm test`: 231, 1,010 and 41, telemetry 5, scripts 5.
  - `npm run build`: budget 85.7%, fonts 0, the server check.
  - `npm run e2e:site`: 108 of 108.
  - Prettier on every file touched.
  - No .NET change, so no `dotnet` run.
- **Not in it.**
  - Using the primitives on a page (PP7.5 onward).
  - `data-btn` values (PP11.7).
  - The fill contexts beyond the highlight notice (PP11.8's banner header, ENG-005's signup band).
  - A search field (PP8.11).
  - A checkbox (with its form).
  - The servings group's segmented look (PP7.8).
  - No two-site test: nothing reads site data.

*Hand-offs from PP7.4a:*

- **PP7.5:**
  - The first page to use a primitive, so `npm run budget` counts their script; about 14.3 KB is left.
  - THM-003's manual keyboard and screen-reader pass starts here.
  - Set the root's words, background and body face as the e2e's page does, and carry `--base` and `line-height: 1.65`.
- **PP7.8:** the amounts are `button[pprButton]` toggles with `aria-pressed`. Group them as one segmented control
  (shared border, `pill` from `data-btn`), with spoken labels.
- **PP11.7:**
  - Add `data-btn` as `.site[data-btn=…] .ppr-button` values for primary and the chip.
  - Under `shadow`, mirror the offset for `dir="rtl"` if it should follow reading direction.
- **PP11.8 / ENG-005 (fill contexts):** the banner header and signup band set `--ring`, `--link` and `--quiet` to their
  ink (`accent-ink`), as the highlight notice does, and a golden of each with a field and buttons inside. A primary
  button's accent fill on a fill has no contrast floor (its words identify it), so prefer the inverted button there
  (spec 9).
- **PP12 / ENG-005 / ENG-007 (forms):**
  - Forms answer in their own words, so they set `novalidate`.
  - An island's answer is a `ppr-notice role="status"`.
  - A consent checkbox needs a checkbox primitive.
  - A list sorted other than by date passes pagination words of its own.
- **PP8 / PP11.9 (photos):** a card grid of mixed shapes is ragged, and a hero crops around the focal point. No `style`
  attribute can carry `object-position` under the hash-based CSP, so make server crops or bucketed `data-*` values.

### PP7.5 Base layout shell (Market preset) - done

```text
SCOPE: Implement the shared layout shell with the Market preset (split header, right sidebar): header,
navigation, main, footer with the "Made with PantryPress" badge slot, skip link, landmarks, and the site root
as a container-query container carrying data-* attributes.
CONSTRAINT: THM-001, THM-003, THM-007; add-theme-component skill.
RESTRICTION: Semantic HTML first. The shell never hydrates.
UTILIZATION: add-theme-component; public-site-reviewer.
BEHAVIOR: Plan, wait for approval, implement with golden and axe tests.
```

*Delivery note (2026-12-23):* the owner approved the plan and its five defaults:
- the badge links to `https://pantrypress.app/`;
- no mark or logo yet (PP11.6);
- a place for the sidebar, with no widgets in it;
- no copyright line, since page data has no year;
- fixed English words.

The reviews changed four things, listed under **Review**:
- the document lost its `<base>`;
- the sidebar follows `data-layout`;
- menus allow only safe addresses;
- long words wrap.

One departure from the restriction: "the shell never hydrates" holds for the header and footer, which are `hydrate never`. The frame's root, though, is ordinary component code that hydrates, because the page's islands sit inside it and a `hydrate never` parent would stop them waking. It has no behaviour in the browser: on hydration it writes the same title, language and color scheme again.

- **Shipped.** The site's frame, in `projects/pantrypress-site/src/app/shell/`:
  - **`SiteShell` (`pps-site-shell`), which every page wraps its content in:**
    - **The root:** `.site`, the container every layout query reads (`container: site / inline-size`).
      - **Attributes:** the nine option attributes `design-system.md` lists, each only when its value is kebab-case words (`siteAttributes`). Any other name or value is dropped: an event handler, a style, and the v1 `data-fonts` and `data-theme-name`.
    - **Skip link:** first, "Skip to content" to `#main`, out of sight until focused.
    - **Body:** `<main id="main">` holds the page. The page's `<aside ppsSidebar>` (`SiteSidebar`, labelled "Sidebar") sits beside `main`, never inside it.
    - **Head:** the document's `<title>` from the page's head, `<html lang>` from the site's locale (only in a language tag's form), and a `color-scheme` meta read from the mode as the token sheet reads it. They are written through the document itself, not Angular's `Title` and `Meta`: importing those split `main` into a worse-compressing shared chunk, about 5 KB.
  - **`SiteHeader`:** the split style.
    - The site's name links home, with the tagline below and outside the link.
    - The header menu is a `nav` labelled "Site". Under a 560px container the menu takes its own line.
  - **`SiteFooter`:**
    - the site's name, so the landmark is never empty;
    - the footer menu, a `nav` labelled "Footer";
    - "Made with PantryPress" while page data's `madeWithPantryPress` is true.
  - **Both menus (`menuLinks`):** a link is written only to a site path (`/…`, never `//` or `/\`) or an absolute `https:`, `http:` or `mailto:` address in printable ASCII with no user name. Any other item is dropped, and a menu with nothing left writes no `nav`. The header and footer are `@defer (hydrate never)`: their chunks are never fetched (tested).
  - **Words:** the frame's fixed English words (skip link, badge) carry `lang="en"` on a site in another language.
  - **The only id it writes is `main`.** A spec reads `BodyAnchors.ShellIds` from the C# source and checks every id the frame writes against it.
  - **`shell.css`**, loaded after the token and primitive sheets, with no component styles:
    - **Reads:** only the contract's tokens and the fill hooks (`--quiet`, `--ring`), and sets none.
    - **Root:** background, words, body face, `--base` and line height 1.65. The page fills the window, with the footer at its foot.
    - **Narrow root:** under a 560px container (spec 6.3) text is `min(var(--base), 16px)`. That rule sits on `.pps-frame`, since a container cannot restyle itself.
    - **Headings:** take the display face at zero specificity.
    - **Focus:** one ring, 2px in `--ring`, falling back to `accent-text`.
    - **Header and footer:** solid `bg`, so a texture never sits under their words (spec 9).
    - **Sizes and wrapping:**
      - menu items are body face 600 at 0.875em, because Bricolage has no 600 and this adds no font file;
      - the tagline and footer words never drop below 13px;
      - every word from page data may break anywhere.
    - **The sidebar's place (spec 11):** set by `data-layout`.
      - At 860px or more it is right (also what no attribute means), left, or hidden (`single`); under 860px it comes after the page.
      - Chosen with `:has()`, so the frame ships no query or class-binding code; without `:has()` it comes after the page.
  - **No `<base>`:** the document has none. A fragment link resolves against the base, so `#main` led every page but `/` to the home page. The router's base is `APP_BASE_HREF`, and the build names its files from the root (`deployUrl: "/"`). The favicon is `/favicon.ico`. `rendering.md` records the rule for PP7.6's jump-to-recipe and every later anchor.
  - **The spike page:**
    - it now sits inside the frame and gives up its own `main`;
    - it answers at `/lemon-tart` too, through a second route and fake path, so the browser runs see a page off the root;
    - PP7.13a replaces both.
- **Measured (RND-007).** 90.0% of the budget, up from 85.7%.
  - **The sheet:** about 600 bytes gzip. The site's whole stylesheet is 2.4 KB, tokens included.
  - **The script:** about 3.7 KB. It is the frame's code plus the header and footer chunks, which never load but are counted as on demand.
  - **What is left:** about 10 KB for PP7.6 to PP7.8 and the islands.
- **Tests.**
  - **Golden files (`shell/golden.spec.ts`):** 13 states, each its own server render with hydration on, so adding one never renumbers another. They are written once, never rewritten, kept LF, and left out of Prettier, as PP7.4a's now are too.
    - **States:**
      - full, sidebar, sidebar left, sidebar single;
      - no tagline, no menus, no badge;
      - words escaped (the title too), links refused, long words;
      - another language, attributes filtered.
    - **Checks:**
      - the same bytes twice;
      - no script, style or event attribute;
      - ids on `ShellIds`;
      - landmarks in order with the skip link first;
      - the head's title, language and color scheme, with the title's markup escaped.
  - **`shell-css.spec.ts`:**
    - tokens only, and no custom property set;
    - one ring rule, covering every link class the frame writes;
    - container queries on `site` only, no `@media`;
    - under 1,500 bytes gzip.
  - **`site-attributes.spec.ts`:**
    - the list equals `design-system.md`'s;
    - values are filtered, and nothing is read from the prototype;
    - color scheme, language, and the fixed words' language.
  - **`e2e-site/site-shell.e2e.ts`** (Chromium, Firefox, WebKit):
    - **The real page:**
      - framed without JavaScript;
      - the header and footer's chunks never fetched, and no error;
      - the skip link moves the next stop into `main`, and stays on its own page at `/lemon-tart/` (no JS) and `/lemon-tart` (JS, where the island still wakes);
      - Tab order;
      - axe and no overflow at 320, 360, 600, 900 and 1280px in light and dark (auto);
      - a ring on every frame control;
      - the menu beside the name, then under it;
      - 17px, then 16px under 560px;
      - the footer at the window's foot.
    - **Every golden state:**
      - axe and no overflow at all five widths in both modes;
      - rings;
      - the sidebar right and left at 860px or more, hidden for single, and after the page at 859px and 600px.
    - **Changes to the other site e2e files:**
      - the islands e2e reads list items inside `main`;
      - the site's unit tests run isolated, as a server render needs.
  - **Mutation checks:** each of these fails a named test:
    - an extra root attribute (two specs);
    - menu words in `line` (axe on the page and the goldens);
    - no 16px rule (the size test);
    - the tagline without word breaking (overflow at 320px).

    The first long-words state used a hyphenated tagline that wrapped anyway; it was made one word and only that golden was written again.
- **Review.** `public-site-reviewer` and `design-review`: no blocker. Fixed:
  - **Skip link:** it left every page but the home page (the `<base>`). It now stays, and is proven at `/lemon-tart`.
  - **Sidebar:** it ignored `data-layout`. It now follows it, and a sidebar at exactly 860px is beside the page.
  - **Menu addresses:** they relied on Angular's `unsafe:` marking; they are now an allow-list.
  - **Reflow:** long words could overflow at 320px, which was untested.
  - **Text sizes:**
    - the tagline and footer fell to 12px at a 15px base;
    - menu items were the full base size.
  - **Language:** the fixed English words were unmarked on a site in another language.
  - **Tests:** no test of a title with markup.
- **Verification.**
  - `npm run lint`: all three clean.
  - `npm test`: 231, 1,010 and 64, telemetry 5, scripts 5.
  - `npm run build`: budget 90.0%, fonts 0, the server check.
  - `npm run e2e:site`: 260 passed, 1 skipped (WebKit's Tab order).
  - `npm run e2e` (admin): 451 passed and one failure this change does not touch: `e2e/post-trash.e2e.ts` on Firefox finds two "“Lemon tart” is back" messages, every run. No admin file is in this change.
  - Prettier on every file touched.
  - No .NET change, so no `dotnet` run.
- **Not in it.**
  - The other header styles and the announcement bar (PP11.8).
  - Width and hero (PP11.9).
  - The mark, logo and favicon (PP11.6).
  - A site's own tokens, fonts and the `dropcap` class (PP11.5, PP11.3).
  - Nested menus and `aria-current` (PP8.6).
  - The search pill (PP8.11).
  - Sidebar widgets (PP7.6, PP8.11, PP15).
  - THM-003's screen-reader pass, which is the owner's.
  - No two-site test: the frame reads only the one page data it is given.

*Hand-offs from PP7.5:*

- **Owner:**
  - Should the badge's link carry `rel="nofollow"`? It sits on every tenant's pages, and search engines ask for site-wide footer links to be marked.
  - THM-003's manual screen-reader pass of Market in light and dark: landmarks, menus, skip link. Check that the skip link moves the reading point in VoiceOver with Safari. If it does not, give `main` `tabindex="-1"` and keep its ring for the keyboard only.
- **PP7.6:**
  - The post page wraps its content in `pps-site-shell` and puts its widgets in an `<aside ppsSidebar>`.
  - Jump-to-recipe and every anchor are plain fragments (`#recipe-1`); with no `<base>` they stay on the page.
  - Use only ids off `ShellIds` beside the body's.
  - About 10 KB of budget is left.
- **PP7.8:** the spike's servings buttons are the browser's own and fail contrast in WebKit's dark mode now that the root is dark. The frame's axe run leaves `pps-serving-switch` out until the island is rebuilt on `pprButton`.
- **PP7.13a:**
  - Angular's router rewrites `/lemon-tart/` to `/lemon-tart` once the page wakes (it drops a trailing slash with `replaceState`). Page data's addresses end in `/` (`/archive/`), so keep the slash (a `UrlSerializer` that keeps it, or addresses without one), or every page's address changes in the reader's bar.
  - The routes replace the spike's two.
- **PP11.4 / PP11.5:**
  - The snapshot builder still emits `data-fonts` and `data-theme-name` (page-data examples). The frame drops them; stop emitting them.
  - PP11.5 writes the `dropcap` class (allow-listed, as the attributes are) and the tokens. Spec 3.3's inline tokens need a CSP answer, as PP7.4 handed on.
- **PP11.8:**
  - The other header styles select `.site[data-header=…]`.
  - A banner header sets `--quiet` and `--ring` to `accent-ink` (`--link` is unused here).
  - The menu's names ("Site", "Footer") stay English until page data carries words in the site's language; they cannot be marked apart from the blogger's words inside them.
- **PP11.9:**
  - Width and hero.
  - A left sidebar comes after `main` in the page, so the keyboard reaches the page first. Keep it so.

### PP7.6 Post page component - done

```text
SCOPE: Implement the post page: title, byline, dates, featured image, sections, jump-to-recipe button and
anchor, recipe card slot, and breadcrumb.
CONSTRAINT: RND-001, SEO-004; add-theme-component.
RESTRICTION: Ad slots, comments, and ratings are empty placeholders until their phases.
BEHAVIOR: Plan, wait for approval, implement with golden tests.
```

*Hand-off from PP6.1b:* the featured image is the published revision's `featuredImage` (format 3): its `alt` is the post's
words for it, and empty means decoration (`alt=""`). A post with none shows none. The pinnable image is never shown in the
page's flow; how Pinterest finds it is PP8.7's.

*Delivery note (2026-12-23):* the owner approved the plan and its six defaults:
- fixed "Jump to recipe" words, with no page-data contract change;
- "sections" read as the body's parts, in order, plus the places later phases fill;
- no in-body ad;
- no category or tag chips;
- no sidebar;
- the .NET renderer's photo sizes left alone.

The reviews changed what the browser is handed and where the after-card ad goes, and added a test that the body survives hydration, listed under **Review**.

- **Shipped.** The post page, in `projects/pantrypress-site/src/app/post/`.
  - **`PostPageView` (the route's page; it replaces PP7.2's spike, `hello/` is gone):** the site's frame around one `<article>`, holding:
    - **The top of the post (`PostHead`, `@defer (hydrate never)`):**
      - **Breadcrumb:** a `nav` labelled "Breadcrumb" with an `ol`. It holds page data's links, each allowed as a menu's are (`menuLinks`), then the post's title as the current page (`aria-current="page"`, no link). The separators are drawn in CSS and never read.
      - **The post's header:**
        - an `h1`;
        - the excerpt;
        - the byline: "By {name}" (when there is one), "Published {date}", and "Updated {date}" (when there is one), each date a `<time datetime>` in page data's words. The parts are kept apart by real spaces (`&ngsp;`), so they never run together as text.
        - "Jump to recipe", a primary `pprButton` link to `#{anchor}`. It is written only when page data's anchor is a card's (`recipe-N`) and the body holds that card.
      - **Featured image:** `ppr-image` in the column (the standard hero), with `fetchpriority="high"` and no lazy loading, because it is the page's largest paint (RND-006). Its `sizes` is the renderer's `PhotoSizes`, which a spec reads from the C# source. `alt=""` is kept for decoration, and a post with none shows none.
    - **The body, in order:**
      - each part of sanitized HTML through `ppsBodyHtml`, in its own `@defer (hydrate never)`;
      - each recipe card in its slot (`RecipeSlot`): a section with the card's anchor as its id (only in the `recipe-N` form, else none) and the recipe's name as its `h2` (`recipe-1-title`). The spike's servings island sits inside until PP7.7 and PP7.8, its heading now an `h3` with the id `recipe-1-servings`.
    - **Empty placeholders** (`div.pps-slot[data-slot]`, not shown while empty):
      - the rating summary, in the header of a post with a card;
      - the after-card ad, right after the first card, and only when there is one (spec 13.1, MON-002);
      - ratings and comments, after the body.
  - **What the browser is handed (`forBrowser` in the resolver):** only what hydrating code reads.
    - **Kept whole:** the site, the head's title (the frame writes it again), the post's kind and title, and every recipe card for its island.
    - **Left out:** each body part's HTML (the part keeps its place and kind), the rest of the head, and the top of the post.
    - **Unchanged:** the page data the server renders with.
    - **Size:** `ng-state` fell from 17,069 to 14,630 bytes; the rest is the card's variants.
    - **Recorded:** `rendering.md` now holds the rule.
  - **`post.css`,** after the frame's sheet:
    - **Reads:** only the contract's tokens and the fill hooks.
    - **Column and focus:** the column at `--measure`, centred only with no sidebar (or `single`). One focus ring on the breadcrumb's links and the body's.
    - **Type:** the title at `clamp(30px, 5.2cqi, 50px) × --hscale` (spec 6.3), h2 28px and h3 22px. Running text keeps to 68ch and the excerpt to 60ch. Linked words are underlined in `accent-text`.
    - **The renderer's blocks:**
      - lists;
      - a quote with an `accent` rule;
      - dividers in `line`;
      - tip and note boxes on `surface`, labelled in `accent-text` (`aside > p:first-child strong`);
      - photos;
      - galleries two to a row, as their photos' sizes say;
      - videos at 16:9 across the column.
    - **The card slot:** the classic card's 2px `accent` border at `--r + 4px` on a solid `bg` (spec 12, spec 9).
    - **Hosts and separator:** the component hosts are blocks. The breadcrumb's separator has a fallback where `content`'s alt text is not supported.
- **Measured (RND-007).** 93.1% of the budget, up from 90.0%.
  - **The sheet:** the site's whole stylesheet is 3.1 KB gzip.
  - **The page's code:** never-hydrating chunks included as on demand.
  - **What is left:** about 6.9 KB for PP7.7 (card and step styles) and PP7.8 (the card's island).
- **Tests.**
  - **Golden files (`post/golden.spec.ts`):** 9 states, each its own server render with hydration on. They are written once, never rewritten, kept LF, and left out of Prettier.
    - **States:**
      - full, without recipe, every block (the renderer's every output, its sizes read from the C# source), decorative image;
      - jump without card, card anchor refused;
      - words escaped, long words, other language.
    - **Checks:**
      - the same bytes twice;
      - no script, style or event attribute;
      - the body's HTML byte for byte;
      - ids only of the frame, the card family, or the body's headings (read from `BodyAnchors`), each once;
      - one `article` and one `h1`, the breadcrumb first and the current page last;
      - the jump only to a real card;
      - the hero's priority, words and `sizes` (equal to the C# `PhotoSizes`);
      - the dates' instants, the byline read as text;
      - escaping, and refused breadcrumb links;
      - English words marked;
      - the placeholders and the ad's place.
  - **Unit:**
    - **`post-css.spec.ts`:** tokens only, no custom property set, one ring rule, body links underlined, every renderer block styled, container units, 1,500 bytes gzip.
    - **The resolver's spec:** what the browser is handed - parts kept, HTML and head and top left out, at least 2,000 bytes smaller, other kinds untouched, the server's data unchanged.
    - **The servings switch's spec:** its anchor-based heading.
  - **`e2e-site/post-page.e2e.ts`** (Chromium, Firefox, WebKit):
    - **The real page:**
      - complete without JavaScript (breadcrumb, byline text, image, body, the card's region);
      - "Jump to recipe" lands on the card and stays on its page at `/` and `/lemon-tart/` (no JS), and from the keyboard at `/lemon-tart` (JS);
      - the top's chunk never fetched, and no error;
      - **the body's words exactly as the server sent them, after hydrating and again after the island wakes;**
      - the hero eager at high priority;
      - axe and no overflow at 320 to 1280px in light and dark;
      - rings;
      - the title's size by the root's width and the column at 720px.
    - **Every golden state:**
      - axe and overflow at all five widths in both modes;
      - rings;
      - the renderer's blocks laid out: tip on `surface`, video 720×405, gallery side by side, links underlined.
    - **Changes to the other site e2e files:**
      - photos are answered with a stub pixel, so a failed request still fails every run;
      - the islands e2e reads the island's own list and checks that `ng-state` holds no body HTML;
      - the frame's e2e reads the island's list.
  - **Mutation checks:** each of these fails a named test:
    - the full page data handed over (the resolver spec);
    - the hero made lazy (two golden tests);
    - the body's HTML parts dropped from the hand-over (the new hydration test and the islands test).

    No golden file was rewritten by a mismatch. The nine files were written again only before their first approval, when the byline's spaces were added.
- **Review.** `public-site-reviewer` and `design-review`: no blocker. Fixed:
  - **Hydration:** no test proved the body survives it with JavaScript on.
  - **Byline:** the parts ran together as text, and "Published" touched its date. The second was caught by reading the golden files.
  - **Hand-over:** it still carried the head's structured data and the top of the post.
  - **After-card ad:** it followed the whole body, and appeared without a card.
  - **Card ids:** were written unchecked.
  - **Card slot:** it was not the classic card's look and had no solid ground.
  - **Layout:**
    - the text ran the full column;
    - the article was centred beside a sidebar.
  - **Markup and CSS:**
    - the jump link wrote an invalid `variant` attribute;
    - a heading opening a part kept its top margin;
    - the breadcrumb's separator had no fallback;
    - the hosts were inline;
    - the featured image's `sizes` was untied to the C# constant.
  - **Tests:**
    - blanket filters hid failed requests;
    - no test of long words;
    - a stale comment.
- **Verification.**
  - `npm run lint`: all three clean.
  - `npm test`: 231, 1,010 and 90, telemetry 5, scripts 5.
  - `npm run build`: budget 93.1%, fonts 0, the server check.
  - `npm run e2e:site`: 386 passed, 1 skipped (WebKit's Tab order).
  - Prettier on every file touched.
  - No admin file changed, so the admin e2e was not run again (PP7.5 recorded its one failure, `post-trash` on Firefox).
  - No .NET change, so no `dotnet` run.
- **Not in it.**
  - The card (PP7.7) and its controls (PP7.8).
  - Print (PP7.9).
  - JSON-LD, `BreadcrumbList` included (PP7.10).
  - Meta and Open Graph tags (PP8.7).
  - Category and tag chips (PP8.3).
  - The sidebar and its widgets (PP8.11, PP15).
  - Share, end-of-post signup and the author box (PP11.12, PP13.5).
  - The in-body ad (PP15.3).
  - The other hero styles, width and drop cap (PP11.9, PP11.7).
  - The blogger's jump label (PP11.11).
  - No two-site test: the page reads only the one page data it is given.

*Hand-offs from PP7.6:*

- **PP7.7:**
  - Build the card inside `RecipeSlot`, keeping the ids `recipe-N` and `recipe-N-title` and the classic look's border.
  - Other card styles select `.site[data-card=…] .pps-recipe`.
  - The card's photo is the featured image, already the page's largest paint, so it is lazy (PP6.1b).
  - Put the card's static parts in `hydrate never` and leave them out of `forBrowser`: today the whole card (every variant, step, note and nutrition) is handed over.
- **PP7.8:**
  - Rebuild the servings island on `pprButton` and keep its heading's id under the anchor.
  - The frame's and the post's axe runs leave `pps-serving-switch` out until then. (Done at PP7.7: the spike's island was
    retired, so nothing is left out of either run.)
- **PP7.10:**
  - `BreadcrumbList` must be exactly the visible trail: page data's crumbs less any `menuLinks` refuses, then the post's title as the last item.
  - Decide in `PageDataDocument.cs` that a post's breadcrumbs never include the post itself, or the title shows twice.
  - JSON-LD is the server's alone. `forBrowser` already leaves `head.jsonLd` out; do not write it into the head again on hydration.
- **PP7.11:**
  - The renderer picks a lead body photo only with no featured image above the body. Tell it exactly what the page shows: a featured image that is not `Ready` is none.
  - Pass the callout labels ("Tip", "Note") in the site's language.
  - `PageDataJson` could refuse a card anchor outside `recipe-N` (the page already writes none).
- **PP11.5 / PP11.7 (drop cap):** each part of HTML is its own `.pps-prose`, so select the first paragraph of the body as `.pps-post > .pps-prose:first-of-type > p:first-of-type`, or with `:has()` when the first part opens with something else. Never use every part's first paragraph, which would put a drop cap after each card.
- **PP11.8:** "Breadcrumb", like the menus' "Site" and "Footer", stays English until page data carries words in the site's language.
- **PP11.9:**
  - **Hero styles:** fullbleed, overlay and split span the page above the page-and-sidebar grid, which CSS cannot lift the column's image into. Give the frame a place before `.pps-body` (`[ppsHero]`) that the post fills by `data-hero` when it renders. Never write the image twice with one hidden: a hidden `<img>` still loads.
  - **Widths:** the featured image's and the body photos' `sizes` (`PhotoSizes`) follow `--measure` and a sidebar's narrower column.
- **PP15:** the after-card ad's place is right after the first card. The in-body slot ("after the 2nd block") needs the renderer to split the body there.
- **PP11.3 (fonts):** body `strong`, `em` and `strong em`, beside the display face, can reach five files; choose what a page declares.

### PP7.7 Recipe card component - done

```text
SCOPE: Implement the recipe card: image, summary, times, yield, ingredients, steps, notes, equipment, and
author, using precomputed variants with a no-JS default of 1× and the site's unit system.
CONSTRAINT: RND-003, RND-004; recipes.md.
RESTRICTION: No client arithmetic. Nutrition and dietary labels render only per RND-004 with the disclaimer.
BEHAVIOR: Plan, wait for approval, implement with golden tests including no-nutrition and unscaled-line cases.
```

- **What shipped.** `RecipeCardView` (`post/recipe-card.ts`), its words (`post/recipe-words.ts`) and its sheet
  (`post/recipe.css`, loaded after `post.css`) build the card inside `RecipeSlot`, from page data alone. It shows the one
  variant page data names (`defaultVariant`, 1× as written) and the step set of that variant's unit system; the page does
  no arithmetic of any kind (RND-003). The card reads as the approved mockup's: a head with the recipe's words beside a
  200px photo, a ruled times row, ingredients beside the method, a quieter foot of equipment, notes and nutrition, the
  filing as one meta row, then the disclaimer. The whole slot moved into `@defer (hydrate never)` in `post-page.ts`, and
  `forBrowser` hands the browser a card husk, which took `ng-state` from 16,757 to 3,372 bytes raw.
- **Owner decisions (asked and answered before implementing).** Do PP7.7 before PP7.8; put the print link on the card now
  though PP7.9 builds its page; leave the card's video out (building its embed address belongs with `VideoEmbeds`, the one
  builder of frames); show the disclaimer whenever nutrition, a diet, or an allergen shows, not with the panel alone. The
  copy and the flag rules are the decision log's (2026-12-23).
- **The spike's island is retired.** `ServingSwitch` and its spec are gone, so nothing on a post hydrates and no card code
  reaches the browser. The axe runs in `post-page.e2e.ts` and `site-shell.e2e.ts` no longer leave `pps-serving-switch` out:
  every part of the page is now checked in both modes.
- **Decided while building.** Steps fall back to the as-written set when page data carries none for the shown variant's
  units; the print address is written only when it is a path on this site (`isSitePath`, new in `menu-links.ts`); every
  list keeps `role="list"`; the vocabulary's words are marked `lang="en"` like the nutrients' names.
- **Tests.** 12 golden states (`post.card-plain` with nothing optional, `post.card-unscaled`, `post.card-metric`,
  `post.card-groups`, `post.print-refused` new; the seven card-bearing states re-approved by reading, `post.without-recipe`
  untouched). `recipe-card.spec.ts` (24 cases: the shown variant, the steps' pairing and fallback, part ids, the times row,
  the flags' wording per change, groups, the nutrition panel and disclaimer, the filing, the lazy photo, the print address,
  the list roles, `lang`), `recipe-css.spec.ts` (tokens only, no ring of its own, every part styled, container queries,
  1,500 bytes gzip), the resolver's husk, and the three site e2e files.
- **Review.** `public-site-reviewer` and `design-review`: no blocker. **One major defect found and fixed: a wake lock
  could be stranded.** Two presses while the first ask was still out - which on a phone is a call to the platform, not
  instant - gave out a second lock and left the first held for the life of the page, with cook mode reading off; and an
  older lock's `release` event, which arrives after the fact, cleared what a newer lock was holding. Now only one ask is
  ever out, a lock that arrives for a reader who has since turned cook mode off is let go at once, and a lock's release
  is believed only while that lock is the one being held. Five tests pin it, two of which fail if either guard is
  removed (checked). Also fixed: the band was the card's heaviest row where the mockup made it the lightest; the
  segmented control came apart into square-cornered cells wherever it wrapped, which is at the tested 320px; cook mode's
  effect was +8%, and +1.28px on a phone, which is not worth a press; the status region was created together with its
  words, so a screen reader would rarely announce it; the `<noscript>` note covered neither cook mode nor the measures,
  and was left out entirely on a one-size card where cook mode was still a dead button; `navigator` was not in the
  SSR-safety lint; the focus-ring run checked links only, now that the page has buttons and a pressed one is an accent
  fill; cook mode's selectors were unscoped; two assertions could not fail; `pps-recipe-controls` had no `display`; and
  the seam's width silently depended on `reader.css`'s. `design-system.md` now carries the written exception for the
  segmented look that PP7.4a's hand-off had only implied. Recorded rather than changed: the tick-box that spec 12's
  PP7.7 note promised to cook mode is re-deferred to PP11.11 in writing; the permissions policy that names
  `screen-wake-lock` sits on the API tier and not the document's (pre-existing, PP1.8 - a hand-off below); splitting
  `recipe-words.ts` would move bytes between two counted chunks and save none.

  Every other major and minor from the PP7.7 review was fixed at PP7.7. The print address was
  written unchecked; "(not scaled)" was said of a convert-only variant; the five part headings were one weight, so nothing
  said what a reader cooks from; the card repeated the hero at full column width; `list-style: none` took the list role
  with it; the card re-declared a primitive's focus ring; the filing was a third look-alike fact grid; "(rounded)" changed
  typeface by position; "Allergens" could read as "free from"; the disclaimer's last sentence named nobody. Both reviewers
  found the spec/mockup divergences, now reconciled in spec 12's "as built" note.
- **Verification.** `npm run lint` (all three clean), `npm test` (231, 1,010, 121; telemetry 5, scripts 5), `npm run build`
  (budget 94.9%, fonts 0, the admin and server checks), `npm run e2e:site --project=chromium --project=webkit` (276 passed,
  1 skipped, 1 failed), Prettier on every file touched. No .NET change, so no `dotnet` run; no two-site test owed (the page
  reads only the page data it is given). `npm ci` was needed first: `node_modules` was missing `@opentelemetry/*`, so
  `npm run test:telemetry` could not run, and Playwright's browsers needed installing.
- **Not verified or left.**
  - **Firefox cannot run here.** Every Firefox test fails to launch (`Could not find profile folder`) on this machine, on
    HEAD as much as on this change, so the run was Chromium and WebKit only. The one WebKit failure,
    `site-shell.e2e.ts` "skips past the header to the page", also fails on HEAD untouched (PP7.5 recorded WebKit's Tab
    order as its own problem).
  - **The budget counts code no reader can fetch.** `check-site-budget.mjs` counts every on-demand chunk "as if the reader
    woke every one", but a `hydrate never` block compiles to a dynamic import the browser never invokes. Initial load is
    85,443 bytes gzip (85.4%); the 94.9% figure adds 9,489 bytes of chunks that cannot load. PP7.8 adds a real island into
    what looks like 5 KB of headroom but is nearer 14 KB. Tell the chunks apart before PP7.8, or at the end of PP7 when the
    budget is run over every page.
- **Not in it.** The servings and units controls and cook mode (PP7.8); the print page (PP7.9); JSON-LD (PP7.10); the
  magazine and index styles, the other step styles, badges, the chef note and the jump label (PP11.11); the rating and the
  rate control (PP12); the post modules after the card (PP11.12); the card's video; keywords.

*Hand-offs from PP7.7:*

- **PP7.8:**
  - The controls go in the card's head or a row of their own above `.pps-recipe__body` (the mockup's `.r-tools` band on
    `surface`); `RecipeCardView` is `hydrate never` today, so the island it adds owes `forBrowser` the variants and the
    steps back - and nothing else of the card.
  - What the island switches is already separated: `shown()`, `lineGroups()`, `stepGroups()` and `change()` are the four
    computed values a variant decides, and `change()` is what picks "(not scaled)" from "(not converted)".
  - Give each amount a spoken label from page data ("1×" can be read as "1 multiplied by"); the admin's `SIZES` already
    words them ("half size", "double").
  - The budget's chunk counting, above, before adding the island.
- **PP7.9:** the print link is on the card and leads to `printHref` whenever it is a path on this site; the page it leads
  to does not exist yet. Print styles must also decide whether the two-column body and foot collapse on paper. (Done at
  PP7.9: the page exists, and both collapse to one column on paper.)
- **PP7.10:** a recipe's `image` is the post's featured image, which the card now also shows; `RecipeCard.Author` is the
  post's byline, which the card shows as "By …".
- **PP7.11:** page data should carry a `CardSteps` for every unit system its variants use - the card falls back to the
  as-written set, but a contract test is the cheaper place to hold it - and `PrintHref` must be a path on this site, since
  the card drops anything else. Whether the card files under keywords as well as allergens is still open (spec 12).
- **PP11.11:** every selector is `.pps-recipe…`, so the other card and step styles select
  `.site[data-card=…] .pps-recipe` and `.site[data-steps=…] .pps-recipe__steps`. The foot's headings carry
  `.pps-recipe__part--minor`, which is where a style that wants them loud again would start.
- **PP11.8:** the card's English words are `recipe-words.ts`, each marked `lang="en"` on a site in another language, the
  reference vocabulary's words included. They join the frame's when page data carries words in the site's language.

### PP7.8 Scaling, units, and cook mode enhancement - done

```text
SCOPE: Add the recipe-controls island: a @defer (hydrate on interaction) component that switches between
precomputed variants and enables cook mode via the Screen Wake Lock API when available.
CONSTRAINT: RND-003, ARCH-008, RND-007; rendering.md; add-theme-component.
RESTRICTION: Only this island hydrates. Browser APIs only after hydration. Page fully usable without
JavaScript. If PP7.2 chose the vanilla fallback, implement it as a script under 5 KB instead.
BEHAVIOR: Plan, wait for approval, implement with Playwright tests with JS on and off.
```

- **What shipped.** `RecipeControls` (`post/recipe-controls.ts`) holds the times row, a controls band on `surface`
  between it and the recipe (the mockup's tools band), and the recipe itself - the three parts a variant decides, the
  yield among them. It sits in `@defer (on idle; hydrate on interaction)`, so its code is fetched only when a reader uses
  a control and the press that woke it is replayed. Size, units and cook mode are `button[pprButton]` toggles with
  `aria-pressed`, the sizes and the units each grouped as one segmented control (PP7.4a's hand-off; `data-btn=pill` is
  still PP11.7's). PP7.2 chose Angular hydration over a vanilla fallback, so the restriction's 5 KB script is not it.
- **No arithmetic (RND-003).** A press picks another precomputed variant by the pair of keys the two controls hold; a
  size is its exact factor **and**, for one asked for by number, that number, since 16 servings of a recipe that makes 8
  shares 2×'s factor. An ask naming no variant is not taken, and the pressed state is the shown variant's, not the ask's.
- **Owner decisions (asked and answered before implementing).** Render the controls and say in a `<noscript>` what a
  reader without JavaScript gets (PP7.2's question, closed); word the spoken labels in `recipe-words.ts` rather than bump
  the page-data schema; make cook mode always worth pressing and claim the screen only where a lock is really held. The
  copy and the rules are the decision log's (2026-12-23).
- **PP7.7's hydration boundary moved**, as PP7.6's hand-off asked: a block that never hydrates cannot hold one that
  does, so the card's static parts are each their own `hydrate never` block and the slot and card shells hydrate again.
  `forBrowser` keeps the sizes, the steps, the times and the anchor and husks the rest, so `ng-state` is 14,307 bytes raw
  (3,372 at PP7.7, 16,757 before it). The island needs every size in the browser, because the browser never fetches page
  data again (PP-D08): how many sizes a build makes is what decides that figure, and is still PP7.11's (the PP7.2b
  hand-off).
- **The budget now counts what a reader can download (owner, asked during the prompt).** It read 99,963 of 100,000
  bytes gzip - 37 bytes spare - of which 3,304 were chunks no reader can ever fetch, because
  `check-site-budget.mjs` counted every on-demand chunk "as if the reader woke every one" and a `hydrate never` block's
  chunk is never asked for. The public site is entered only by a document load (its links are plain `href`s and the
  browser never fetches page data, PP-D08), so a block whose triggers are all `hydrate …` has no trigger that can fire.
  `scripts/defer-blocks.mjs` reads the app's own templates and answers which components are named only inside such
  blocks; the budget reports their chunks apart from it. It errs towards counting - a component named anywhere else, and
  any chunk whose exports it cannot account for, is counted - so the figure stays an upper bound. It names exactly
  `SiteHeader`, `SiteFooter`, `PostHead` and `BodyHtml` (3,304 bytes gzip), the same four `e2e-site` proves a browser
  never requests. **The page is 96,801 bytes gzip, 96.8%**, with 86,922 initial.
- **Found while building.** A `<noscript>` carrying an element cannot be hydrated: a browser with scripting on parses its
  contents as text, so the element is in the template and not in the DOM, and hydration fails with NG0500. It carries
  text only, styled through the element itself. Also: the card, its controls and the slot held one another in a circle,
  so the anchor helpers moved to `post/recipe-anchors.ts`.
- **Tests.** `recipe-controls.spec.ts` (14 cases: what each control offers, the spoken words, switching while keeping the
  other choice, a custom servings size against the factor it shares, an ask that names nothing, the steps' pairing and
  fallback, the label ids, the `<noscript>`, and cook mode against a stand-in wake lock that holds, refuses, and is
  missing). `recipe-card.spec.ts` now covers the static parts alone, rendering its two `hydrate never` blocks.
  `recipe-css.spec.ts` adds the band, the segmented look as the one place a page restyles a primitive, the clipped
  spoken words, and cook mode moving and hiding nothing. The resolver's spec pins what the controls wake into. Playwright
  with JavaScript **off** (the recipe whole at 1×, the `<noscript>`, a press changing nothing) and **on** (the island's
  chunk never fetched until used, the press replayed, size and units switching while keeping the other choice, metric
  steps, cook mode setting the recipe larger and claiming the screen only where a lock is granted).
- **Verification.** `npm run lint` (all three clean), `npm test` (231, 1,010, 128; telemetry 5, scripts 5), `npm run
  build` (budget 96.8%, fonts 0, the admin and server checks), `npm run e2e:site --project=chromium --project=webkit`
  (282 passed, 1 skipped, 1 failed), `npx tsc -p e2e-site`, Prettier on every file touched. No .NET change, so no
  `dotnet` run; no two-site test owed (the page reads only the page data it is given).
- **Not verified or left.**
  - **Firefox cannot run here**, as at PP7.7: every Firefox test fails to launch (`Could not find profile folder`) on
    this machine, on HEAD as much as on this change. The one WebKit failure, `site-shell.e2e.ts` "skips past the header
    to the page", also fails on HEAD untouched.
  - Cook mode's wake lock is proven by a stand-in in the unit spec and by the real API in the browser run, where
    headless Chromium has the API and refuses the lock - which is the case the badge must not claim, and does not.
- **Not in it.** The print page (PP7.9); JSON-LD (PP7.10); the magazine and index styles, the other step styles, badges,
  the chef note and the jump label (PP11.11); the rating and the rate control (PP12); page-data fields for the spoken
  labels (PP11.8); how many sizes a build makes (PP7.11).

*Hand-offs from PP7.8:*

- **PP8 (the budget):** `defer-blocks.mjs` reads templates, so a component named only through something other than its
  selector - a dynamic component, a token - would be read as unfetchable. Nothing does that today; a chunk whose exports
  it cannot account for is counted, which keeps the figure an upper bound. The other thing it cannot tell apart is still
  a chunk only another route loads, once routes are lazy.
- **PP7.9:** cook mode and the controls must not print (`recipe.css` has no print rules yet), and the print page shows
  one size - decide whether it is the card's default or the size the reader last chose, which only the island knows.
  (Done at PP7.9: neither prints, from any page, and the card's default is what prints, because ARCH-005 forbids a query
  string changing a page and a reader's choice cannot travel between documents.)
- **PP7.11:** page data should carry a `CardSteps` for every unit system its variants use (the card falls back to the
  as-written set), and every size in every unit system, or a pair of keys will name nothing. How many numbers of
  servings to make is the open PP7.2b question, and it is now the largest thing in `ng-state`.
- **PP11.7:** the sizes' segmented look is `recipe.css`'s `.pps-recipe__pills .ppr-button`, the one place a page
  restyles a reader primitive; `data-btn=pill` is where it belongs once that option exists, and the rule should move
  there rather than be duplicated.
- **PP11.8:** the controls' English - "Size", "Units", "Cook mode", "Screen stays on", the spoken size and unit words,
  and the `<noscript>` sentence - is `recipe-words.ts`, marked `lang="en"`. They join the card's and the frame's when
  page data carries words in the site's language.
- **PP12 (ratings) and any later island:** a `<noscript>` may carry text and never an element, or hydration fails
  (NG0500); a block that never hydrates cannot hold one that does; and a `role="status"` region must be in the page
  before its words are, or a screen reader may never read them.
- **PP9.3 / PP19.2 (the document's headers):** `PermissionsPolicies.Public` names `screen-wake-lock=(self)` for cook
  mode, and `PantryPress.Site` applies it - but that host serves the JSON API, never a reader's document. The document
  comes from `site-ssr`, whose `server.ts` sets no security headers at all. Cook mode's lock works today only because a
  browser's default allowlist is `self`; the day the edge sends the `DenyAll` default to documents, it stops, silently.
  The document tier must carry it. Pre-existing (PP1.8); PP7.8 is the prompt that ships the feature.
- **PP11.11:** the ingredient tick-box spec 12 promised to cook mode is still owed (its PP7.7 note is amended to say
  so); arrow-key movement inside a segmented control, and some sign between a press and the island's code arriving, are
  both unbuilt and recorded in spec 12.

### PP7.9 Print view - done

```text
SCOPE: Render the recipe print page per RND-008 with an image toggle and the site URL footer.
CONSTRAINT: RND-008.
RESTRICTION: Print CSS only; no PDF generation.
BEHAVIOR: Plan, wait for approval, implement with golden and print-emulation tests.
```

- **What shipped.** `PrintPageView` (`post/print-page.ts`) at `lemon-tart/print`, the address the card's print link
  already wrote: the recipe card alone inside the frame's root, a switch for its photo, and at the foot the post's title
  and address. `SiteShell` gained `bare`, so the root, the theme's attributes and the document's title, language and
  color scheme stay in one place rather than be written twice. `print.css` is the one sheet that says what happens on
  paper, for every page.
- **Owner decision (asked before implementing).** The print page shows the card's default size with no controls, and the
  piece that renders a variant is extracted so the post's controls and the print page share it. PP7.8's open question -
  which size prints - is closed by ARCH-005: a query string may change no page, so a reader's choice cannot travel.
- **The photo's switch needs no JavaScript.** It is the browser's own checkbox and `print.css` reads it (`:has()`), on
  screen as well as on paper, so a reader sees what they will get; a browser that cannot read it prints the photo. No
  island, no script, and no need for the checkbox primitive PP7.4a left to PP12.
- **One piece renders a variant.** `RecipeAmounts` holds the times row - whose yield changes with the size - and the
  ingredients beside the method; the controls project into it. Two components were tried first and cost more, so it is
  one (below).
- **The budget rose, owner-approved (2026-12-23).** `npm run build` failed RND-007, and no arrangement of PP7.9's code
  would fix it: with the print route removed altogether the post page still measured **100,306** of 100,000, against
  96,801 before the prompt. Measured causes: `print.css` 278 bytes, sharing `RecipeAmounts` about 685, and about 1,526
  in `main` that holds none of PP7.9's own strings (esbuild re-split 8 chunks into 13; unattributed). Per-route
  attribution was measured and does **not** help. Raised to **110,000**, recorded in the script, RND-007 and
  `rendering.md`: the post page is now 101,004 (91.8%) and the print page 100,598 (91.5%).
- **Tests.** Four golden states (`print.full`, `print.whole` with everything a card can carry, `print.anchor-refused`,
  `print.other-language`), each approved by reading; `print-golden.spec.ts` (the card and nothing else, nothing that
  wakes, the size page data names, the checkbox, the foot, the ids, `lang`); `print-css.spec.ts` (the token contract,
  the only sheet with `@media print`, what is not printed, one column, parts kept whole, one focus ring, 1,000 bytes
  gzip); `e2e-site/print-page.e2e.ts` with Playwright's print emulation - what prints and what does not, the photo
  switched on paper, a post's recipe printed without its page, one column, light in dark mode, the switch working with
  **JavaScript off**, axe and overflow at five widths in both modes, and the focus ring.
- **Review.** `public-site-reviewer` and `design-review`, which found **the same blocker independently: on paper the step
  numbers disappeared.** A step's number is the brand's ink on the brand's fill, and a printer drops fills, so the method
  printed unnumbered inside a 38px blank gutter - the one thing a cook follows. Nothing caught it, because
  `emulateMedia({ media: 'print' })` applies print styles and still paints backgrounds. Every part that says something
  through a fill is now drawn again on paper in ink the sheet keeps - a step's number as `1.` in `--ink`, the nutrients
  set apart by a rule - with an assertion on the rule and one in the browser. Also fixed, from both reviews:
  - the print page handed the browser the **whole card in `ng-state`** though nothing on it hydrates: `forBrowser` had no
    `print` branch, and a PP7.6 test was pinning "every other kind is handed as it is";
  - there was **no `h1`** - the card is the page there, so its title is now that page's one top-level heading and its
    parts step up with it;
  - **nothing said what the page was for**, and nothing on it printed: it carries one plain line, because a page with no
    script cannot open the browser's dialog as the approved mockup's print view did;
  - the post's address was dead text, and is now a link back on screen and the same words on paper;
  - the printed card had four different left edges, and its words touched its own border;
  - the print heading size also hit the foot's quieter headings, flattening the hierarchy the card is built on;
  - **cook mode's larger type leaked onto paper** - its button was hidden, its effect was not;
  - `break-inside: avoid` on whole lists would push a long method to the next sheet, against RND-008's own "one or two";
  - the switch was offered for a recipe with no photo, the false affordance the ingredient tick-box was refused for;
  - the photo was lazy though it is the print page's only image and its largest paint;
  - the switch read "Print the photo", a verb on a page where pressing prints nothing, and is now "Include the photo";
  - the bare frame's screen rules sat in `print.css` rather than `shell.css`, against design-system.md;
  - `pps-recipe-amounts` had no `display`, alone among the card's elements.

  Two findings were **not** reproducible or not defects, and were checked rather than taken: the card's print link does
  lead to the page (`/lemon-tart/print` and `/lemon-tart/print/` both answer 200 with the real page - the router
  normalises, as it already does for `/lemon-tart/`; a click-through test now pins it), and the bare frame is right to
  carry no skip link, because it repeats nothing to skip.
- **A false positive in PP7.8's budget classifier, found here.** The print page writes its own
  `<input type="checkbox">` inside a block that never hydrates, and `defer-blocks.mjs` read it as a use of
  `input[pprInput]` - so `PprInput`'s chunk would have been called unfetchable and left out of the budget, which is the
  one mistake it may not make. A selector part naming an attribute is now recognised by that attribute alone, and what a
  part refuses (`:not([type=checkbox])`) is not what it is recognised by. Both are pinned by tests.
- **Verification.** `npm run lint` (all three clean), `npm test` (231, 1,010, 165; telemetry 5, scripts 14), `npm run
  build` (budget 93.1% and 92.8%, fonts 0, the admin and server checks), `npm run e2e:site --project=chromium
  --project=webkit` (350 passed, 1 skipped, 1 failed), `npx tsc -p e2e-site`, Prettier on every file touched. No .NET
  change, no schema bump (`PrintPage` and its example are PP7.2b's); no two-site test owed. The thirteen post goldens
  moved only by hydration-id renumbering and the markers the new branches add - read word by word, never re-approved in
  bulk.
- **Not verified or left.**
  - **Firefox cannot run here**, as at PP7.7 and PP7.8. The one WebKit failure, `site-shell.e2e.ts` "skips past the
    header to the page", fails on HEAD untouched.
  - **About 1,526 bytes of `main`'s growth is unattributed.** None of PP7.9's strings are in `main`; the chunk graph was
    re-split. Worth a metafile diff before the end-of-PP7 budget review.
  - The served print page is built from the post example's own card (the contract's print example carries no photo), so
    the browser run has a photo to switch. The golden files pin the contract example itself.
- **Not in it.** JSON-LD (PP7.10); the magazine and index card styles, badges, the chef note and the jump label
  (PP11.11); the rating (PP12); a print page for anything but a recipe.

*Hand-offs from PP7.9:*

- **End of PP7 (the budget review PP7.2 scheduled):** it now runs against two pages and a 110,000 limit. Diff the eager
  module graph against PP7.8's to attribute the 1,526 bytes, and decide whether the client router (about 23 KB, kept by
  the owner on 2026-12-11) is still worth its place now that the site has a second route and still no client navigation.
- **PP7.13a (routing):** `lemon-tart/print` is a placeholder beside `lemon-tart`, as `/` is; the real print address is a
  post's slug plus `print/`, and `printHref` already carries it. The fake source is the only thing that maps them.
- **PP8:** the budget counts every route's chunks for every page, so each page is charged for the others. With two
  routes that is about 790 bytes; with PP8's routes it stops being an upper bound worth having. Attribute per route
  then, which this prompt measured as not helping today but which will matter there.
- **PP11.11:** `print.css` hides the controls by class, so a new card style that renames them must say so there too. The
  ingredient tick-box spec 12 promised to cook mode is still owed there, not here.
- **PP7.10 (the head):** nothing on this tier renders `head.robots`, `canonicalUrl` or `jsonLd` yet. The print page is
  `noindex` in page data and must stay so once the head is rendered, or a crawler finds a second copy of every recipe at
  its own address; and it must not emit a second Recipe graph for the recipe its post already carries.
- **Anyone writing for paper:** `emulateMedia({ media: 'print' })` applies print styles but still paints backgrounds, so
  no browser run can see what a printer drops. Anything that says something through a fill needs a rule drawing it again
  in ink, and the assertion belongs on that rule, never on the rendering.

### PP7.10 Structured data embedding

```text
SCOPE: Embed the PP4.10 Recipe JSON-LD plus Article, BreadcrumbList, Person, and WebSite graph in the post page.
CONSTRAINT: RND-005, BIZ-005; content.md.
RESTRICTION: No AggregateRating until PP12. No inferred facts.
BEHAVIOR: Plan, wait for approval, implement with schema validation tests.
```

*Hand-off from PP6.1b:* a recipe's `image` (`RecipeJsonLdContext.Images`) is the post's featured image: the readiness check
already tells a post with a card and no featured image that its recipe loses its rich result (`featured-image-missing`), so
the JSON-LD must take it from there, and from nowhere else. Decide whether the pinnable image is a second `image`.

### PP7.11 Page-data build job

```text
SCOPE: Add a Worker job that builds page data for every route affected by one published revision and writes it to a new
versioned blob prefix pp-pagedata/{siteId}/{version}/.
CONSTRAINT: ARCH-004, ARCH-006, ARCH-014; Template G; add-background-job skill.
RESTRICTION: Re-resolve the site before building. Duplicate delivery writes identical bytes. No pointer
switch in this prompt.
BEHAVIOR: Show the state machine, wait for approval, implement with replay, restart, and isolation tests.
```

*Hand-off from PP5.14:* handle `posts.published { postId, revisionId }` and `posts.unpublished { postId }` (Posts' `Contracts/`). Delivery is unordered: decide from the post as it stands - build its latest published revision only while it is `Publishing` or `Published`, remove its page only while it is `Unpublished` - and treat `revisionId` as a hint. Build only from the published revision (format 2: words, filing, pinned recipe revisions, photos; format 3, PP6.1b, adds the featured and pinnable images), resolving each pinned id through the site filter and treating a miss as missing, never by id alone.

*Hand-off from PP6.1b:* read a published revision with `PostSnapshotJson.ReadPublished`, which answers format 2 as a publish with neither image. The two images are photo ids like the body's, resolved the same way (only a `Ready` one is shown), each with the post's words frozen beside it; the build never reads the library's alt text for them. Two-site: a format-3 revision naming A's real id as an image, built on B, shows what a random id shows.

*Hand-off from PP6.1:* that holds for photos above all: revisions published before PP6.1a hold ids nothing checked, and are never rewritten. Only a `Ready` photo is shown.

*Hand-off from PP6.1a:* that rule is what catches a photo refused between a publish's check and its build, since photo rows are not locked. Two-site: a published revision from before PP6.1a naming A's real id, built on B, shows nothing of A's and what a random id shows.

*Hand-off from PP5.19:* resolve the byline when page data is built, from the post's `AuthorAccountId` through `IAccountNames` (add the build to its declared readers in `DomainBoundaryTests`, and make `AddAccountNames` public for the Worker); no revision holds a name or an author. A rename (`PUT /api/v1/account/profile`) stages no message today: decide whether it rebuilds the author's pages, and what a post whose author has no name shows.

*Hand-off from PP5.15:* a publish that moves a post writes a PostRedirect (table Redirects, Posts) in the same commit as its revision, and posts.published says nothing of it, so the build decides from what stands: the post's page now lives at its latest published revision's slug, and the page data and cached copy at every address its Redirects rows lead from (the previous published revision's slug among them) owe removal and a purge, unless another post is live there. The build may read Redirects and Posts.UpdatedOn (the dateModified, and "Updated on" when set; datePublished is FirstPublishedAt): only a publish writes them, unlike the working copy. Serving the 301s is PP8.9's.

*Hand-off from PP6.7:* a page names a photo's files by today's folder (`MediaDerivatives.Folder`) and the photo's current plan,
which the sweep never removes. A file no plan names any more - a pin a focal move left, an earlier `SpecVersion`'s folder - is
swept seven days after it became unused (`MediaSweep.GracePeriod`), so a page built before a move must be rebuilt, and the
edge purged, within that week, or it names a pin that is gone. A focal move today stages no page build: decide whether it
should, here or at PP9.5.

### PP7.12 Atomic pointer switch, warm-up, and rollback

```text
SCOPE: Add the per-site live page-data pointer, switched atomically after a build completes, warm Redis with
the new version, mark the post live and record the live URL, and support rollback to a
previous version.
CONSTRAINT: ARCH-006, POST-009.
RESTRICTION: Readers never see a mix of versions. Keep the last N versions (DECIDE N=5) and purge older ones.
Edge purge is added in PP9.5; until then, local caches only.
BEHAVIOR: Plan, wait for approval, implement with concurrency tests.
```

*Hand-off from PP5.14:* marking the post live moves `Publishing` (4) to `Published` (2), and nothing else does.

*Hand-off from PP5.15:* a post published, moved, and published again before its first build confirms leaves a redirect from an address no reader saw and an "Updated on" date minutes after its first published one, because "last shown" is read as the latest published revision. The redirect is harmless (a live post beats it); if the early date matters, decide it here, where "live" first means something, for example by keeping `UpdatedOn` empty until a post has been `Published`.

### PP7.13 Page-data read endpoint

```text
SCOPE: Add the internal page-data endpoint in PantryPress.Site: given the reader's host - which the SSR server sends
in X-PP-Reader-Host with the internal service token, and which the Site's host resolution reads on this call only with
that token (public-endpoints.md; this prompt owns that hop, locally and deployed) - and a path, resolve
the site, follow the live pointer, and return that route's page data from Redis, falling back to blob, with
ETag. A Live site with no page data yet answers 503 site-coming-soon, as Provisioning does (tenant-provisioning
G-01, until PP9.5a provisions every new site).
CONSTRAINT: ARCH-003, ARCH-007, ARCH-013, PNFR-002, SITE-008; add-public-endpoint.
RESTRICTION: Callable only by pantrypress-site with the internal service token, compared in constant time; an empty
or unset token matches nothing. Its path is also outside Front Door's site-API route, because that route lists the
public paths one by one rather than /api/public/* (this prompt changes site_api_paths in the Terraform; PP9.2 keeps
it so).
No SQL on the request once the host map is warm. Paths are normalized; traversal is impossible.
BEHAVIOR: Plan, wait for approval, implement with tests, including serving with SQL stopped.
```

### PP7.13a SSR request path

```text
SCOPE: In pantrypress-site, wire route resolvers to the page-data endpoint with an in-process LRU, set
Cache-Control for edge caching, and render the neutral 404 for unknown hosts and the SITE-008 and SEO-007
status pages (503 with Retry-After, 410), the coming-soon page for a Live site with no page data yet included (G-01).
The SSR server reads the reader's host only as public-endpoints.md allows (locally the Host; behind Front Door the
edge-proven X-PP-Reader-Host) and passes it on with the internal service token; it never chooses a site. The
in-process LRU and every other cache key on the resolved host or site id, never on the inbound Host, which every tenant
shares behind Front Door, with a two-site test that A's entry is missed as B when both arrive with the same
connection Host. Angular SSR's allowedHosts is ['*'] and trustProxyHeaders stays off; canonical and og:url addresses
come from page data, never from the request URL. The page's 301 to the canonical host is answered here.
CONSTRAINT: PP-D02, ARCH-003, ARCH-007, SITE-008, SEO-007; rendering.md.
RESTRICTION: One page-data fetch per request. Timeouts render a themed-neutral error, never a stack trace.
UTILIZATION: public-site-reviewer.
BEHAVIOR: Plan, wait for approval, implement with tests per status and with the site API stopped.
```

### PP7.13b Post preview token and page data

```text
SCOPE: Issue a signed, expiring, site-bound preview token for one post's working copy, and let the page-data endpoint build
that route's page data from it, in memory, when the SSR server presents a valid token.
CONSTRAINT: POST-008, PP-D04, PSEC-001; sites.md ("Preview"); Template B.
RESTRICTION: Drafts never reach stored page data, the pointer, Redis, the LRU, or the edge: a preview is private, no-store, and
noindex. A token names its site and post, reads nothing else, and is refused for another site's host. Issuing follows the
post's own reach (SITE-010). No model call, no SQL from the SSR server.
UTILIZATION: site-isolation-auditor, public-site-reviewer, api-contract-checker.
BEHAVIOR: Plan, wait for approval, implement with expiry, tampering, and two-site tests including the host-header tricks.
PP10.7 reuses the token for design drafts.
```

### PP7.13c Preview in the post editor

```text
SCOPE: Add Preview beside Publish in the post editor and in the publish panel: save first, then open the draft as readers
would see it.
CONSTRAINT: POST-008, BIZ-001; Template H; add-admin-component.
RESTRICTION: Never the primary action. Says it is a preview only the blogger can open, and when its link stops working.
UTILIZATION: design-review.
BEHAVIOR: Plan, wait for approval, implement with a Playwright flow.
```

### PP7.14 Renderer audit and golden-file policy

```text
SCOPE: Audit PP7 against RND-001–008, POST-008, ARCH-003–007, 012, 013, THM-001 (Market preset), and THM-007, and document the
golden-file update policy. Report only, except the policy document.
CONSTRAINT: Template L.
UTILIZATION: public-site-reviewer, architecture-reviewer, test-gap-analyzer.
BEHAVIOR: Return findings and PP7 checkpoint evidence. Wait for approval before fixes.
```

## PP8 — Site structure and SEO

### PP8.1 Taxonomy page-data model

```text
SCOPE: Define page data for category and tag listings from published revisions, with stable slugs and counts.
CONSTRAINT: POST-004, ARCH-014; add-render-artifact.
RESTRICTION: Built from published revisions only; drafts never appear.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP8.1a Section library

```text
SCOPE: Add the shared section library (customization spec section 13.3): section types, typed options and
limits, page-data shapes, and SSR components for featured recipe, latest posts, category row, recipe grid,
about strip, newsletter signup, and start-here links.
CONSTRAINT: PP-D18, SITE-011, THM-007; add-render-artifact and add-theme-component.
RESTRICTION: Sections read only their page-data slice; no per-request queries. Typed options only, no
per-section colors or fonts: sections inherit design settings. The newsletter section reuses the signup form
slot that PP13.5 fills.
BEHAVIOR: Plan, wait for approval, implement with golden and axe tests per section type.
```

### PP8.2 Home page

```text
SCOPE: Render the home page as the ordered list of homepage sections from site settings, using the PP8.1a
section library, with pagination for the latest-posts section.
CONSTRAINT: RND-001, SITE-011; add-render-artifact.
RESTRICTION: Derived artifact rebuilt after publish; no per-request queries.
BEHAVIOR: Plan, wait for approval, implement with golden tests.
```

### PP8.3 Category, tag, and archive pages

```text
SCOPE: Render paginated category, tag, and date archive pages.
CONSTRAINT: RND-001, ARCH-014; add-render-artifact.
RESTRICTION: Rebuild only affected pages after a publish.
BEHAVIOR: Plan, wait for approval, implement with tests for incremental rebuild.
```

### PP8.4 Site pages

```text
SCOPE: Add SitePage (About, Contact, Privacy, Disclosure, Accessibility, Terms, and a few custom pages) using the
PP5 block document and editor, with publish and unpublish, and page data for each page.
CONSTRAINT: SITE-007; Template C and B.
RESTRICTION: Recipe card blocks are not allowed on site pages. No raw HTML.
BEHAVIOR: Plan, wait for approval, implement with two-site tests.
```

### PP8.4a Section blocks on site pages

```text
SCOPE: Let site pages embed any PP8.1a section as a block, with the section's typed options edited in the
block's settings panel, and include section data in the page's page data.
CONSTRAINT: PP-D18, SITE-007, SITE-011, POST-002; add-editor-block.
RESTRICTION: Section blocks are allowed on site pages only, not posts. A page republishes its section data
when the source content changes, through the existing rebuild path.
BEHAVIOR: Plan, wait for approval, implement with editor, render, and rebuild tests.
```

### PP8.4b Page blocks: intro, FAQ, and social links

```text
SCOPE: Add the intro-with-photo, FAQ, and social-links page blocks for site pages, with optional FAQPage
JSON-LD per FAQ block.
CONSTRAINT: POST-011, MED-003, SITE-006; add-editor-block.
RESTRICTION: Site pages only. FAQ is capped at 20 pairs, plain text answers with links only. FAQPage JSON-LD
is off by default. Social links come from settings, not per-block URLs.
BEHAVIOR: Plan, wait for approval, implement with golden, axe, and Rich Results tests.
```

### PP8.5 Legal page templates

```text
SCOPE: Provide platform templates for Privacy, Disclosure, Accessibility, and Terms that prefill from site
settings and enabled integrations.
CONSTRAINT: SITE-007, CMP-004, CMP-006.
RESTRICTION: Templates are marked "review before publishing" and are not legal advice.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP8.5a About and Start here templates

```text
SCOPE: Provide About and Start here page templates (customization spec section 13.4) that prefill from site
settings with clearly marked placeholders and create draft pages.
CONSTRAINT: SITE-012, SITE-007; Template C.
RESTRICTION: Templates are starting content only; nothing is locked. Placeholders block publishing until
replaced (publish readiness check).
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP8.6 Navigation menus

```text
SCOPE: Render header and footer menus from settings with defaults derived from categories and pages.
CONSTRAINT: SITE-006; add-theme-component.
RESTRICTION: Max depth 2. Keyboard accessible without JavaScript.
BEHAVIOR: Plan, wait for approval, implement with axe tests.
```

### PP8.7 Meta, Open Graph, and Pinterest tags

```text
SCOPE: Render title, description, canonical, Open Graph, Twitter, and Pinterest rich-pin tags on every page.
CONSTRAINT: SEO-001.
RESTRICTION: Canonical always uses the site's canonical host.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Hand-off from PP6.1b:* `og:image` and the Twitter/X card image are the featured image; the pinnable image (2:3) is what
Pinterest saves, with its words as the pin description and the post's title when it has none. Both are frozen in format 3.

### PP8.8 Sitemap, image sitemap, robots, and RSS

```text
SCOPE: Generate sitemap.xml (with image entries and a sitemap index when large), robots.txt, and RSS feeds per
site and per category after each publish.
CONSTRAINT: SEO-002; add-render-artifact.
RESTRICTION: Exclude unpublished, suspended, and trial-expired content. robots.txt disallows everything for
non-Live statuses.
BEHAVIOR: Plan, wait for approval, implement with validator tests.
```

### PP8.9 Redirect manager

```text
SCOPE: Extend the PP5.15 redirect table into a redirect manager: CRUD, bulk CSV import, loop and chain
detection, and serving 301s from the Site host.
CONSTRAINT: SEO-003; Template B; add-public-endpoint for serving.
RESTRICTION: Redirects are site-scoped. Only same-site or https absolute targets.
BEHAVIOR: Plan, wait for approval, implement with loop, chain, and isolation tests.
```

*Hand-off from PP5.15:* the table is `Redirects` (`PostRedirect`, Posts module): `FromSlug` to a **post id**, never to an address, written only by that post's publishes under its lock, unique per `(SiteId, PostId, FromSlug)` and not per address, because two posts may each have left the same one. Serve by these rules: a post live at a path always beats a redirect from it (which also settles the one race PP5.15 leaves, a redirect from an address another post went live at first); among several redirects from one address to live posts, the newest wins; a redirect to a post that is not live serves nothing. Manual redirects (a path or an https target) need a target column and an "exactly one target" check, a move of the type out of Posts if the manager is a module of its own, and a reserved-word rule for `FromSlug` (PP8's routes come first). Renamed categories and tags leave no redirect yet (PP5.5's hand-off), nor does a site page (PP10). The page build owes the old path's purge when a redirect is made (PP7.11), and serves redirects from page data it builds from this table, never from SQL on a reader's request.

### PP8.10 Search index build

```text
SCOPE: Build a per-site search index file after each publish (title, summary, categories, ingredients).
CONSTRAINT: SEO-006; add-render-artifact.
RESTRICTION: Public content only. Size budget per site (DECIDE).
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP8.11 Search page and client

```text
SCOPE: Render a search page with a small client that queries the index file, plus a no-JS fallback that links
to categories.
CONSTRAINT: SEO-006, ARCH-008.
RESTRICTION: No server query endpoint.
BEHAVIOR: Plan, wait for approval, implement with Playwright tests.
```

### PP8.12 Verification fields and IndexNow

```text
SCOPE: Render Search Console and Pinterest verification meta tags from settings and submit changed URLs via
IndexNow after publish.
CONSTRAINT: SEO-005; Template F for IndexNow.
RESTRICTION: Verification values are validated tokens, not free HTML.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP8.13 404 and error pages per theme

```text
SCOPE: Render themed 404 and error pages per site with search and popular links.
CONSTRAINT: RND-001.
RESTRICTION: Unknown hosts still get the neutral platform 404, not a themed one.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP8.14 SEO audit

```text
SCOPE: Audit PP8 against SEO-001–007, SITE-006–007, and ARCH-014, including a Rich Results validation run on
sample posts. Report only.
CONSTRAINT: Template L.
UTILIZATION: public-site-reviewer, test-gap-analyzer.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP9 — Edge delivery

### PP9.1 Shared platform module

```text
SCOPE: Write the Terraform platform stack for the resources shared with CreatorPantry (PP-D16): the Front Door
Standard profile, the Container Apps environment with its VNet, and the Log Analytics and Application Insights
workspace, for the non-production environment. Document how CreatorPantry references them as existing.
CONSTRAINT: PP-D13, PP-D16, OPS-001; docs/infrastructure plan and runbook.
RESTRICTION: Shared resources only: no SQL, Redis, storage, Key Vault, or DNS here. No production apply. No
credential literals.
BEHAVIOR: Show the plan and cost, wait for approval, generate, validate with terraform plan, and report.
```

Starting point (2026-10-24): `docs/infrastructure/terraform/platform/` already exists, validated but never applied
(OPS-001 and D-16 closed). This prompt reviews it against the scope, runs `./run.ps1 platform dev plan`, and
applies dev after approval. The privatelink DNS zones live here too, because a VNet can link only one zone of each
name.

### PP9.1a Azure DNS and wildcard record

```text
SCOPE: Write the IaC for PantryPress's own pantrypress.app Azure DNS zone, the wildcard CNAME to the Front Door
endpoint, the apex alias record for the platform home, and the www and app records Front Door redirects to the
apex, for the non-production environment.
CONSTRAINT: PP-D13, PP-D19, SITE-003; docs/infrastructure plan and runbook; OPS-001.
RESTRICTION: No production apply. No credential literals.
BEHAVIOR: Plan, wait for approval, generate, validate with terraform plan, and report.
```

Starting point (2026-10-24): `docs/infrastructure/terraform/pantrypress/dns.tf`. The zone is per environment.
Dev defaults to the child zone `dev.pantrypress.app`, delegated by NS records; prod uses `pantrypress.app`. A
separate registrable domain for dev is the alternative, and keeps dev's blogs cross-site from its admin app as in
prod. Reserve the `dev` slug. Since PP-D19 the zone's apex is this stack's (the platform home), not a marketing
site's: `dns.tf`'s comment saying otherwise is replaced, and an apex takes an alias record, never a CNAME.

### PP9.2 Front Door endpoints, routes, and wildcard TLS

```text
SCOPE: Add IaC for PantryPress's endpoints and routes on the shared Front Door Standard profile: a wildcard
custom domain *.pantrypress.app (managed or Key Vault certificate per current support), the apex pantrypress.app
for the gateway (the platform home, PP-D19) caching only fingerprinted static assets and never a document,
www.pantrypress.app and app.pantrypress.app as 301 redirects to the apex keeping path and query, two origin groups for blogs (pantrypress-site for page routes; PantryPress.Site for
its public paths listed one by one - never the page-data path (PP7.13) - sitemaps, robots.txt, feeds, ads.txt, and
the search index), a PantryPress WAF policy, and
Container Apps ingress IP restrictions allowing only the AzureFrontDoor.Backend service tag.
CONSTRAINT: PP-D13, PP-D16, PP-D19, PSEC-001; docs/infrastructure plan and runbook.
RESTRICTION: Standard tier only (PP-D13); no Premium-only features such as Private Link or managed rule sets.
Never modify CreatorPantry's endpoints or routes. Origins accept traffic only from Front Door's address ranges, a
filter; what proves a request is PantryPress's own is PP9.3's edge secret, never X-Azure-FDID (PP2.14). No
production apply.
BEHAVIOR: Verify current Front Door wildcard certificate options, plan, wait for approval, generate and validate.
```

Starting point (2026-10-24): `docs/infrastructure/terraform/pantrypress/frontdoor.tf` and `apps.tf`. Verified
then: managed certificates cover wildcard domains (GA June 2025) but do not rotate on their own, so the stack
outputs `certificate_expiry`. An external workload-profile environment cannot filter inbound traffic with an NSG,
so the service-tag restriction is each app's ingress allow-list, built from the `AzureFrontDoor.Backend` tag's
IPv4 ranges. Caching is off on every route until PP9.4. Standard's limit of 100 custom domains per profile is
D-13b.

### PP9.3 Origin trust check

```text
SCOPE: Build the owner's PP2.14 decision (public-endpoints.md, "How the reader's host reaches this tier"). In
Terraform, a rule set on PantryPress's sites routes that overwrites X-PP-Reader-Host with the requested hostname and
sets X-PP-Edge to the edge secret from Key Vault, with rotation. In PantryPress.Site's host resolution, read
X-PP-Reader-Host only when X-PP-Edge matches the edge secret in constant time (the SSR hop's token path is PP7.13's),
and answer the neutral 404 to any deployed request with neither proof, health probes excepted. In pantrypress-site,
read the reader's host the same way before passing it on.
CONSTRAINT: PSEC-001, PSEC-004, ARCH-003; edge hardening (PP1.8); public-endpoints.md; tenancy.md rule 5.
RESTRICTION: By secret only: no address, subnet, Front Door range, or X-Azure-FDID (the profile is shared, PP-D16)
stands in for it. The SSR server makes the same check before it passes the host on, holds the edge secret beside its
token, and never forwards X-PP-Edge. An empty or unset secret matches nothing; a non-Development host without one
refuses to start unless it says on purpose it runs without the edge (the TrustNobody pattern). During a rotation
both hosts accept the current and the previous value. The rule set's header value is a literal, so it sits in
Terraform state and is readable by anyone with Reader on the shared profile: record that in the infrastructure
README's exceptions; it tells PantryPress's routes from others, not one operator from another. Never logged or
rendered. ForwardHost and Edge:TrustedProxies:AllowedHosts stay refused; X-Forwarded-Host never names a host.
Exactly one X-PP-Reader-Host value; a list or a repeat is refused. Front Door keeps sending the origin's own Host, so
no tenant host or custom domain is bound at Container Apps. Verify, and record, that the rule set's overwrite replaces
a value the client sent.
UTILIZATION: site-isolation-auditor, public-site-reviewer, integration-reviewer.
BEHAVIOR: Plan, wait for approval, implement with spoofing tests: X-PP-Reader-Host sent straight at the origin with
and without a forged or stale edge secret, a client's own X-PP-Reader-Host through a genuine Front Door hop, a list
and a repeated header, a valid FDID from another route or profile, X-Forwarded-Host and its kin, and every two-site
host trick through the proven path.
```

### PP9.4 Caching rules

```text
SCOPE: Define Cache-Control per response (SSR HTML with a long shared TTL and explicit purge, short browser
TTL; assets immutable; feeds and sitemaps short) and Front Door rule sets that honor them and vary only on
host. Resolve the PP-D02 DECIDE: verify whether Front Door can serve stale content on origin errors.
CONSTRAINT: PP-D02, PNFR-002, ARCH-007.
RESTRICTION: Dynamic island endpoints are never cached at the edge unless explicitly marked. Cache keys always
include the domain the reader asked for: verify Front Door keys on the requested domain, never on the origin host
header, which every tenant shares (PP2.14).
BEHAVIOR: Plan, wait for approval, implement with header tests and an IaC diff.
```

### PP9.5 Cache purge gateway

```text
SCOPE: Add a typed gateway for Front Door purge by host and path, and call it from the pointer switch for the
affected URLs.
CONSTRAINT: POST-009; Template F.
RESTRICTION: Purges are batched, idempotent, and never wildcard across hosts. No live call in default CI.
BEHAVIOR: Verify the current purge API, plan, wait for approval, implement with fake tests.
```

### PP9.5a Site provisioning

```text
SCOPE: Close tenant-provisioning G-01. A new site starts Provisioning; a sites.provision outbox job gives it its
default design and settings, builds its first page data, purges its host, and moves it to Live, refreshing the host
map through the outbox. Prove SITE-003: a site created through the API answers over HTTPS at {slug}.{zone} within 60
seconds.
CONSTRAINT: SITE-003, SITE-008; tenant-provisioning.md; tenancy.md ("Tenant root": a status change refreshes the host
map); add-background-job.
RESTRICTION: Idempotent and resumable: a provisioning job that runs twice leaves one site, one first build, and one
purge. Until PP11.4's theme snapshot exists, the default design is the built-in one. One seam; split if the design
defaults need their own.
UTILIZATION: site-isolation-auditor, architecture-reviewer.
BEHAVIOR: Plan, wait for approval, implement with tests, including a timed check against a deployed environment.
```

### PP9.6 Security headers and per-site CSP

```text
SCOPE: Generate HSTS, X-Content-Type-Options, Referrer-Policy, Permissions-Policy, and a per-site CSP from the
site's enabled integrations, served on every public response.
CONSTRAINT: PSEC-002, PP-D11; public-endpoints.md.
RESTRICTION: Default CSP allows no third-party origins. Integration prompts later add origins only through the
generator.
BEHAVIOR: Plan, wait for approval, implement with tests per integration combination.
```

### PP9.7 BFF cookie hardening

```text
SCOPE: Ensure the gateway session cookie is __Host- prefixed, host-only, Secure, HttpOnly, and SameSite Lax
or stricter, and that no PantryPress host can set or read it. Since PP-D19 the cookie lives on the apex: prove
in Chromium, Firefox, and WebKit that it is kept and sent there with pantrypress.app treated as a public suffix,
and never sent to a blog subdomain, before the Public Suffix List entry is submitted.
CONSTRAINT: PSEC-003, PP-D13, PP-D19 (ADR 0019); gateway.md and auth.md.
RESTRICTION: Do not break existing sign-in. Verify antiforgery still works.
BEHAVIOR: Plan, wait for approval, implement with cookie-tossing tests from a sibling subdomain.
```

### PP9.8 WAF custom rules and rate limits

```text
SCOPE: Add a Front Door Standard WAF policy with custom rules (rate limits per client IP, geo or IP block
lists, and blocks for obviously malicious paths), plus application rate limits on
public dynamic endpoints per IP, per site, and global, and a global cap on host-map lookups that miss the cache, so a
flood of random hosts under the zone cannot drive SQL (PP2.14).
CONSTRAINT: PSEC-001; existing rate limiting.
RESTRICTION: Rendered pages are never rate-limited at the origin in a way that breaks a viral spike served from cache.
BEHAVIOR: Plan, wait for approval, implement with tests and an IaC diff.
```

### PP9.9 Degraded-mode proof

```text
SCOPE: Prove ARCH-007: with SQL, ApiService, and the Worker stopped, SSR pages still render from page data;
with pantrypress-site or PantryPress.Site stopped, cached pages still load from the edge; and dynamic
islands show a polite degraded state.
CONSTRAINT: ARCH-007, PNFR-001.
RESTRICTION: Test and fix only what fails; no new features.
UTILIZATION: aspire-monitoring.
BEHAVIOR: Plan the fault-injection run, wait for approval, run it, fix, and report evidence.
```

### PP9.10 Edge audit

```text
SCOPE: Audit PP9 against ARCH-007, PSEC-001–003, PNFR-001–002, and POST-009, including publish-to-live timing
in staging. Report only.
CONSTRAINT: Template L.
UTILIZATION: public-site-reviewer, integration-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP10 — Admin experience and "Launch my blog"

### PP10.1 Site settings area

```text
SCOPE: Add the site settings area to pantrypress-admin: routes, a typed SiteSettingsApiService, and navigation.
CONSTRAINT: Template H; frontend.md.
RESTRICTION: No HttpClient in components.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Hand-off from PP5.17:* the Owner's review switch ("Authors' posts need a review before they go live") belongs in this area: `PUT /api/v1/sites/{siteSlug}/review-policy` with `{ reviewRequired }` (Owner only, `[Idempotent]`, `changed: false` on a repeat, 409 `site-changed` on a concurrent change), read back as the site's `reviewRequired`. Say plainly that turning it off leaves waiting posts waiting, and that an author's schedule set before it was turned on will not publish. PP10.4's settings update writes the same `Sites` row, so it should answer a lost race with the same `site-changed`.

### PP10.2 Site overview screen

```text
SCOPE: Site overview: live URL, status, recent posts, pending moderation count placeholder, and next
recommended action.
CONSTRAINT: BIZ-002; Template H.
RESTRICTION: All five data states.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP10.3 Site identity and author settings screen

```text
SCOPE: Edit name, tagline, logo, favicon, author profile, and social links with autosave.
CONSTRAINT: SITE-006, PNFR-007; Template H.
RESTRICTION: Saving rebuilds affected page data and purges the edge; the screen shows "updating your blog" progress.
BEHAVIOR: Plan, wait for approval, implement.
```

*Hand-off from PP5.19a:* a person's name is their account's, one for every blog. If an author profile gives a blog a name of its own, decide here whether it wins over the account's on that blog, and keep it past the membership (a removed member's posts still name them).

### PP10.4 Settings update endpoint and refresh trigger

```text
SCOPE: Add PUT for site settings sections with concurrency, and enqueue a page-data rebuild and edge purge when render-relevant
settings change.
CONSTRAINT: SITE-006, ARCH-012; Template B.
RESTRICTION: One endpoint per settings section; no generic patch-anything endpoint.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Hand-off from PP7.1:* a page-data version names the settings it was built from as `SiteSettingsVersion`, a SHA-256 of the
settings that reach page data, `None` until one does. A render-relevant setting saved here must move it, or a rebuild names
the version already live and changes nothing; decide whether these settings join the theme snapshot's `settingsHash` (PP11.4)
or have a digest of their own beside it, which would be a new tagged part of `PageDataVersion`.

### PP10.5 Navigation and homepage sections screen

```text
SCOPE: Edit menus and homepage sections with keyboard reorder (no drag-only): add a section from the PP8.1a
library, edit its typed options, hide, reorder, and preview.
CONSTRAINT: SITE-006, SITE-011; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP10.6 Preset picker with preview

```text
SCOPE: Pick a design preset and preview it against the creator's own latest posts before applying. PP11.17
later grows this screen into the full customizer.
CONSTRAINT: THM-004; Template H.
RESTRICTION: Preview is rendered by the SSR server from draft settings behind a signed, expiring preview
token; never cached at the edge and never indexable.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP10.7 Preview rendering endpoint

```text
SCOPE: Issue a signed, expiring preview token for a design-settings draft, and let the page-data endpoint
apply the draft settings when the SSR server presents a valid token.
CONSTRAINT: THM-004; Template B.
RESTRICTION: Preview responses are private, no-store, and noindex. A token works for one site only.
BEHAVIOR: Plan, wait for approval, implement with expiry and isolation tests.
```

### PP10.8 Slug rename

```text
SCOPE: Rename a site slug within the yearly limit, keep the old host redirecting for 12 months, and hold it
from reissue.
CONSTRAINT: SITE-004; Template B.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP10.9 "Launch my blog" flow

```text
SCOPE: Add the guided first-run flow: pick a name and subdomain, pick a theme, set identity, write or import a
first post (with a sample recipe option), publish, and see the live site. Theme choice means a preset. The
flow also creates About and Start here as drafts from the PP8.5a templates.
CONSTRAINT: BIZ-002; Template H.
RESTRICTION: Orchestrates existing facades only. Save, exit, and resume work at every step.
BEHAVIOR: Plan, wait for approval, implement with end-to-end tests.
```

### PP10.10 Admin experience audit

```text
SCOPE: Audit PP10 against BIZ-002, THM-004, SITE-004, and SITE-006, including a timed
new-account run. Report only.
CONSTRAINT: Template L.
UTILIZATION: design-review, api-contract-checker.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP11 — Site design and accessibility

This phase builds PP-D17. Read `docs/requirements/pantrypress-customization-spec.md` before each prompt; section
numbers below refer to it. Use the Studio mockup (`pantrypress-studio-mockup.html`) as the visual reference only.

### PP11.1 Design settings schema

```text
SCOPE: Add the versioned SiteThemeSettings document (spec section 3) as a typed record on the site, with enums in
kebab-case JSON, defaults, a validator for every range, enum, and text limit, and a migration.
CONSTRAINT: PP-D17, THM-002, THM-011, SITE-006; add-site-entity.
RESTRICTION: No free-form CSS, HTML, or URLs except the announcement link (https or site-relative). Invalid input is
rejected with a plain message, never silently coerced. No rendering changes in this prompt.
BEHAVIOR: Plan, wait for approval, implement with validation tests and a two-site test.
```

### PP11.2 Color engine

```text
SCOPE: Implement spec section 5 as pure domain functions: tones, WCAG luminance and ratio, mix, towards, inkOn,
derived light and dark tokens, rejection of unfixable colors with a suggested shade, and the contrast report.
CONSTRAINT: THM-005, THM-003.
RESTRICTION: Deterministic and dependency-free. No UI. Tone tables match the spec exactly.
BEHAVIOR: Plan, wait for approval, implement with unit tests, including 500 random brand colors per tone and the
#888888 rejection case.
```

### PP11.3 Curated font registry

```text
SCOPE: Add the self-hosted font registry from spec section 6.1: WOFF2 subsets, weights listed, @font-face
generation, fallback stacks, display weight and tracking per heading font, and preload rules.
CONSTRAINT: THM-006, RND-007.
RESTRICTION: Licenses permit self-hosting; record them. No Google Fonts calls at runtime. At most 4 font files per page.
The script face loads only when the sign-off or index card needs it.
BEHAVIOR: Plan, wait for approval, implement with a budget test.
```

### PP11.4 Theme snapshot builder and history

```text
SCOPE: Build the ThemeSnapshot (spec section 3.3) from settings on apply: tokens, attributes, fonts, sanitized text,
sections, contrast report, and settings hash. Keep the last 20 snapshots per site with restore.
CONSTRAINT: PP-D17, THM-004, THM-005, THM-007; Template B.
RESTRICTION: Snapshots are immutable. Apply and restore go through the outbox and trigger the existing edge purge.
BEHAVIOR: Plan, wait for approval, implement with tests and a two-site test.
```

*Hand-off from PP7.1:* the applied snapshot's `settingsHash` is what page data names its settings by
(`SiteSettingsVersion.FromSettingsHash`, a SHA-256), so a restore that brings back a snapshot exactly names the same page-data
version again (CUS-T12). Keep it a SHA-256 of a canonical writing of the settings. But the renderer reads the snapshot, which
also holds what the server derives - contrast-corrected colors, fonts, defaults an entitlement falls back to (THM-012) - so
one `settingsHash` can render differently after a downgrade or a change in how tokens are derived. Decide whether page data
names the snapshot's own content hash instead; `SiteSettingsVersion` takes any SHA-256, so no Rendering code changes.

### PP11.5 SSR snapshot injection

```text
SCOPE: Make the SSR site write the active snapshot onto the site root: shared and light tokens inline, dark tokens
in a generated style block with the auto media query, data-* attributes, and the dropcap class. Preview
renders the draft snapshot.
CONSTRAINT: THM-007, PP-D08, ARCH-012; add-render-artifact.
RESTRICTION: Snapshot comes from page data only. No customization JavaScript reaches the browser.
UTILIZATION: public-site-reviewer.
BEHAVIOR: Plan, wait for approval, implement with golden files for the Market defaults.
```

### PP11.6 Brand and logo options

```text
SCOPE: Render site name, tagline, monogram, the four mark shapes, logo replacement of the mark, and the generated
favicon fallback (spec section 8).
CONSTRAINT: THM-002, THM-011; add-theme-component.
RESTRICTION: Logo formats per the open decision (default raster only).
BEHAVIOR: Plan, wait for approval, implement with golden and axe tests.
```

### PP11.7 Type, shape, and surface options

```text
SCOPE: Apply heading and body fonts, body size, heading scale, drop cap, corner and photo radius, the four button
styles, and the five background textures (spec sections 6.2, 6.3, 9).
CONSTRAINT: THM-002, THM-003, THM-006; add-theme-component.
RESTRICTION: Textures sit only on the page background, never under text panels. Tokens only.
BEHAVIOR: Plan, wait for approval, implement with golden tests for each value and axe tests.
```

### PP11.8 Header styles and announcement bar

```text
SCOPE: Implement the five header styles and the announcement bar with optional link (spec section 10).
CONSTRAINT: THM-008, THM-011; add-theme-component.
RESTRICTION: Minimal collapses navigation into an accessible menu button at every width. No hydration except that button.
BEHAVIOR: Plan, wait for approval, implement with golden tests at 360, 600, 900, and 1280px and axe tests.
```

### PP11.9 Post layout: sidebar, width, and hero styles

```text
SCOPE: Implement sidebar right, left, and none; text width 600–860px; and the four hero styles, including the
title-overlay contrast check over the image focal area with fallback to split (spec section 11).
CONSTRAINT: THM-008, MED-003; add-theme-component.
RESTRICTION: Breakpoints are container queries on the site root. The overlay check runs at snapshot or page-data build
time, not in the browser.
BEHAVIOR: Plan, wait for approval, implement with golden, axe, and fallback tests.
```

### PP11.10 Recipe badges and chef note fields

```text
SCOPE: Add Recipe.badges (max 4, closed list) and Recipe.chefNote (max 280 characters) to the recipe model, API,
revisions, and recipe editor, and map diet badges into JSON-LD only when the diet field agrees.
CONSTRAINT: RCP-010, RCP-007, RCP-008; add-recipe-feature.
RESTRICTION: Badges are a closed enum. The note is plain text. No rendering in this prompt.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP11.11 Recipe card and step styles

```text
SCOPE: Render the classic, magazine, and index card styles, the three step styles, badges, the chef note, and the
custom jump-button label (spec section 12).
CONSTRAINT: THM-009, RND-003, RND-004; add-theme-component.
RESTRICTION: Every style keeps jump, print, scaling, units, cook mode, and the nutrition disclaimer. JSON-LD must be
byte-identical across styles.
BEHAVIOR: Plan, wait for approval, implement with golden tests per style, axe tests, and the JSON-LD identity test.
```

### PP11.12 Sections and order

```text
SCOPE: Render post modules after the recipe card in the saved order with visibility, plus the gallery,
inline-signup, ads, and related-row switches (spec section 13).
CONSTRAINT: THM-010, MON-002; add-theme-component.
RESTRICTION: Ratings and comments cannot be hidden on recipe posts. No ad slot ever renders inside the recipe card.
BEHAVIOR: Plan, wait for approval, implement with order, visibility, and ad-placement tests.
```

### PP11.13 Personal touches

```text
SCOPE: Render the handwritten sign-off and apply the newsletter heading and button text to all three signup forms
(spec section 14).
CONSTRAINT: THM-011, ENG-005; add-theme-component.
RESTRICTION: Plain text only, HTML-encoded. Forms keep working without JavaScript.
BEHAVIOR: Plan, wait for approval, implement with golden tests.
```

### PP11.14 Design presets

```text
SCOPE: Add the six presets from spec section 7.3 as data, apply and reset behavior, and presetId tracking (cleared
on any later edit).
CONSTRAINT: THM-001, PP-D17.
RESTRICTION: Presets are values over the shared component tree, never forks. Preset names stay DECIDE until confirmed.
BEHAVIOR: Plan, wait for approval, implement with a test that every preset validates and builds a snapshot.
```

### PP11.15 Customizer API

```text
SCOPE: Add endpoints to read settings, save a draft, validate with the contrast report, apply, discard, list
snapshots, and restore.
CONSTRAINT: THM-004, THM-005; Template B.
RESTRICTION: Owner and Editor roles only. Drafts never reach the edge. Idempotent apply.
UTILIZATION: api-contract-checker.
BEHAVIOR: Plan, wait for approval, implement with endpoint, role, and two-site tests.
```

### PP11.16 Customizer screen: groups and controls

```text
SCOPE: Build the customizer screen with the ten collapsible groups in spec order (Starting look, Brand and logo,
Color, Typography, Shape and surface, Header, Post layout, Recipe card, Sections and order, Personal
touches), the contrast badge, and keyboard reordering for sections.
CONSTRAINT: THM-002, THM-005; Template H.
RESTRICTION: Progressive disclosure: only the first two groups open by default. No drag-only interactions.
UTILIZATION: design-review.
BEHAVIOR: Plan, wait for approval, implement with component and axe tests.
```

### PP11.17 Customizer screen: live preview, apply, and revert

```text
SCOPE: Connect the PP10.6 preview to the customizer so each change re-renders the draft against the blogger's
latest post, then add Apply, Discard, and the snapshot history with Revert.
CONSTRAINT: THM-004; Template H.
RESTRICTION: Preview uses the PP10.7 signed token, is no-store and noindex, and never touches the live snapshot.
BEHAVIOR: Plan, wait for approval, implement with end-to-end tests.
```

### PP11.18 Combination test matrix, budgets, and theme release

```text
SCOPE: Automate spec section 18 (CUS-T01 to CUS-T15) in CI: overflow checks at four widths for every option value,
axe for every preset in both modes, the color property test, budget and font-count checks per preset, and
Lighthouse mobile on sample posts. When a build changes theme components, purge affected sites through the
existing throttled job.
CONSTRAINT: THM-003, THM-013, RND-007, PNFR-003, PNFR-005, ARCH-012.
RESTRICTION: The build fails on any budget or serious accessibility breach. Golden files change only deliberately.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP11.19 Site design audit

```text
SCOPE: Audit PP11 against PP-D17, THM-001–013, RCP-010, RND-007, and CMP-006, with a manual keyboard and
screen-reader pass on every preset. Report only.
CONSTRAINT: Template L.
RESTRICTION: No code changes.
UTILIZATION: public-site-reviewer, design-review.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP12 — Ratings and comments

### PP12.1 Audience module and Rating entity

```text
SCOPE: Create Modules/Audience/ in PantryPress.Domain and add site-owned Rating (SiteId, PublishedPostId, stars, optional review
text, display name, status, hashed fingerprint, timestamps).
CONSTRAINT: ENG-001, PP-D06; Template C.
RESTRICTION: No raw IP stored. Personal data columns encrypted per PSEC-005.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

### PP12.2 Comment entity

```text
SCOPE: Add site-owned Comment with one level of replies, author name, email (encrypted), creator-reply
flag, and status pending | approved | spam | trash.
CONSTRAINT: ENG-002, PSEC-005; Template C.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

### PP12.3 Spam challenge gateway

```text
SCOPE: Add a typed gateway for the spam challenge (default Cloudflare Turnstile) server-side verification, and
require it on account sign-up as well as on reader forms.
CONSTRAINT: ENG-003, ACCT-003, BIZ-009 (on sign-up before public sign-up opens; PP1.2 deferred it here); Template F.
RESTRICTION: Fail closed to "held for moderation", never to "approved".
BEHAVIOR: Verify the current API, plan, wait for approval, implement with fake tests.
```

### PP12.4 Spam heuristics

```text
SCOPE: Implement honeypot, minimum time-to-submit, link count, and per-IP and per-site rate rules as a
deterministic spam score.
CONSTRAINT: ENG-003.
BEHAVIOR: Plan, wait for approval, implement with table tests.
```

### PP12.5 Submit rating endpoint

```text
SCOPE: Add POST /api/public/ratings on the Site host: Host-derived site, post slug, stars, optional review.
CONSTRAINT: ENG-001, PSEC-004; add-public-endpoint.
RESTRICTION: No site identifier in the payload. Best-effort one rating per reader.
UTILIZATION: add-public-endpoint; public-site-reviewer.
BEHAVIOR: Plan, wait for approval, implement with spam, duplicate, and two-site tests.
```

### PP12.6 Submit comment endpoint

```text
SCOPE: Add POST /api/public/comments with first-time-commenter hold, spam scoring, and challenge verification.
CONSTRAINT: ENG-002, ENG-003; add-public-endpoint.
RESTRICTION: Comment text is plain text, rendered encoded; links become rel="nofollow ugc".
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP12.7 Dynamic islands for ratings and comments

```text
SCOPE: Serve approved comments and rating summaries as cached JSON fragments, rendered by @defer (hydrate on
viewport) Angular islands, with forms that work without JavaScript.
CONSTRAINT: ENG-008, ARCH-008.
RESTRICTION: Fragments are cached and invalidated on moderation; updates visible within 60 seconds.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP12.8 AggregateRating in structured data

```text
SCOPE: Add AggregateRating to the recipe JSON-LD from approved ratings only, refreshed in page data on a debounce with an edge purge.
CONSTRAINT: RND-005; rendering.md.
RESTRICTION: Omit it entirely when there are no ratings. Never seed or fabricate.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP12.9 Moderation endpoints

```text
SCOPE: Add authenticated list, approve, spam, trash, bulk action, and creator reply endpoints.
CONSTRAINT: ENG-004; Template B.
BEHAVIOR: Plan, wait for approval, implement with isolation tests.
```

### PP12.10 Moderation queue UI

```text
SCOPE: Moderation queue screen with filters, bulk actions, keyboard support, and inline reply.
CONSTRAINT: ENG-004; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP12.11 Moderation digest notification

```text
SCOPE: Send a daily in-app and email digest of pending comments using the existing notification seam.
CONSTRAINT: ENG-004; the PP13.1 email gateway and in-app notices.
RESTRICTION: Email sending waits for PP13.1; until then in-app only.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP12.12 Audience audit

```text
SCOPE: Audit PP12 against ENG-001–004, ENG-008, PSEC-004, PSEC-005, and PSEC-007. Report only.
CONSTRAINT: Template L.
UTILIZATION: public-site-reviewer, site-isolation-auditor.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP13 — Newsletter signup and contact

Newsletter **signup and CSV export only**. Composing, configuring, and sending newsletters is out of scope
(PP-D14). There is no sync to any email service.

### PP13.1 Transactional email gateway

```text
SCOPE: Add a typed gateway for Azure Communication Services Email for transactional mail only, with templates
for signup confirmation, contact form delivery, and moderation digest.
CONSTRAINT: PP-D14; Template F. Registered in the Worker, which sends account email from the outbox (PP1.10b), so the
Worker's AddAccountsWorker sendsEmail becomes true wherever the gateway is configured.
RESTRICTION: No bulk or broadcast capability is exposed. No live call in default CI. Deployed account email needs
ApiService's key ring persisted and shared with the Worker first (PP19): the Worker makes the links ApiService checks,
and refuses to start sending outside Development without it (PP1.12).
BEHAVIOR: Verify the current API, plan, wait for approval, implement with fake tests.
```

### PP13.2 Subscriber entity

```text
SCOPE: Add site-owned Subscriber (SiteId, email encrypted, optional first name, status pending | confirmed
| unsubscribed, consent text, consent time, source page, confirmation token hash).
CONSTRAINT: ENG-005, CMP-003, PSEC-005; Template C.
RESTRICTION: Unique per site and email. No cross-site subscriber identity.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

### PP13.3 Signup endpoint

```text
SCOPE: Add POST /api/public/subscribe: create or refresh a pending subscriber and send the confirmation email.
CONSTRAINT: ENG-005; add-public-endpoint.
RESTRICTION: Same response whether or not the email already exists. Rate-limited. Subscriber cap enforced
through the entitlements facade once PP14 lands (until then a configuration constant).
BEHAVIOR: Plan, wait for approval, implement with enumeration, rate-limit, and two-site tests.
```

### PP13.4 Confirm and unsubscribe endpoints

```text
SCOPE: Add confirm and unsubscribe endpoints using single-use tokens, with themed result pages.
CONSTRAINT: ENG-005, CMP-003.
RESTRICTION: Tokens are hashed at rest and expire (DECIDE 7 days).
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP13.5 Signup form components

```text
SCOPE: Add inline, end-of-post, and footer signup form components to every theme, working without JavaScript.
CONSTRAINT: ENG-005; add-theme-component.
BEHAVIOR: Plan, wait for approval, implement with golden and axe tests.
```

### PP13.6 Subscriber list and CSV export

```text
SCOPE: Add the subscriber list screen and a CSV export endpoint including consent metadata.
CONSTRAINT: ENG-006; Template B and H.
RESTRICTION: CSV is the only export path. Owner and Editor only. Export is audited. CSV cells are escaped
against formula injection.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP13.7 Contact form

```text
SCOPE: Add a contact form component and endpoint that emails the creator's verified address with the reader as
Reply-To.
CONSTRAINT: ENG-007; add-public-endpoint.
RESTRICTION: Spam controls from PP12.3–PP12.4. The creator's address is never rendered on the page.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP13.7a Contact page block and template

```text
SCOPE: Add the contact form as a page block (at most one per page) using the PP13.7 component and endpoint,
and the Contact page template (customization spec section 13.4) built around it.
CONSTRAINT: POST-011, SITE-012, ENG-007; add-editor-block.
RESTRICTION: Site pages only. Works without JavaScript. No address shown on the page.
BEHAVIOR: Plan, wait for approval, implement with editor, render, and spam-control tests.
```

### PP13.8 Signup and contact audit

```text
SCOPE: Audit PP13 against ENG-005–007, CMP-003, and PP-D14 (prove no sending or sync capability exists). Report only.
CONSTRAINT: Template L.
UTILIZATION: public-site-reviewer, integration-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP14 — Subscriptions and entitlements

### PP14.1 Billing module and plan catalogue

```text
SCOPE: Create Modules/Billing/ in PantryPress.Domain and a configuration-driven plan catalogue (Starter, Plus, Pro) with every limit
in requirements section 2.3 and BILL-003.
CONSTRAINT: BILL-003, PP-D09; billing.md.
RESTRICTION: Prices live in Stripe; limits live in configuration; neither is hard-coded in features.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

The landing page's pricing reads this catalogue through PPL.15's anonymous route, so the catalogue carries what a
plan card needs (key, name, monthly and annual price, the limits, an optional trial length, and which plan is
recommended) and can be published or withheld by configuration. `docs/features/plans/` holds the recommended
tiers and figures (D-09, D-10); they become configuration here, never code.

### PP14.2 Entitlements facade

```text
SCOPE: Add IEntitlementsFacade answering "may this account or site do X, and what is the limit" for every
BILL-003 capability.
CONSTRAINT: ARCH-010; billing.md.
RESTRICTION: The only place a plan is interpreted.
BEHAVIOR: Plan, wait for approval, implement with tests per capability.
```

### PP14.3 Subscription and integration records

```text
SCOPE: Add platform-scoped AccountSubscription (account, plan, status, trial end, current period, grace state)
and the Stripe integration mapping table.
CONSTRAINT: BILL-002, ARCH-011; Template C variant for account scope.
RESTRICTION: Stripe IDs live only in the integration table.
BEHAVIOR: Defend the data zone, plan, wait for approval, migrate, test.
```

### PP14.4 Stripe gateway

```text
SCOPE: Add a typed Stripe gateway for customers, checkout sessions, customer portal sessions, and subscription reads.
CONSTRAINT: BILL-001, BILL-007; Template F.
RESTRICTION: No card data ever touches PantryPress. No live call in default CI.
BEHAVIOR: Verify the current Stripe API version, plan, wait for approval, implement with recorded tests.
```

### PP14.5 Webhook receiver

```text
SCOPE: Add the Stripe webhook endpoint: verify signature, store the event, de-duplicate by event ID, and enqueue
processing through the outbox.
CONSTRAINT: BILL-002; Template B.
RESTRICTION: The endpoint does no business work inline. Returns 2xx only after durable storage.
BEHAVIOR: Plan, wait for approval, implement with replay and bad-signature tests.
```

### PP14.6 Webhook processor and resync

```text
SCOPE: Process subscription events into AccountSubscription and add an on-demand resync from Stripe state.
CONSTRAINT: BILL-002; Template G.
RESTRICTION: Out-of-order events converge to Stripe's current state.
BEHAVIOR: Plan, wait for approval, implement with out-of-order and replay tests.
```

### PP14.7 Trial lifecycle

```text
SCOPE: Start a 14-day trial at sign-up, send reminders 3 days before and on the day, and move expired trial
sites to the "coming soon" state.
CONSTRAINT: BILL-006, PP-D10.
RESTRICTION: Content is retained. Uses the application clock.
BEHAVIOR: Plan, wait for approval, implement with fixed-clock tests.
```

### PP14.8 Checkout and portal endpoints

```text
SCOPE: Add endpoints that create Stripe Checkout and customer portal sessions for the signed-in account.
CONSTRAINT: BILL-001; Template B.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP14.9 Plans and billing UI

```text
SCOPE: Add the plans comparison, current plan, usage against limits, and "manage billing" screens.
CONSTRAINT: BILL-001; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

*Hand-off from PP6.8:* a site's photo storage is `GET /api/v1/sites/{siteSlug}/media/storage` (`{ usedBytes, limitBytes }`,
`IMediaStorageFacade`); usage against limits reads it, or a contract beside it if an account's sites come to share one
allowance.

### PP14.10 Enforce limits across features

```text
SCOPE: Wire the entitlements facade into site creation, design options (presets and Studio option gating
per THM-012), branding removal, subscriber cap, and storage cap.
CONSTRAINT: BILL-003, ARCH-010, THM-012.
RESTRICTION: One small change per feature, each with a test. Refusals explain the limit and the upgrade path.
BEHAVIOR: Plan, wait for approval, implement.
```

*Hand-off from PP6.8:* the storage cap is metered and enforced already; what is owed is its number. Media asks
`IMediaStorageAllowance.SiteBytesAsync` (internal, `MediaQuota.cs`) for the entered site's allowance, answered today by
`ConfiguredMediaStorageAllowance` from `Media:Quota:SiteBytes` (2 GiB for every site): answer it from the entitlements facade
instead, and decide whether Pro's 100 GB is each site's or shared across an account's three (the plan table does not say).
Shared would make the count an account's - every site the paying account owns - and the lock an account's, which the
per-site lock (`media-storage:{siteId}`) no longer covers. `storage-full`'s words say only "delete photos" until a refusal
can explain the upgrade path. Whether post and recipe history counts (PP5.6, PP5.14's hand-offs) is decided here too;
the normalized copy and what readers are sent never count (PP6.4, PP6.8).

### PP14.11 Downgrade and non-payment states

```text
SCOPE: Implement BILL-004 and BILL-005: over-limit items become read-only or hidden; non-payment moves sites to
ReadOnly, then Offline, with retention.
CONSTRAINT: BILL-004, BILL-005, SITE-008.
RESTRICTION: Never delete content. Every transition is audited and notified.
BEHAVIOR: Plan, wait for approval, implement with fixed-clock tests.
```

*Hand-off from PP5.16:* a post set for later is published by the Worker when its time comes, from an outbox message that may have waited up to two years (`posts.schedule-due`, `PostScheduledPublishingFacade`). Today only a deleted site stops it (the entered site's membership check answers no). Decide what a `ReadOnly`, `Suspended`, or `Offline` site's pending schedule does when it comes due - missed, or held until the site is live again - and make the schedule route refuse as the other admin writes will.

### PP14.12 Operator overrides

```text
SCOPE: Add PlatformAdmin endpoints to grant a comp plan, extend a trial, or override a limit, each audited.
CONSTRAINT: BILL-008; Template B.
BEHAVIOR: Plan, wait for approval, implement with authorization tests.
```

### PP14.13 Billing audit

```text
SCOPE: Audit PP14 against BILL-001–008, ARCH-010, and ARCH-011 with an end-to-end Stripe test-mode run.
Report only.
CONSTRAINT: Template L.
UTILIZATION: integration-reviewer, architecture-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP15 — Earning features

### PP15.1 Integration settings model

```text
SCOPE: Add typed integration settings: AdSense publisher ID, ad network (from the allow-list) and its site ID,
ads.txt lines, GA4 measurement ID, and affiliate domain list.
CONSTRAINT: PP-D11, MON-001, MON-002; Template A.
RESTRICTION: Every value is validated against its format. No free-form script or HTML.
BEHAVIOR: Plan, wait for approval, implement with validation tests.
```

### PP15.2 Consent banner and consent state

```text
SCOPE: Add the consent banner and a consent-state contract that gates every non-essential script, using an
IAB TCF v2.2 consent platform for EU and UK visitors when ads are on (vendor DECIDE).
CONSTRAINT: MON-004, CMP-002.
RESTRICTION: Nothing non-essential loads before consent. Works with the per-site CSP.
BEHAVIOR: Verify the vendor's current integration, plan, wait for approval, implement with tests.
```

### PP15.3 AdSense placement

```text
SCOPE: Render AdSense script and standard slots (in-content every N paragraphs, sidebar, below the recipe card)
for Plus and Pro sites, and add AdSense origins to the CSP.
CONSTRAINT: MON-001, MON-005; add-theme-component.
RESTRICTION: Never inside the ingredient or step lists. Slots reserve space to protect CLS.
BEHAVIOR: Plan, wait for approval, implement with golden and CLS tests.
```

### PP15.4 ads.txt

```text
SCOPE: Serve ads.txt per site from settings and the enabled network's required lines.
CONSTRAINT: MON-001, MON-002; add-render-artifact.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP15.5 Ad-network allow-list

```text
SCOPE: Add the first allow-listed ad network (DECIDE which) for Pro sites: script rendering, slot layout, and CSP origins.
CONSTRAINT: MON-002, PP-D11.
RESTRICTION: Adding a network later is a new prompt using this one as the pattern.
BEHAVIOR: Verify the network's current publisher documentation, plan, wait for approval, implement.
```

### PP15.6 Affiliate link handling

```text
SCOPE: Detect affiliate links (domain list plus creator flag) at render time, add rel="sponsored nofollow",
and insert the disclosure above the first one.
CONSTRAINT: MON-003, CMP-004; rendering.md.
BEHAVIOR: Plan, wait for approval, implement with golden tests.
```

### PP15.7 Earning settings UI

```text
SCOPE: Add the "Earn from my blog" settings screen, gated by plan, with plain-language guidance.
CONSTRAINT: MON-001–003, BILL-003; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP15.8 Earning audit

```text
SCOPE: Audit PP15 against MON-001–005 and CMP-004, including CSP per combination and CLS with ads on. Report only.
CONSTRAINT: Template L.
UTILIZATION: public-site-reviewer, integration-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP16 — Analytics

### PP16.1 Beacon endpoint

```text
SCOPE: Add POST /api/public/beacon recording page view, referrer domain, country, device class, and search term,
with a salted daily hash for uniqueness.
CONSTRAINT: ANL-001; add-public-endpoint.
RESTRICTION: No cookies, no IP stored, no fingerprinting beyond the daily hash. Accepts and drops on overload.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP16.2 Raw event buffer

```text
SCOPE: Buffer raw events (Redis stream or equivalent) and discard anything older than 48 hours.
CONSTRAINT: ANL-002; Template G.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP16.3 Daily aggregation job

```text
SCOPE: Aggregate raw events into daily per-site and per-page counts, retained per plan.
CONSTRAINT: ANL-002, BILL-003; Template G.
RESTRICTION: Idempotent re-aggregation for a day.
BEHAVIOR: Plan, wait for approval, implement with replay tests.
```

### PP16.4 Beacon script

```text
SCOPE: Add the beacon script (under 1 KB) using sendBeacon, respecting Do Not Track and Global Privacy Control.
CONSTRAINT: ANL-001, RND-007.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP16.5 Analytics read endpoints

```text
SCOPE: Add authenticated endpoints for views over time, top posts, referrers, search terms, rating and comment
activity, and subscriber growth.
CONSTRAINT: ANL-003; Template B.
BEHAVIOR: Plan, wait for approval, implement with isolation tests.
```

### PP16.6 Analytics dashboard UI

```text
SCOPE: Add the analytics dashboard with links from each post to its editor.
CONSTRAINT: ANL-003; Template H; dataviz guidance in the design system.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP16.7 GA4 option and analytics audit

```text
SCOPE: Load GA4 only after consent when configured, then audit PP16 against ANL-001–004. Report the audit only.
CONSTRAINT: ANL-004, MON-004; Template L for the audit.
UTILIZATION: public-site-reviewer.
BEHAVIOR: Plan GA4, wait for approval, implement, then return audit findings and checkpoint evidence.
```

## PP17 — Custom domains (opt-in)

### PP17.1 Custom domain entitlement and model

```text
SCOPE: Extend SiteHost for Custom hosts with verification token, verification status, certificate status,
and timestamps, gated by the entitlements facade.
CONSTRAINT: DOM-001, DOM-004; Template C.
RESTRICTION: Opt-in only. A host is unique platform-wide.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

Close D-13b here (opened 2026-10-24). Front Door Standard allows 100 custom domains per profile, so the
entitlement check also counts custom domains platform-wide and per profile. The default trigger for a second
profile, or Premium, is 80.

### PP17.2 Add domain endpoint and DNS instructions

```text
SCOPE: Add an endpoint to add a custom apex or www domain, returning the exact TXT and CNAME or alias records.
CONSTRAINT: DOM-001; Template B.
RESTRICTION: Reject pantrypress.app hosts, IP literals, and public-suffix-only names.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP17.3 Verification job

```text
SCOPE: Poll DNS for the TXT record with backoff and mark the domain verified.
CONSTRAINT: DOM-001; Template G.
BEHAVIOR: Plan, wait for approval, implement with fake resolver tests.
```

### PP17.4 Front Door custom domain gateway

```text
SCOPE: Add a typed gateway to create a Front Door custom domain with a managed certificate, associate it with
the route, and read its status.
CONSTRAINT: DOM-002; Template F.
RESTRICTION: No live call in default CI. Idempotent create.
BEHAVIOR: Verify the current API, plan, wait for approval, implement with fake tests.
```

### PP17.5 Activation and canonical switch

```text
SCOPE: When the certificate is active, make the custom domain canonical, 301 the subdomain to it, purge the
cache, and rebuild page data with the new canonical URLs.
CONSTRAINT: DOM-003, SITE-005.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP17.6 Removal, downgrade, and dangling detection

```text
SCOPE: Remove a domain on request or downgrade with automatic fallback to the subdomain, and detect domains whose
DNS no longer points at PantryPress.
CONSTRAINT: DOM-003, DOM-005, DOM-004.
RESTRICTION: No downtime: switch canonical first, then detach.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP17.7 Custom domain UI

```text
SCOPE: Add the "Use my own domain" screen: enter domain, copy records, live status, and remove.
CONSTRAINT: DOM-001–003; Template H.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP17.8 Custom domain audit

```text
SCOPE: Audit PP17 against DOM-001–005 with a real disposable domain in staging. Report only.
CONSTRAINT: Template L.
UTILIZATION: integration-reviewer, public-site-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```



## PP18 — Publishing API and CreatorPantry connection

PantryPress never calls CreatorPantry. CreatorPantry (or any trusted authoring tool) calls this API with a
per-site key. CreatorPantry's side of the work is listed in requirements section 7.3 and belongs in its own
repository.

### PP18.1 Publishing module and key entity

```text
SCOPE: Create Modules/Publishing/ and add PublishingKey (SiteId, name, scopes, key prefix, key hash, created
by, last used, revoked at).
CONSTRAINT: API-001, PSEC-008; Template C; publishing-api.md.
RESTRICTION: The full key is never stored or logged; store a prefix for display and a slow hash.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

### PP18.2 Key management endpoints

```text
SCOPE: Add create (returns the key once), list, rename, and revoke endpoints for publishing keys.
CONSTRAINT: API-001; Template B.
RESTRICTION: Owner only. Every action is audited.
BEHAVIOR: Plan, wait for approval, implement with role and two-site tests.
```

### PP18.3 Key authentication and scopes

```text
SCOPE: Add an authentication handler for /api/publishing/v1 that resolves the key to its site and scopes and
sets the site request context, plus per-key and per-site rate limits.
CONSTRAINT: API-001, API-006, PP-D15, PSEC-008; publishing-api.md and tenancy.md.
RESTRICTION: The site comes only from the key. A revoked key fails immediately. Constant-time comparison.
BEHAVIOR: Plan, wait for approval, implement with revoked, wrong-scope, rate-limit, and two-site tests.
```

### PP18.4 PantryPress Publish Format v1

```text
SCOPE: Define the Publish Format v1 as JSON Schema plus .NET models: post fields, blocks (the POST-002 schema),
recipes (RCP-001/002 with original wording), media references, SEO fields, taxonomy, and an external source
reference.
CONSTRAINT: API-002; api-contract.md and content.md.
RESTRICTION: Versioned; additive changes only within v1. No HTML fields; formatted text uses blocks.
BEHAVIOR: Show the schema with complete examples, wait for approval, implement with schema tests.
```

*Hand-off from PP6.1b:* a post carries `featuredImage` and `pinnableImage`, each `{ mediaId, alt }` or none, checked as the
editor's are; a sender that leaves one out clears it, as a save does, so decide whether the format says "unchanged" instead.

### PP18.5 Publish Format mapper

```text
SCOPE: Map a validated Publish Format document to post and recipe drafts through the existing facades.
CONSTRAINT: API-002, API-007; Template A; recipes.md and content.md.
RESTRICTION: Same validation and sanitization as the editor. Preserve the sender's ingredient and step wording.
No direct repository access.
BEHAVIOR: Plan, wait for approval, implement with golden tests and a malicious-input corpus.
```

### PP18.6 Upsert draft endpoint

```text
SCOPE: Add PUT /api/publishing/v1/posts/{externalId} that creates or updates a draft keyed by the sender's
external source reference, with idempotency keys.
CONSTRAINT: API-003, API-005; Template B.
RESTRICTION: Never overwrites a draft edited in PantryPress since the last API write without reporting a
conflict (DECIDE: conflict or create a new revision).
BEHAVIOR: Plan, wait for approval, implement with replay, conflict, and two-site tests.
```

*Hand-off from PP5.20:* a post made with no `authorId` is the caller's own (`PostEditor.TrySettleAuthor`, the one place
the caller is the answer), which an editor's save relies on and the byline picker is built around. A publishing key has
no caller account, so this prompt owes a decision on who a Publish Format post is by when the format names nobody - the
key's creator, the site's owner, or nobody at all - and on whether the format may name a writer, which only a member may
be (`PostMessages.UnknownAuthor`). Nothing may make a key able to name somebody the editor could not.

### PP18.7 Publish, schedule, unpublish, and status endpoints

```text
SCOPE: Add endpoints to publish now, schedule, unpublish, and read status and live URL for an API-managed post.
CONSTRAINT: API-003, API-005; Template B.
RESTRICTION: Requires the posts:publish scope. Uses the same publish readiness check and domain operations as
the editor.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Hand-off from PP5.14:* `IPostPublishingFacade` takes the signed-in account and a site slug; the publishing API needs a key-scoped way into the same facade, a decision on whose confirmed address gates publishing, its own audit, and a decision on whether `PostStatus` is open-ended before it reports status.

*Hand-off from PP5.17:* a blog may ask for Authors' posts to be reviewed (`Sites.ReviewRequired`, read through `ISiteReviewPolicy`); decide whether a key's publish and schedule are an Author's under the policy (refused `review-required`, or submitted for review instead), an Editor's, or decided by the key's creator's role - and say so in the Publish Format's documentation.

*Hand-off from PP5.16:* scheduling through the publishing API owes its own way into `IPostScheduleFacade` (which takes the signed-in account and reads the site's zone through `ISiteTimeZone`), a decision on whose confirmed address a key's schedule carries in `posts.schedule-due` (its `accountId`), and the same `post-already-live` answer.

*Hand-off from PP5.13:* `IPostReadinessFacade` takes the signed-in account; a key-authenticated caller has none, so this
prompt owes a key-scoped way into the same check and a recorded decision on whose confirmed address gates publishing.

### PP18.8 Media ingest

```text
SCOPE: Add media upload through the API and fetch-from-URL ingest, both feeding the PP6 scan and derivative
pipeline.
CONSTRAINT: API-004, PSEC-006; Template F and G.
RESTRICTION: URL fetch: https only, no private or link-local addresses after DNS resolution, bounded
redirects, size and type limits, and timeouts.
BEHAVIOR: Plan, wait for approval, implement with SSRF and oversized-file tests.
```

*Hand-off from PP6.8:* an upload through `IMediaUploadFacade` is held to the site's storage already - before a byte is read
when its size is declared, and again at its save under the site's lock - so the API's upload and a fetch go through it, never
beside it, and a fetch passes the size the remote declared (never trusting it for what is kept). `storage-full` is a 409 the
publish format's media answer must carry. The caps on uploads at once (`PhotoUploadsAtOncePerInstance`, `PhotoUploadsAtOncePerSite`)
are ApiService's rate limiter's and find the upload by its `media-upload` policy: a second upload route must join them, and a
fetch, which holds a connection out as well as in, owes a cap of its own.

### PP18.9 Entitlements and audit for API calls

```text
SCOPE: Apply entitlement checks (storage, sites, plan status) and audit records to every publishing API write.
CONSTRAINT: API-006, ARCH-010.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP18.10 OpenAPI, contract tests, and sample client

```text
SCOPE: Publish OpenAPI for /api/publishing/v1, a contract test suite runnable against any environment, and a
minimal sample client that publishes a recipe post.
CONSTRAINT: API-009; api-contract.md.
BEHAVIOR: Plan, wait for approval, implement, and run the suite under aspire run.
```

### PP18.11 "Connect CreatorPantry" screen

```text
SCOPE: Add a guided screen that explains the connection, creates a scoped key, shows it once with a copy
button, and lists connected keys with last-used times and revoke.
CONSTRAINT: API-008, BIZ-010; Template H.
RESTRICTION: Plain language; no API jargon on the main path.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP18.12 Publishing API audit

```text
SCOPE: Audit PP18 against API-001–009, ARCH-009, BIZ-010, and PSEC-008 using the contract suite. Report only.
CONSTRAINT: Template L.
UTILIZATION: api-contract-checker, site-isolation-auditor, integration-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```

## PP19 — Operations and launch readiness

### PP19.1 Production topology confirmation

```text
SCOPE: Confirm the requirements section 5.1 topology, SKUs, regions, and monthly cost estimate. Document only.
CONSTRAINT: OPS-001, OPS-009, PNFR-004.
BEHAVIOR: Show the table and cost, wait for approval, record it in the decisions document.
```

### PP19.2 Production IaC

```text
SCOPE: Generate production IaC: the shared platform module (PP9.1) for production, and PantryPress's own
resources: Container Apps apps (including the pantrypress-site SSR app, reachable only through Front Door),
its own SQL server, Redis, storage account, Key Vault, DNS zone, Communication Services, managed identities,
and private endpoints where the environment supports them.
CONSTRAINT: OPS-001, PP-D16; docs/infrastructure plan and runbook.
RESTRICTION: No production apply in this prompt.
BEHAVIOR: Plan, wait for approval, generate, validate with terraform plan, and report.
```

Starting point (2026-10-24): the `platform` and `pantrypress` stacks already carry `env/prod.tfvars`, with private
endpoints, WAF, delete locks, and 35-day restore. This prompt replaces the placeholder images, maps the HTTP
probes, persists the data-protection key ring (which lifts the gateway's single-replica limit), and confirms the
sizes against PP19.1's cost estimate.

Owed since PPL.3 (2026-10-29): the gateway serves the admin app's build itself and refuses to start without one. Its
image carries `dist/pantrypress-admin/browser/*` at `/app/admin` (`Gateway:AdminApp:Root`'s default, `admin` under the
content root), or the deployment sets `Gateway__AdminApp__Root`. The HTTP probes this prompt maps must be the real
health endpoints: until then `/health` and `/alive` answer the gateway's 404 outside Development.

### PP19.3 CI additions

```text
SCOPE: Add theme golden files, accessibility, performance budget, Rich Results validation, and public-site
reviewer checks to the CI pipeline.
CONSTRAINT: OPS-002.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP19.4 Deployment workflow

```text
SCOPE: Add the deployment workflow for every PantryPress app, including PantryPress.Site and pantrypress-site, with health-gated rollout and rollback, proving
rendered sites are unaffected by an app deploy.
CONSTRAINT: OPS-002, OPS-003.
BEHAVIOR: Plan, wait for approval, implement and dry-run.
```

Owed since PPL.3 (2026-10-29): the gateway's image is built after `npm run build` (which checks the admin build with
`check:admin-build`) and copies `src/web/dist/pantrypress-admin/browser/*` to `/app/admin`. A gateway image without it
refuses to start, which the health-gated rollout should report as the reason.

### PP19.5 Platform admin: site search and detail

```text
SCOPE: Add PlatformAdmin site search by slug, domain, or account, with plan, usage, status, and audit trail.
CONSTRAINT: OPS-006; Template B and H.
RESTRICTION: PlatformAdmin only; every view of private data is audited.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP19.6 Platform admin actions

```text
SCOPE: Add suspend, restore, force page-data rebuild, and purge cache actions with reasons and audit.
CONSTRAINT: OPS-006, SITE-008.
BEHAVIOR: Plan, wait for approval, implement with authorization tests.
```

### PP19.7 Abuse reporting and takedown

```text
SCOPE: Add a public "report this site" form on every site and the takedown workflow: triage, suspend, notify,
and appeal.
CONSTRAINT: OPS-007, BIZ-009.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP19.8 Safe Browsing check on publish

```text
SCOPE: Check outbound links in a published revision against Google Safe Browsing before publish and hold flagged posts.
CONSTRAINT: OPS-007; Template F.
RESTRICTION: Fail open with a held-for-review state only if the provider is down (DECIDE), never silently.
BEHAVIOR: Verify the current API, plan, wait for approval, implement with fake tests.
```

### PP19.9 New-site velocity limits

```text
SCOPE: Limit new sites per account and per IP over time, and flag bursty sign-ups for review.
CONSTRAINT: OPS-007, BIZ-009.
BEHAVIOR: Plan, wait for approval, implement.
```

*Hand-off from PP6.8:* photo uploads hold one of an ApiService instance's places while they stream (16 at once, at most 4 a
site), and a slow body holds its place for as long as Kestrel's minimum request body data rate allows - its default, 240 bytes
a second, lets a 20 MiB upload take about a day - so a handful of throwaway accounts on throwaway sites can keep an instance
from taking uploads. Decide a minimum rate for the upload route (on ApiService, and the gateway hop) that a slow phone
connection still clears, or a deadline, with the throwaway sites this prompt limits.

### PP19.10 Monitoring and alerts

```text
SCOPE: Add alerts for edge 5xx, origin latency, render backlog age, webhook failures, email bounces,
certificate failures, and spend against budget, routed to the operator.
CONSTRAINT: OPS-004, OPS-009.
BEHAVIOR: Plan thresholds, wait for approval, implement, and fire each alert once in staging.
```

### PP19.11 Status page

```text
SCOPE: Publish a status page for edge, publishing, and admin, fed by synthetic checks.
CONSTRAINT: OPS-005.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP19.11a Account deletion and export

```text
SCOPE: Add self-service account deletion with a grace period, and a self-service export of the account and the
sites it owns, through the account API.
CONSTRAINT: ACCT-004, OPS-011, BIZ-006; auth.md; Template B. DECIDE: the grace period.
RESTRICTION: Deletion asks for the password and, with two-step sign-in, a code; it signs out every session (rotates
the security stamp) and is reversible until the grace period ends. Content is never lost inside it. The export is
no-store and never reaches a log. Owned sites follow the site deletion path; the audit log's pseudonymous ids follow
OPS-011's decision.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

*Added at PP1.12 (owner-approved "fix all", 2026-10-24):* the audit found ACCT-004 listed for PP1 and PP19 but built by
no prompt. PP19.12 extends the export this prompt creates.

*Hand-off from PP4.11a (2026-11-14):* erasing an account clears `Recipes.CreatedByAccountId` for that account across
sites. Nothing does it for you: the column has no foreign key, by design, and no index led by the account (indexes lead
with the site), so it is operator code (`Modules/Platform/`, `// Cross-site:`) or a reviewed raw statement over a table
scan. A cleared recipe is then changed only by Editors and Owners, like one from the publishing API or an import. The
column is not frozen into revisions, so no append-only row holds the account.

*Hand-off from PP5.3 (2026-11-26):* erasing an account clears `Posts.AuthorAccountId` for that account across sites, in
the same way and for the same reasons: no foreign key, no account-led index, so operator code (`Modules/Platform/`,
`// Cross-site:`) or a reviewed raw statement over a table scan, never found through memberships (the account's are gone
first). A cleared post is a post with no author, like one from the publishing API or an import. If PP5.4 or PP5.14 ever
freezes the author into an append-only revision, this paragraph must say how erasure reaches it; PP5.3 asks them not to.

*Hand-off from PP5.15:* site erasure lists `Redirects` itself (no foreign key to `Sites`) and removes its rows before `Posts`, whose key it references with `Restrict`. It holds no account data.

*Hand-off from PP6.1:* site erasure lists `MediaAssets` itself (no foreign key) and removes the site's files by its `{siteId}/` folder in staging, originals, normalized copies (`media-normalized`, PP6.4), and public media, not by rows alone, since a refused photo's row no longer points at one. The table holds no account id; a file name or credit may hold a person's name. *PP6.2 changed that:* `MediaAssets.CreatedByAccountId` is who uploaded a photo, so erasing an account clears it across sites, as for `Recipes.CreatedByAccountId` (operator code or a reviewed raw statement over a table scan; no foreign key, no account-led index). It is settled in EF (a save that changes it throws), so the clearing is a bulk update. A photo with no uploader is one the publishing API or an import made.

*Hand-off from PP5.19a:* erasing an account removes its `DisplayName` with its row, and `authorName` is then null wherever a post still holds its id; other callers' stored answers (`IdempotencyRecords.ResponseBody`) may hold the name until they expire, 24 hours at most. The export includes the name.

*Hand-off from PP5.16:* a pending `posts.schedule-due` message carries the scheduler's account id in its payload until it is delivered (then the payload is cleared). Erasing an account owes those pending payloads too - or a decision that an id with no account behind it is harmless there, since the handler then answers the schedule as missed (`AccountNotFound` reads as unconfirmed).

*Hand-off from PP6.7:* erasure lists `PostPhotoUses` (site-owned, keyed by site with its post, `Cascade` from `Posts`) and the
site's `{siteId}/` folder in all four media containers, `media-public` included - the sweep only ever removes files a plan no
longer names, one photo at a time, and never finds a folder no row's id and hash name. Pending `media.sweep-due` messages for an
erased site find no photo and remove only under its prefix.

### PP19.12 Reader data requests

```text
SCOPE: Add erasure of a reader's comments, ratings, and subscriptions across a creator's sites, and extend
creator export to include site content and subscriber CSV.
CONSTRAINT: OPS-011, ACCT-004, BIZ-006, CMP-002.
BEHAVIOR: Plan, wait for approval, implement with tests.
```

### PP19.13 Platform legal pages

```text
SCOPE: Publish platform Terms, Acceptable Use, Privacy Policy, DPA, sub-processor list, and DMCA agent page as
markdown in docs/legal/, rendered on the platform home by PPL.19's legal pages (/terms, /privacy,
/acceptable-use, /dmca, and the rest), so the landing page's footer links stop saying "(coming soon)".
CONSTRAINT: CMP-001, CMP-002; PP-D19; PPL.19.
RESTRICTION: Drafts are flagged for legal review before launch.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP19.14 Runbooks

```text
SCOPE: Write the OPS-012 runbooks and link them from alerts.
CONSTRAINT: OPS-012.
BEHAVIOR: Plan, wait for approval, write.
```

### PP19.15 Restore and load drills

```text
SCOPE: Run a SQL point-in-time restore drill, a full-site page-data rebuild from published revisions, a full-site purge with SSR under load, and a viral-spike load test
against staging.
CONSTRAINT: OPS-008, PNFR-004–006.
BEHAVIOR: Plan, wait for approval, run, and report timings.
```

### PP19.16 Launch gate

```text
SCOPE: Audit the whole PantryPress release against every requirement ID, the landing page's PPL-* included.
Report only.
CONSTRAINT: Template L; docs/prompts/pantrypress-landing-page-scrub-prompts.md.
UTILIZATION: All reviewers.
BEHAVIOR: Return blockers first, then findings, traceability, and "not verified." Wait for approval before fixes.
```


## PP20 — WordPress import

### PP20.1 Import job model

```text
SCOPE: Add ImportJob and ImportItem with resumable state and a per-item report.
CONSTRAINT: IMP-004; Template C.
BEHAVIOR: Plan, wait for approval, migrate, test.
```

### PP20.2 WXR upload and parse

```text
SCOPE: Accept a WXR upload and parse it into a staging model of posts, pages, categories, tags, media URLs, and
comments.
CONSTRAINT: IMP-001, IMP-004; add-media-feature for the upload.
RESTRICTION: XML parsing with DTD and external entities disabled. All content is untrusted.
BEHAVIOR: Plan, wait for approval, implement with malicious-file tests.
```

### PP20.3 Recipe plugin extraction

```text
SCOPE: Extract WP Recipe Maker and Tasty Recipes data into structured PantryPress recipe drafts.
CONSTRAINT: IMP-002; Template D; recipes.md.
RESTRICTION: Preserve the blogger's wording verbatim. Imported recipes are drafts.
BEHAVIOR: Plan, wait for approval, implement with fixture tests.
```

### PP20.4 Post and page conversion

```text
SCOPE: Convert WordPress post and page HTML into the block document, mapping recipe shortcodes and blocks to
recipe card blocks.
CONSTRAINT: IMP-001, IMP-004, POST-002; content.md.
RESTRICTION: Unknown markup becomes paragraphs or is dropped and reported, never stored as raw HTML.
BEHAVIOR: Plan, wait for approval, implement with fixture tests.
```

### PP20.5 Media import

```text
SCOPE: Fetch referenced media through the PP18.8 ingest path into the media library and rewrite references.
CONSTRAINT: IMP-001, PSEC-006; Template G.
BEHAVIOR: Plan, wait for approval, implement with SSRF and failure tests.
```

### PP20.6 Comment import

```text
SCOPE: Import approved comments into the Audience module, linked to the imported posts.
CONSTRAINT: IMP-001, ENG-002.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP20.7 Redirects and review-then-publish

```text
SCOPE: Generate 301s from old permalinks and add a review screen where the blogger publishes imported posts in
bulk.
CONSTRAINT: IMP-003, IMP-004; Template H.
RESTRICTION: Nothing publishes without confirmation.
BEHAVIOR: Plan, wait for approval, implement.
```

### PP20.8 Import audit

```text
SCOPE: Audit PP20 against IMP-001–004 and BIZ-011 with real sample exports. Report only.
CONSTRAINT: Template L.
UTILIZATION: site-isolation-auditor, public-site-reviewer.
BEHAVIOR: Return findings and checkpoint evidence.
```

---

## Template A — One backend seam

```text
SCOPE: Implement only [entity | repository method | DataLayer operation | Business rule | Facade operation |
controller endpoint] for [requirement ID and outcome].
CONSTRAINT: CLAUDE.md, .claude/rules/backend.md, and [nearest rule]; use [matching skill].
RESTRICTION: Touch only [allowed projects/files]. Do NOT pull forward the next layer, change unrelated
contracts, add dependencies, or weaken site isolation or content invariants.
UTILIZATION: [matching skill]; architecture-reviewer after implementation.
BEHAVIOR: Inspect the adjacent pattern, show the change and test plan, wait for approval, implement, run
focused tests, run the reviewer, and summarize files plus evidence.
```

## Template B — One authenticated endpoint

```text
SCOPE: Add [HTTP method/path] for [one elementary process] through Controller → Facade → Business →
DataLayer → Repository | Gateway.
CONSTRAINT: api-contract.md and backend.md; add-endpoint skill; [requirement ID].
RESTRICTION: Controller injects only the Facade. No EF or provider types at the boundary. No client-supplied
SiteId. Unknown and inaccessible resources are indistinguishable.
UTILIZATION: add-endpoint; api-contract-checker; site-isolation-auditor.
BEHAVIOR: Show contracts and per-layer responsibilities, wait for approval, implement with layer tests and a
two-site endpoint test, then review and report.
```

## Template C — Site-owned entity and migration

```text
SCOPE: Add [entity] as site-owned data for [requirement], with EF configuration and a generated migration.
CONSTRAINT: tenancy.md and backend.md; add-site-entity skill.
RESTRICTION: Required SiteId, global filter, server-side stamp, SiteId-leading indexes, and immutable
ownership. Create the migration but do NOT apply it until reviewed. No IgnoreQueryFilters.
UTILIZATION: add-site-entity; site-isolation-auditor.
BEHAVIOR: Defend the data-zone choice, show entity, indexes, delete behavior, and migration, wait for approval,
apply through MigrationService, test both sites, and confirm no pending model changes.
```

## Template D — Recipe or content mutation

```text
SCOPE: Add [one recipe or post mutation] for [requirement ID], producing [draft | immutable revision | state
transition] with explicit concurrency behavior.
CONSTRAINT: recipes.md or content.md, and tenancy.md; add-recipe-feature skill.
RESTRICTION: Preserve the blogger's wording. Never update a published revision. No silent last-write-wins.
Calculations stay deterministic.
UTILIZATION: add-recipe-feature; site-isolation-auditor and test-gap-analyzer.
BEHAVIOR: Show invariants, transaction, revision, and conflict behavior; wait for approval; implement with
success, no-op, conflict, rollback, and two-site tests; report.
```

## Template E — Editor block

```text
SCOPE: Add the [block] to the block schema, the editor, the server validator, and the HTML renderer.
CONSTRAINT: content.md and frontend.md; add-editor-block skill; POST-002.
RESTRICTION: Schema change is versioned. Server validation rejects anything the editor cannot produce. No raw
HTML storage.
UTILIZATION: add-editor-block; design-review; public-site-reviewer.
BEHAVIOR: Show schema, editor behavior, and rendered output, wait for approval, implement with round-trip and
golden tests.
```

## Template F — External integration

```text
SCOPE: Add [one provider operation] through a typed Gateway and stable internal contract for [requirement].
CONSTRAINT: external.md and [nearest rule]; add-external-integration skill.
RESTRICTION: Provider DTOs and IDs stay at the boundary. No credential in source, logs, or output. Timeouts,
bounded retry, rate-limit handling, cancellation, idempotency, and auditable outcomes. No live call in
default CI.
UTILIZATION: add-external-integration; integration-reviewer.
BEHAVIOR: Verify the current official contract, show mapping and resilience plan, wait for approval,
implement with recorded or fake contract tests, review, and report.
```

## Template G — Background job

```text
SCOPE: Add [one durable job] for [requirement] with persisted state, claim, retry, cancellation, idempotency,
and recovery.
CONSTRAINT: backend.md, tenancy.md, and external.md; add-background-job skill.
RESTRICTION: Re-resolve the site before calling a facade. No provider call inside a SQL transaction. Duplicate
delivery has no duplicate effect.
UTILIZATION: add-background-job; architecture-reviewer and site-isolation-auditor.
BEHAVIOR: Show the state machine and failure matrix, wait for approval, implement with competing-worker,
restart, replay, poison, cancellation, and two-site tests, then review.
```

## Template H — Admin UI slice

```text
SCOPE: Implement only [one screen, state, or component] for [requirement] in pantrypress-admin using
@pantrypress/ui.
CONSTRAINT: frontend.md and design-system.md; add-admin-component skill.
RESTRICTION: No HttpClient in components, literal colors, duplicated backend rules, drag-only actions, or
unrelated screens.
UTILIZATION: add-admin-component; design-review and api-contract-checker.
BEHAVIOR: Show the component, states, and accessibility plan, wait for approval, implement loading, empty,
error, degraded, and success states with tests, review, and report.
```

## Template I — Defect repair

```text
SCOPE: Reproduce and fix [one defect], then add the smallest regression test that proves the root cause.
CONSTRAINT: The nearest rules and the existing seam.
RESTRICTION: Minimal root-cause change only. No adjacent refactors or symptom suppression.
UTILIZATION: test-gap-analyzer after.
BEHAVIOR: Reproduce first, present evidence and the root cause, wait for approval, fix, add the test, run
focused and broader suites, and report before and after.
```

## Template J — Refactor with stable behavior

```text
SCOPE: Refactor [target] to [goal] without changing observable behavior. List every intended file first.
CONSTRAINT: Repository rules and existing contracts.
RESTRICTION: No schema, route, response, rule, authorization, tenancy, or visual change.
UTILIZATION: architecture-reviewer and api-contract-checker.
BEHAVIOR: Return the impact map and characterization tests, wait for approval, refactor in small green steps,
stop if the blast radius grows, then review and summarize.
```

## Template K — Migration review

```text
SCOPE: Review the generated migration [name] for [model change]. Do not apply it yet.
CONSTRAINT: backend.md and tenancy.md.
RESTRICTION: Report destructive changes, locks, backfills, SiteId and index mistakes, cascades, rollback limits,
and deployment ordering.
UTILIZATION: architecture-reviewer.
BEHAVIOR: Show the model diff, operations, and deployment plan, wait for approval, then apply through
MigrationService and confirm no pending model changes.
```

## Template L — Audit or release gate

```text
SCOPE: Audit [phase or release] against [requirement IDs]. Report only; make no edits.
CONSTRAINT: Read the named requirements and rules before evaluating.
RESTRICTION: Every pass or finding needs file, line, test, trace, rendered output, or runtime evidence. Put
unavailable checks under "Not verified."
UTILIZATION: The relevant read-only reviewers; site-isolation-auditor whenever site data is touched.
BEHAVIOR: Return blockers first, then high, medium, and low, plus traceability and not-verified sections. Wait
for approval before any fix.
```

## Template P1 — One public endpoint

```text
SCOPE: Add [method/path] on PantryPress.Site for [one reader action] through Controller → Facade → Business →
DataLayer → Repository | Gateway.
CONSTRAINT: public-endpoints.md and sites.md; add-public-endpoint skill; [requirement ID].
RESTRICTION: SiteId from the reader's host only (public-endpoints.md). No site identifier in the payload. Rate-limited. Untrusted input. Works
without JavaScript where it backs a form. No SQL reachable from a page request.
UTILIZATION: add-public-endpoint; public-site-reviewer; site-isolation-auditor.
BEHAVIOR: Show contracts, limits, and abuse cases, wait for approval, implement with two-site, spam, and
rate-limit tests, then review and report.
```

## Template P2 — One theme component

```text
SCOPE: Implement [Angular standalone component] for [theme(s)] in @pantrypress/ui/themes (or
projects/pantrypress-site for page composition) using theme tokens and the existing component contract.
CONSTRAINT: rendering.md and design-system.md; add-theme-component skill; PP-D07, PP-D08; THM-002, THM-003,
RND-007.
RESTRICTION: SSR-safe: page data only, no HttpClient, no browser APIs during render. Hydrates only inside a
@defer (hydrate on …) island. Semantic HTML, no literal colors, no new third-party origin, within budget.
UTILIZATION: add-theme-component; public-site-reviewer.
BEHAVIOR: Show markup and states, wait for approval, implement with golden, axe, and budget tests.
```

## Template P3 — One derived render artifact

```text
SCOPE: Generate [route page data | feed | sitemap | index] for a site after publish.
CONSTRAINT: rendering.md; add-render-artifact skill; ARCH-014.
RESTRICTION: Built from published revisions only. Deterministic, incremental where possible, written under the
page-data prefix, switched atomically.
UTILIZATION: add-render-artifact; public-site-reviewer.
BEHAVIOR: Show inputs, outputs, and rebuild triggers, wait for approval, implement with golden tests.
```

## Requirement-to-phase map

| Requirements | Primary phase |
| --- | --- |
| ARCH-001, section 6 | PP0 |
| ACCT-001–003, 005; PSEC-003 | PP1 |
| SITE-001–005, 008–010; ARCH-003, 015; PSEC-004, 007 | PP2 |
| PP-D07 (design system) | PP3 |
| RCP-001–009 | PP4 |
| POST-001–008, 010; BIZ-001 | PP5 |
| MED-001–005; PSEC-006 | PP6 |
| RND-001–008; ARCH-004–008, 012–014; THM-007; THM-001 (Market preset) | PP7 |
| SEO-001–007; SITE-006–007, 011–012; POST-011; PP-D18 | PP8 |
| PSEC-001–002; PNFR-001–002; POST-009; PP-D13, PP-D16 (non-production) | PP9 |
| BIZ-002; THM-004; SITE-004, 006 | PP10 |
| PP-D17; THM-001–013; RCP-010; RND-007; CMP-006; PNFR-003, 005 | PP11 |
| ENG-001–004, 008; PSEC-005 | PP12 |
| ENG-005–007; POST-011 (contact block); CMP-003 | PP13 |
| BILL-001–008; ARCH-010, 011; BIZ-004 | PP14 |
| MON-001–005; CMP-004 | PP15 |
| ANL-001–004 | PP16 |
| DOM-001–005 | PP17 |
| API-001–009; ARCH-009; BIZ-010; PSEC-008 | PP18 |
| OPS-001–012; CMP-001, 002, 005; PNFR-004, 006, 007; BIZ-006, 008, 009; ACCT-004 | PP19 |
| IMP-001–004; BIZ-011 | PP20 |
| ARCH-002 | Every prompt |
| BIZ-003, BIZ-005, BIZ-007 | Spread across PP4–PP17; verified at PP19.16 |

## Definition of done for one microprompt

A prompt is complete only when:

- its one declared observable outcome exists and no excluded adjacent capability was pulled forward;
- focused tests and affected broader tests pass;
- a two-site test proves isolation whenever site-owned, public, or reader data is touched;
- no SQL, model call, or cross-site access is reachable from an anonymous page request;
- the blogger's wording is preserved and calculations are deterministic;
- rendered output is deterministic and golden files changed only where intended;
- performance budgets and accessibility checks pass for every affected preset and option value;
- the per-site CSP admits only the origins the site's integrations need;
- reader and API input is untrusted, validated, sanitized, and rate-limited;
- entitlement checks go through the entitlements facade;
- user-facing copy avoids infrastructure jargon and keeps advanced options behind progressive disclosure;
- named reviewer findings are resolved or recorded;
- docs and traceability are updated when a contract or decision changed;
- the final report names files changed, commands run, and remaining limitations.

## Final reminders

- PantryPress stands alone. It never calls CreatorPantry; CreatorPantry publishes in through the API.
- Shared Azure means a shared Front Door profile, Container Apps environment, and monitoring workspace; data
  stores are PantryPress's own.
- Page data comes from published revisions, never drafts.
- Cache first: public pages must keep working with SQL, ApiService, and the Worker down.
- Host is the only tenant signal on the public side; route plus membership on the admin side; the key on the
  publishing API.
- Studio customization (PP-D17) means typed settings, never custom code.
- Pages are built from blocks and shared sections (PP-D18). If a prompt adds columns, free positioning, or
  per-element styling, stop.
- Newsletter means signup and CSV export only. If a prompt starts sending email to subscribers, stop.
- No AI anywhere in PantryPress.
- Custom domains are opt-in; the subdomain always works.
- One developer: if a prompt adds a schema, endpoint, UI, provider, and job at once, split it.
