# Design system: @pantrypress/ui

PP-D07, PP-D17, THM-001 to THM-013. One library, two entry points (DECIDE default).

## Shared token foundation

- Colors live only in tokens. Components never use literal colors.
- Admin and public tokens share names where meaning is shared; public tokens follow the theme snapshot
  contract in the customization spec section 4: `--L-*` and `--D-*` color pairs, shared `--f-display`,
  `--f-body`, `--display-weight`, `--display-track`, `--base`, `--hscale`, `--r`, `--img-r`, `--measure`.

## The platform's public page (PP-D19, PPL.6)

- The landing page and legal pages on `pantrypress.app` use `@pantrypress/ui` (the admin entry point), never
  `@pantrypress/ui/themes`: they are PantryPress's own brand, not a tenant theme.
- Brand: the CreatorPantry family look, built as PantryPress's own copy (nothing imported from `@creator-pantry/ui`,
  ADR 0007): the robot-chef logo, Fredoka for display and DM Sans for reading, **self-hosted** with explicit loaded
  weights, and the logo's teal and orange leading the palette. The robot is family branding: no copy says or implies
  that it, or anything else, generates content (PP-D12).
- One body size across the page; headings step up from it. Light and dark themes; the focus ring is at least 3:1
  against every surface it can sit on, in both.

## `@pantrypress/ui` (admin)

- Forms, editor chrome, tables, dialogs, toasts, dashboards. Light and dark modes.
- A showcase app documents every primitive with states.

## `@pantrypress/ui/themes` (public)

- The token contract (PP7.4) is `themes/src/styles/tokens.css`, and its names are in `THEME_COLOR_ROLES` and
  `THEME_SHARED_TOKENS`. The site's build loads it, and it ships as `@pantrypress/ui/themes/tokens.css`. It holds 10 color
  roles as `--L-*`/`--D-*` pairs and the 9 shared tokens, with the Market preset's values as defaults. Those sit in
  `:where(.site)`, so a snapshot always wins. Mode is `data-mode` on `.site`: light, dark, or auto. No attribute means
  auto, and an unknown value means light. Dark and auto hold only on a screen, so a printed page is light. Page
  data's theme names exactly these tokens (a test holds them together).
- No color token beyond the contract. A focus ring is drawn in the ink of what it sits on: `accent-text` on `bg` and
  `surface`, `accent-ink` inside an `accent` fill (signup band, banner header), and `hl-ink` inside an `hl` fill
  (announcement bar). `accent-text` on an accent fill is 1:1 in light mode. Each of those pairs is measured at 4.5:1.
  `line` is decoration only, so a control's boundary is `muted` or `accent`. `hl` is a fill read only with `hl-ink`:
  anything drawn in `hl` alone that carries meaning needs a measured outline.
- Colors on a ground are measured on both `bg` and `surface` (customization spec 5.4 as amended at PP7.4).
- SSR-safe reader components only. No hydration inside primitives.
- The reader primitives (PP7.4a) are `Ppr*`, `ppr-*` (ESLint holds the prefix in `themes/`):
  - **The eight:** button, link, tag chip, and input are directives on the browser's own element; image, card,
    pagination, field, and notice are components.
  - **Styles:** they listen to nothing and carry no styles of their own (`ViewEncapsulation.None`). Their one sheet is
    `themes/src/styles/reader.css`, loaded after the tokens and shipped as `@pantrypress/ui/themes/reader.css`, so no
    page holds an inline style or needs its CSP hash. **One written exception** (PP7.4a's hand-off, built at PP7.8): a
    page's sheet may join buttons into one segmented control (`recipe.css`'s `.pps-recipe__pills .ppr-button`), and
    writes geometry alone - never a color, a ring, or a size of its own. It moves to `data-btn=pill` at PP11.7.
  - **Tokens:** the sheet reads only the contract's tokens, plus three hooks that a context on a fill (the highlight
    notice; later the banner header and signup band) sets, each to a role: `--ring` (the focus ring), `--link` (a
    link's words), and `--quiet` (secondary words and a control's boundary). Primary words inherit their color, so a
    fill's ink flows through. Tokens and sheet together stay under 3,000 bytes gzip.
  - **Buttons:** secondary is the same in every button style: the words it sits in, a `muted` boundary, no fill. Option
    and state selectors sit in `:where()`, so `data-btn` wins by value (customization spec 9).
  - **Golden files:** each state has one in `themes/src/primitives/golden/`. A missing file is written once by its spec,
    which then fails until the file is read and committed; nothing rewrites one. The browser run checks the same files
    with axe in both modes, for overflow at 360, 600, 900, and 1280px, and for a focus ring on everything a keyboard
    reaches.
- The site's frame (PP7.5) is the site app's `app/shell/`: the `.site` root (the container), skip link, header, `main`,
  the page's sidebar, and footer, styled by `shell.css` alone, which reads only the contract's tokens and the fill hooks.
  It writes on the root only the option attributes below, each in its kebab-case form. Its header and footer never
  hydrate; the root hydrates only because the page's islands sit inside it.
- Options are expressed as `data-*` attributes on the site root (`data-header`, `data-hero`, `data-card`,
  `data-steps`, `data-btn`, `data-texture`, `data-mark`, `data-layout`, `data-mode`) and handled in CSS.
- Layout breakpoints are container queries on `.site`.
- Fonts are self-hosted from the curated registry. No Google Fonts or remote fonts at runtime. `npm run budget` fails a
  page that can load more than 4 font files or any font from another origin.
- No CSS framework. Every component stays inside the RND-007 budget.
- Every option value has golden and axe tests in both modes.

## Accessibility

- WCAG 2.2 AA in every reachable combination. Text 4.5:1, UI components 3:1, visible focus, reduced motion
  respected, landmarks and skip link in every layout.
