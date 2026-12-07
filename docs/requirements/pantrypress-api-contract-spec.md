# PantryPress: API Contract Specification

The detailed contract behind `.claude/rules/api-contract.md`, which keeps only the always-binding invariants. A reference to
`api-contract.md` by section, rule number, or prompt means the matching text here. A change to this behavior updates this file in
the same commit, and the rule file only when an invariant itself changes.

Applies to admin API, public site API, and publishing API.

- Routes: admin `/api/v1/sites/{siteSlug}/…`; public `/api/public/v1/…`; publishing `/api/publishing/v1/…`.
  Site work that names no site of the caller's is account-level (PP2.10): creating a site and listing the caller's
  sites at `/api/v1/sites`, checking an address at `/api/v1/slug-availability`, and joining a site through an
  invitation at `/api/v1/site-invitations/accept`, whose site comes only from the invitation's sealed link (PP2.11) -
  never a literal segment beside `{siteSlug}`, where a site could take the same word as its slug.
  The signed-in person's own account (sign-up, password, two-factor, profile) is account-scoped at `/api/v1/account/…` and
  never takes a site (PP1.2).
- The session itself is the exception to "admin routes live in ApiService": `/api/v1/account/session` (sign in, the
  second step, read, sign out) is answered by `PantryPress.Gateway`, because the gateway holds the cookie (PP1.6,
  `gateway.md`). Its request and response records live in `PantryPress.Gateway/Contracts/`, and a test pins the path
  under the declared admin prefix and the gateway's own `/api` endpoints to exactly that set.
- `api/internal/v1` on ApiService is the gateway's alone (PP1.6): the gateway calls it to check credentials and the second
  step, to ask whether a session still stands (`sessions/current`), and to sign a session out (`sessions/end`) (PP1.12).
  The BFF never forwards it, a caller without the gateway's shared secret is answered the unknown-route 404 before
  authentication or a rate limiter counts it, every controller there carries the guard as well, and the host refuses to
  start if one forgets it. It is never routed at the edge.
