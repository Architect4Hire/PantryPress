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
