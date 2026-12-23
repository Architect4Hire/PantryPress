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

## Sanitizer (RND-002, PP7.3)

- A body's blocks become HTML in Rendering's `BlockHtmlRenderer` when page data is built, and every piece passes
  `BodyHtmlSanitizer` (HtmlSanitizer 11.0.88, AngleSharp; only that file names it). What it returns is what ships:
  `SanitizedHtml` has only a private constructor and one maker, which runs the library, and a page-data HTML segment is
  made only from one (PP7.11's builder is the one file that may; a test finds no other). The renderer's every block passes
  it byte for byte, and the XSS corpus
  (`PantryPress.Tests/Rendering/Corpus/xss-payloads.txt`) comes out holding nothing else; add to the corpus, never
  rewrite it.
- The allow-list (`BodyHtmlAllowList`; a change here is a change there, to the renderer, and to the test's copy):

  | Tag | Attributes and the values they may hold |
  | --- | --- |
  | `p`, `strong`, `em`, `ul`, `li`, `blockquote`, `hr`, `picture` | none |
  | `a` | `href`: absolute `https:`, `http:`, or `mailto:`, printable ASCII, no user name before the host |
  | `h2`, `h3` | `id`: `[a-z0-9]` words joined by single hyphens |
  | `ol` | `start`: a whole number from 1 |
  | `aside` | `class`: `tip` or `note` |
  | `figure` | `class`: `image`, `gallery`, or `video` |
  | `source` | `type` (`image/avif`, `image/webp`), `srcset`, `sizes` |
  | `img` | `src`, `srcset`, `sizes`, `width`, `height`, `alt`, `loading` (`lazy`), `fetchpriority` (`high`) |
  | `iframe` | `src`, `title`, `loading` (`lazy`), and the exact `allow`, `referrerpolicy`, and `sandbox` the renderer writes |

- Photo addresses are paths under `/media/` on the site's own host (no scheme, host, `//`, `/.`, or query); a `srcset` is
  such paths with widths. No `data:` address of any kind. A frame is `https://www.youtube-nocookie.com/embed/{id}` or
  `https://player.vimeo.com/video/{id}?dnt=1` (owner-approved, PP7.3), built by `VideoEmbeds` from a host and an id. Anything
  else - `style`, `on*`, comments, other tags with what they hold - is removed; a photo left with no `src` goes, and so
  does a frame without every one of `src`, `title`, `loading`, `allow`, `referrerpolicy`, and `sandbox` as the renderer writes them. `alt` and `title` are words, never run, so they keep a value the library alone would refuse (`&{`).
- What the renderer or sanitizer writes is part of what page data holds, so any change to its bytes - the allow-list, the
  renderer, or a new HtmlSanitizer or AngleSharp version - comes with a `PageDataSchema.Version` bump and its rebuild.
- Heading ids come from their words (`BodyAnchors`); recipe cards are `recipe-1`, `recipe-2`, … The page around a body takes
  its ids from `BodyAnchors.ShellIds`, which no heading ever gets.
- The SSR server inserts HTML only through `ppsBodyHtml` (`page-data/body-html.ts`), and only a page-data HTML segment:
  it sets `innerHTML` through `Renderer2`, because an `[innerHTML]` binding would strip the allow-list's frame and photo
  attributes and add Angular's sanitizer (about 4 KB) to every page. `innerHTML` and `bypassSecurityTrust*` are lint
  errors in every other file.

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
- What does not change after the server renders it sits in `@defer (hydrate never)`, and the browser is handed only what
  hydrating code reads (`forBrowser`, PP7.6): a post's body keeps each part in its place and kind but not its HTML, and its
  head only its title. A component that starts reading a field in the browser keeps that field in `forBrowser` too, or
  the reader with JavaScript gets less than the reader without it (ARCH-008).
- The document has no `<base>` (PP7.5): a fragment link (`#main`, `#recipe-1`) must stay on its own page, and with a base
  it would lead to the home page. The router's base is `APP_BASE_HREF`, and the build names its files from the root
  (`deployUrl: "/"`).

## Budgets

- Under 110 KB compressed first-party CSS and JS per page, Angular runtime included, ads excluded (RND-007; raised
  from 100 KB at PP7.9, measured). CI fails on a breach. At most 4 font files per page. A chunk no reader can ever
  fetch - a `@defer` block whose triggers are all `hydrate …` - is reported apart from the budget, not counted in it
  (`scripts/defer-blocks.mjs`, PP7.8).
- LCP image gets `fetchpriority="high"`; everything below the fold is lazy.

## Structured data

- Recipe, Article, BreadcrumbList, Person, WebSite JSON-LD; `AggregateRating` from real ratings only;
  FAQPage only when the blogger opts in (POST-011 default; closes at PP8). Validated with Rich Results tests (RND-005).

Run `public-site-reviewer` after any change to public output.
