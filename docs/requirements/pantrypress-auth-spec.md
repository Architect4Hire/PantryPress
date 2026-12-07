# PantryPress: Authentication and Authorization Specification

The detailed contract behind `.claude/rules/auth.md`, which keeps only the always-binding invariants. A reference to
`auth.md` by section, rule number, or prompt means the matching text here. A change to this behavior updates this file in
the same commit, and the rule file only when an invariant itself changes.

## Accounts

- ASP.NET Core Identity in `Modules/Accounts`. Email verification required before publishing (ACCT-001), and before
  owning more than one site (PP2.10, `Sites:UnconfirmedAccountSiteLimit`).
- Optional TOTP two-factor; required for `PlatformAdmin`. Setting it up needs a confirmed email address (PP1.12), and a
  reset that confirms an address for the first time clears a second factor the account already had. An authenticator
  code works once; the same right code sent again is refused (`code-already-used`) without counting toward lockout.
- Lockout after 5 wrong passwords or codes, for 15 minutes; its 429 carries `Retry-After` (PP1.12).
- Disposable-email blocking at signup (ACCT-003 default yes).
- An account's display name (`ApplicationUser.DisplayName`, PP5.19a) is what the person is called on what they write:
  nullable, up to 100 UTF-16 units on one line, kept exactly as typed, the same on every blog. `DisplayNameRules` refuses
  a name with nothing to see, a control character, a line or paragraph separator, half a surrogate pair, and the nine marks
  that reorder right-to-left text; `CK_AspNetUsers_DisplayName` refuses a blank one. `GET`/`PUT /api/v1/account/profile`
  read and replace the caller's own, on the signed-in allowance. The security stamp stays, so no session ends; a repeat
  saves nothing; a lost race is `changed-elsewhere`. The name is never logged or audited. `IAccountNames` answers other
  modules by id alone (at most 100, no search, no address) and checks no caller, so its readers are declared in
  `DomainBoundaryTests`; only `AddAccounts` registers it. A seeded local account is named when it is made and never after.

## Browser boundary (BFF)

- The admin SPA never holds tokens. `PantryPress.Gateway` (YARP) holds the session.
- Session cookie: `__Host-pp-session`, host-only, `Secure`, `HttpOnly`, `SameSite=Lax` or stricter (PP-D13,
  PSEC-003). Tenant sites run third-party ad scripts on subdomains of the zone, so no cookie may be scoped to
  `.pantrypress.app`.
- **Where the session lives (PP-D19):** on the zone's apex, `pantrypress.app`, which serves the landing page, the
  sign-in and sign-up screens, and the dashboard under `/dashboard` from one origin. A host-only cookie there is never
  sent to `{slug}.pantrypress.app`. Sign-in, sign-up, email verification, and password reset are routes on that same
  origin, never another host, because a host-only cookie set anywhere else would not reach the dashboard. There is no
  cross-host sign-in handoff. Account and invitation email links open that origin (`Accounts:AppBaseUrl`, the one key both read; PP2.14),
  an invitation's at `/dashboard/join`, behind the dashboard's sign-in like the rest of the app.
- Antiforgery on every state-changing admin request.
- The gateway strips inbound identity headers and adds its own.
- **What the ticket holds (PP1.6):** an account id and that account's Identity security stamp - never a token. The
  gateway forwards both as `X-PP-Account` and `X-PP-Stamp` behind `X-PP-Gateway`, a secret shared with ApiService
  alone and compared in constant time; `X-PP-Mfa` says the second step was passed. The headers carry no authority of
  their own: ApiService reloads the account on every request, compares the stamp, and builds the claims - roles
  included - from the database, so a changed password, a changed second factor, or a revoked role ends a session at
  its next request. A stale session gets 401 `session-ended`, which tells the gateway to clear its cookie. A route
  that rotates the stamp hands the new one back in `X-PP-New-Stamp`, so the caller's own session carries on while the
  account's others end.