- Request and response types are records in `Contracts/` per module, never EF entities.
- Errors are RFC 9457 problem details with a stable `code` and a plain-language `title`. Codes are kebab-case and one
  meaning each; a test reads every place one is declared (PP1.12). A route's declared 400 is `ValidationProblemDetails`
  with `errors` optional, because it is either a validation failure or a plain refusal. A lockout's 429 carries
  `Retry-After`. A refusal may carry extension members beside `code` when the caller needs more to act (PP6.6: a refused
  photo delete's `uses`): each a facade error's `Extensions` entry, named camelCase and never an RFC 9457 member, `code`,
  `errors`, or `traceId` - refused when the error is made - holding ids, codes, and titles the caller may already read,
  and declared in the admin document through a `ProblemDetails` subtype. A refusal replayed for its Idempotency-Key
  carries them as they were at the first answer (as PP5.19's `authorName` is replayed). Only ApiService writes them.
- The admin document declares what the gateway answers on its own before a request arrives (401 for a half-finished or
  ended session, 400 `antiforgery-failed` and 403 `cross-origin-blocked` on a write, 502 and 504), because the admin client
  is written from it. A write that cannot be repeated safely says in its description what a retry after a lost answer
  gets (PP1.12).
- Admin v1 - the gateway's session routes included - has no client outside this repository until the admin app ships
  (PP3.8) and public sign-up opens (BIZ-009). Until that release it is pre-release: a breaking change is allowed when
  the OpenAPI document, the contract tests, and the decision log change in the same commit (PP1.12 used this for the
  confirmed-email 403s, the session id header, and the current-session check; PP12.3 will for the spam challenge's
  sign-up field). From that release on, the breaking-change rule below applies to it in full. The publishing API is
  never pre-release (API-009).
- `session-ended` is a 401 everywhere the admin app meets it. On the internal surface it is a 400 the gateway acts on
  (clearing its cookie and answering 401), because there it is a refusal of the gateway's request, not of a browser.
- Pagination is cursor-based with `limit` (max 100).
- Every write that can be retried accepts `Idempotency-Key`; a replay returns the stored result (PP1.9). A route opts in
  with `[Idempotent]` (optionally `Required = true`), and the host refuses to start if that is on a read or on a route
  without a signed-in caller: keys are scoped to the caller, and remembered for 24 hours. A key is 1 to 128 visible ASCII
  characters, bare or quoted. The answers it adds: 400 `idempotency-key-invalid` or `idempotency-key-required`, 409
  `idempotency-key-in-use` with `Retry-After` while the first request runs, and 422 `idempotency-key-reused` for the same
  key on a different request. A replay carries `Idempotent-Replayed: true` and only allow-listed headers, and an
  opted-in write runs to its end even when the caller goes away, so the retry of a lost answer gets it. A route whose
  answer carries a secret (an authenticator key, recovery codes, a publishing key shown once) is marked
  `[AnswersWithSecret]`, and the host refuses it `[Idempotent]`; so does a route that rotates the session
  (`[RefreshesSession]`) or sits on the internal surface. `PUT /api/v1/account/profile` takes no key (PP5.19a): a repeat
  changes nothing, and the name stays out of the store. A post write's stored answer does hold its `authorName`, beside the
  post's own words, so a replay gives the name as it was at the first answer.
- A route that takes a file (PP6.2: `POST /api/v1/sites/{siteSlug}/media`, a photo) takes the file's own bytes as the
  whole body - no form, no JSON - and anything else it needs in the query (`fileName`). The OpenAPI document declares one
  `application/octet-stream` binary body; the content type a client sends is ignored, because what the file is comes from
  its own first bytes, so its 415 (`photo-type-unsupported`) is about the bytes, never about JSON. Its body ceiling is its
  own (`[RequestSizeLimit]` on ApiService, a method-and-path allowance on the gateway's one API route): a declared length
  over the route's ceiling is the edge's 413 `request-too-large`, before anything is read; one declared over the module's
  limit but under the ceiling, or a body that turns out larger than it while it is read, is the module's 413
  (`photo-too-large`).
  The body is never bound or read as a form (`[DisableFormBinding]`), whatever content type it claims; `fileName` is
  declared required, though bound as nullable so the validator answers one left out. The store being away is 503
  `photo-storage-unavailable` with `Retry-After`. An upload is not `[Idempotent]` - holding a 20 MiB body to compare a
  retry is not worth it - so its description says a retry makes a second photo, and it has a per-account allowance, a
  per-account cap on uploads streaming at once, and an instance's cap on uploads streaming at once whoever sends them
  (PP6.8; a 429 for any of them, the caps' `Retry-After` a few seconds; the instance's cap is counted first, so a refusal
  by it spends no account's allowance). Its 201 carries `Location`, the photo's read route (PP6.6); every 201 now does.
  An upload that would take the site past its storage is 409 `storage-full` (PP6.8): before a byte is read when its
  `Content-Length` says so, otherwise once it has been read, with nothing kept either way.
- **Storage (PP6.8)** is `GET .../media/storage`, every member's, on the library's read allowance: `{ usedBytes,
  limitBytes }`, the originals the site keeps (every photo but a refused one) and the most it may keep. `usedBytes` may be
  past `limitBytes` after a smaller allowance (BILL-004); only new uploads are refused. The literal `storage` sits beside
  `{mediaId:guid}`, which a word never matches.
- **The library (PP6.6)** is `GET .../media` (cursor, `limit` to 100, `status`, `mine`), `GET`, `PUT`, and `DELETE
  .../media/{mediaId}`, every member's to list and read; `PUT` and `DELETE` are `[Idempotent]`, each on an allowance of its
  own. `status` is read by name alone, never a number or a list. A change sends every word back as read, with the version -
  the blogger's own, decimal digits, which the photo's processing never moves; one that changes nothing answers 200
  whatever version it sent.
  A photo is answered with an upload's names and the rest of what a blogger may know of it, and never its hash or where a
  file is kept; `problem` is what went wrong, told coarsely (`unsafe`, `not-checked`, `unreadable`, `too-large`,
  `not-prepared`). A refused delete is 409 `photo-in-use` with a `uses` member beside `code`: one entry per post that
  names the photo, its id and title only when the caller may open the post. That member is a facade error's extension
  (`Error.Extensions`), written into the problem document under its own camelCase name; no extension may take a member
  RFC 9457 or this API already defines.
- **A photo's preview (PP6.9a)** is `GET .../media/{mediaId}/preview`, every member's, on an allowance of its own
  (`media-preview`): the admin API's one answer that is not JSON and not `no-store`. Its 200 is `image/jpeg` - one of the
  files made for readers, never the upload - declared as a binary string, with a strong `ETag` and `Cache-Control: private,
  no-cache`: the browser keeps it and asks again with `If-None-Match` each time, so the site policy and the photo's status
  are decided on every showing, and a copy still good is a 304 with nothing read. A day's lifetime was declined in review,
  because a copy would outlive a sign-out, a removal, or a suspension. `photo-preview-not-ready` (404) is a photo of this
  site with nothing to show - read the photo to know whether to ask again; `photo-preview-unavailable` (503, `Retry-After`)
  is the store away, its own code because `photo-storage-unavailable` means an upload kept nothing. Every declared 503
  documents `Retry-After`. An answer that sets or clears a cookie on its way through the gateway is `no-cache, no-store`
  whatever the API said (gateway.md).
- Dates are UTC ISO 8601; the site time zone is applied only for display and scheduling.
- Enums serialize as kebab-case strings, by member name; a member whose name the rule would break says its own wire name
  (`MediaType.WebP` is `webp`, not `web-p`).
- Breaking changes need a new version. Additive changes are fine.
- Every route belongs to a declared API surface (route prefix plus OpenAPI document) - in `ApiSurfaces` on ApiService,
  in `PublicSurface` on the public site (PP2.13) - and the host refuses to start when a route sits outside one:
  unversioned, an undeclared version, or an action whose absolute route escapes the prefix. A new version adds a
  surface; it never edits one. The public site serves controllers only (`PublicControllers.EnsureControllersOnly`), and
  binds no request input until PP12 brings the site-id binding check there with its first endpoint that takes some.
- OpenAPI is generated for every surface, `internal-v1` included (Development only); the publishing API document is
  published (API-009). The gateway's four session routes declare their shapes as endpoint metadata but have no
  document of their own yet (PP2 writes the admin client).
- `api-contract-checker` runs after any contract change; contract tests cover the publishing API.
