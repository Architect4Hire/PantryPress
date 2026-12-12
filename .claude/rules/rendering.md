# Rendering and the public tier

Requirements RND-001 to RND-008, ARCH-003 to ARCH-008, ARCH-012 to ARCH-014, PP-D02, PP-D08, THM-007.

## Page data

- Page data is versioned JSON per route, built by the Worker only from published revisions and site
  settings (ARCH-004), written under a new versioned blob prefix, then one pointer switch (ARCH-006).
  Rollback is a pointer switch.
- Derived artifacts (home, archives, categories, sitemaps, feeds, search index) rebuild by job after publish
  (ARCH-014), incrementally where possible.
- Use `add-render-artifact` for any new page-data shape.
- The contracts (PP7.2b) are records in Rendering's `Contracts/PageData/`: one `PageDataDocument` per route, `{ schemaVersion,
  site, page }`, the page a union by `kind`. Presentation-ready: dates written in the site's locale and zone, every recipe
  variant made, HTML already sanitized, no internal id, person, or draft. `PageDataJson` alone writes and reads them:
  every property written, enums kebab-case and read exactly, unknown or missing properties refused. The site's TypeScript is
  generated (`npm run generate:page-data`, `PantryPress.ContractTypes`), never edited; a test fails when it is stale. A
  contract change bumps `PageDataSchema.Version`.
- A version is named by `PageDataVersion` (PP7.1): the SHA-256 of a canonical text holding the page-data schema
  version, the site's id, the settings version, and the set of published revisions. The same inputs in any order name
  the same version; a name is 64 lower-case hex (`PageDataVersionId`). Changing what it holds or how it is written moves
  every name, so it comes with a `PageDataSchema.Version` bump and its golden test edited by hand.

## SSR (`projects/pantrypress-site`)

- Angular SSR renders every request; Front Door caches it with a long TTL and explicit purge.
- The SSR server forwards the host the reader asked for to `PantryPress.Site` in `X-PP-Reader-Host`, with the
  internal service token; Node never decides tenancy. Locally that host is the request's Host; behind Front Door, the
  header it reads only after its own edge-secret check, answering anything unproven with the neutral 404 and never
  forwarding `X-PP-Edge` (`public-endpoints.md`, PP2.14). Every cache keys on the resolved host or site id, never the
  inbound Host, which every tenant shares behind Front Door.
- One page-data fetch per request through the route resolver. No other data access. No SQL, ever.
- SSR-safe components: no `window` or `document` outside browser-only hooks, no `localStorage`, no timers
  that affect output.
- Output is deterministic: same page data and build produce byte-identical HTML (ARCH-005). Golden files
  prove it; update them deliberately, never in bulk.
- Pages are complete without JavaScript (ARCH-008). Interactivity uses `@defer (hydrate on …)` islands:
  scaling and units, cook mode, ratings, comments, signup, search, and the minimal-header menu (D-08, closed at
  PP7.2: the measured page fit, so no vanilla fallback). Links are plain `href`s: the browser never fetches page data,
  and reads what the server rendered with from `ng-state`.
- Design comes from the theme snapshot: tokens on the site root and `data-*` attributes. Components read
  nothing else and use container queries on the site root.

## Budgets

- Under 100 KB compressed first-party CSS and JS per page, Angular runtime included, ads excluded (RND-007).
  CI fails on a breach. At most 4 font files per page.
- LCP image gets `fetchpriority="high"`; everything below the fold is lazy.

## Structured data

- Recipe, Article, BreadcrumbList, Person, WebSite JSON-LD; `AggregateRating` from real ratings only;
  FAQPage only when the blogger opts in (POST-011 default; closes at PP8). Validated with Rich Results tests (RND-005).

Run `public-site-reviewer` after any change to public output.