- **The second step is bound to the first:** the half-finished ticket carries the stamp, and the second-factor check
  refuses a code whose stamp does not match before counting any attempt, so a code alone never completes a sign-in.
- **A session ends when it is meant to (PP1.12).** Each complete session has its own random id (`X-PP-Sid`) and its
  sign-in time in the ticket. Signing out revokes the id at the API (`RevokedSessions`, remembered 24 hours, purged by the
  Worker), so a copy of the cookie stops working wherever it is presented; and a session ends 12 hours after sign-in
  however busy it is kept, on top of the 8-hour sliding window. The second-step claim counts only while the account still
  has two-step sign-in, so an operator who turns it off stops meeting the `PlatformAdmin` policy at once.

## Roles and policies

| Role | Scope | Can |
| --- | --- | --- |
| Owner | site | Everything, including billing, members, domains, publishing keys |
| Editor | site | All content, design, and moderation |
| Author | site | Own posts and own recipes only (PP4.11); when the Owner requires review (`Sites.ReviewRequired`), publish and schedule are `review-required` and the Author submits instead, which an Editor or Owner approves or returns (POST-010, PP5.17) |
| PlatformAdmin | platform | Operator console only, audited; granted only to an account that confirmed its address (PP1.12) |

- Policies are named (`SiteOwner`, `SiteEditor`, `SiteAuthor`, `PlatformAdmin`) and checked in controllers;
  facades re-check resource ownership (an Author editing someone else's post).
- Site roles come from `SiteMembers` (PP2.3), never from Identity roles. Each role covers the ones below it. A membership
  is Active or Suspended; a suspended member keeps the role and reaches nothing. Every site keeps an active Owner: the last
  one cannot be demoted, suspended, or removed, and the database refuses it too (`tenancy.md`, "Tenant root").
- A site policy decides by the route's `{siteSlug}` and the signed-in account, in the authorization middleware ahead of
  the idempotency step; the decision is the Sites facade's, never the host's. No such site, a deleted site, no membership,
  and a suspended one are one answer, 404 `site-not-found`; a member whose role is too low gets 403 `site-role-required`.
  The host refuses to start when a `{siteSlug}` route lacks a site policy, or a site policy sits anywhere else, or a
  route names a site after `sites/` by anything but a required `{siteSlug}` - another value, a literal, or an
  optional slug. Only the policy's handler asks the decision (PP2.14).
- Every signed-in request to a `{siteSlug}` route is counted per account before the policy looks the caller up
  (`RateLimits:SiteLookupsPerAccountPerMinute`, kept above the sum of the site routes' own allowances; `ApiRateLimitOptions` says the sum), so a refused lookup - a database read whatever it answers - is
  bounded too; each route's own allowance counts only what the policy lets in (PP2.14).
- Membership lookups are cached for one request only, keyed by account and slug, and never across requests.
- An Editor is offered the site's active members to name on a post, and an Author themself, as ids and names alone
  (`post-authors`, PP5.19). Posts decides that, and asks Sites through `ISiteActiveMembers`, which takes no site, throws when
  none was entered, checks no caller (its readers are declared in `DomainBoundaryTests`), and says nothing of a member but
  the id, in id order: join order, and the members list's cursor, would say when each joined.
- Only an Owner lists, re-roles, and removes members (PP2.11b), naming a member by their account id within the route's site;
  an id that is not a member there is 404 `member-not-found`, alike for another site's member. A change takes effect at the
  member's next request, since roles are read from `SiteMembers` every time; no security stamp rotates. A change that would
  leave no active Owner is 409 `last-owner`, whether `SiteRoles` refuses it or the database does (the trigger, a deadlock).

## Publishing keys (PP-D15, PSEC-008)

- Created by Owners, shown once, stored hashed (SHA-256 with a per-key salt), scoped (`posts:write`,
  `media:write`, `posts:publish`), revocable, rate-limited, never logged.
- Sent as `Authorization: Bearer pp_live_…`. Key prefix is stored for lookup; the rest is compared in
  constant time.
