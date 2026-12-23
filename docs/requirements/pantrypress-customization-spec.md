# PantryPress: Site Customization Spec

Version 1.2, 2026-10-22. Adopted by the owner as PP-D17, with sections and pages per PP-D18; the requirements (THM-001 to THM-013, RCP-010) and SCRUB phase PP11 now point here. Suggested repository home: `docs/requirements/pantrypress-customization-spec.md`.

Source mockups:

- Mockup 1, "light customization" (the superseded v1 option set): `pantrypress-post-mockup.html`
- Mockup 2, "Studio" (expanded personalization): `pantrypress-studio-mockup.html`

Both live in `docs/design/mockups/`. This spec defines every option in both mockups, with the allowed values, defaults, render contract, validation rules and acceptance tests. Claude Code should be able to rebuild both mockups' behavior from this spec in the real PantryPress stack (ASP.NET Core + Aspire, Angular 22 SSR, `@pantrypress/ui` with a `/themes` entry point).

> **Status.** Studio customization is adopted (PP-D17, 2026-10-22). Options marked **Studio** are in scope. Options marked **v1** describe the first mockup's smaller option set; under PP-D17 the v1 themes become presets and the v1-only fields (`theme`, `accentIndex`, `fontPair`, v1 `header` and `layout`) are not built. The `level` field stays so Starter can be limited (section 15).

---

## 1. How to use this with Claude Code

1. Give Claude Code this file plus `pantrypress-requirements.md`.
2. Build in the order of SCRUB phase PP11 in `pantrypress-scrub-prompts.md` (section 17 here is the outline it was made from). Each prompt is one seam.
3. Use the two mockup HTML files as the visual reference. Their CSS shows the intended look for each value. Their JavaScript is a stand-in: in the product, all of this is computed on the server.
4. Treat every MUST in this file as an acceptance criterion.

---

## 2. Standards that apply to every option

| ID | Standard |
| --- | --- |
| CUS-STD-01 | **Typed settings only.** Every option is a field with an enum, bounded number, color or bounded string. There is no free-form CSS, HTML, JavaScript, template, font upload or plugin. |
| CUS-STD-02 | **Server is the source of truth.** Settings are validated in the API (FluentValidation or equivalent) and again when the theme snapshot is built. Invalid values are rejected with a plain-language message, never silently coerced, except the contrast auto-fix in section 5, which is by design. |
| CUS-STD-03 | **Render contract.** Settings render as (a) CSS custom properties on the `.site` root element and (b) `data-*` attributes on the same element. Components style themselves only through those tokens and attributes. No component reads settings directly. |
| CUS-STD-04 | **Precomputed tokens.** All derived colors (dark-mode accent, readable link color, ink on accent) are computed on the server when settings are saved and stored in the theme snapshot. The public page does no color math. |
| CUS-STD-05 | **Accessibility.** Every reachable combination meets WCAG 2.2 AA: body text 4.5:1, large text and UI components 3:1, visible focus, reduced motion respected. Section 5 enforces color; section 6 limits type sizes. |
| CUS-STD-06 | **Performance.** Customization adds no JavaScript to public pages. Total first-party CSS + JS stays under the 100 KB compressed budget (RND-007) for every preset. Fonts are self-hosted WOFF2, subset to Latin + Latin Extended, at most 2 families and 4 font files per page. |
| CUS-STD-07 | **Preview then apply.** Changes are drafts until applied. The admin preview renders the blogger's own latest post with the draft settings (THM-004). Apply writes a new immutable theme snapshot and purges the site's edge cache. |
| CUS-STD-08 | **Revert.** The last 20 applied snapshots are kept. The blogger can restore any of them, or reset to a preset. |
| CUS-STD-09 | **Light, dark, auto.** Every color token has a light and a dark value. `auto` follows the reader's `prefers-color-scheme`. |
| CUS-STD-10 | **Plan gating.** Options gated by plan (section 15) are hidden or read-only with an upgrade explanation. A downgrade never deletes settings; gated values fall back to defaults at render time and are restored on upgrade (BILL-004). |
| CUS-STD-11 | **Text sanitization.** All text options are plain text: trimmed, HTML-encoded on output, no markup, no URLs except the announcement link field, which must be `https://` or a site-relative path. |
| CUS-STD-12 | **Fixed reader features.** Jump to recipe, print, servings scaling, US/metric toggle, cook mode, breadcrumbs, affiliate disclosure and the consent banner cannot be turned off by any option. |

---

## 3. Settings data model

One `SiteThemeSettings` document per site, stored as JSON on the site's theme record with a `schemaVersion`. The API and the Angular admin share one schema.

### 3.1 TypeScript (Angular admin and SSR)

```ts
export type Mode = 'auto' | 'light' | 'dark';
export type ThemeId = 'market' | 'hearth' | 'larder';
export type Tone = 'white' | 'paper' | 'cool' | 'blush' | 'sage';
export type HeadingFont = 'bricolage-grotesque' | 'fraunces' | 'archivo' | 'playfair-display' | 'dm-serif-display' | 'caprasimo' | 'young-serif';
export type BodyFont = 'literata' | 'source-serif-4' | 'lora' | 'nunito-sans' | 'karla';
export type FontPair = 'theme' | 'serif' | 'sans';                 // v1 only
export type MarkShape = 'circle' | 'square' | 'stamp' | 'none';
export type ButtonStyle = 'solid' | 'pill' | 'outline' | 'shadow';
export type Texture = 'none' | 'grain' | 'dots' | 'gingham' | 'lines';
export type HeaderStyle = 'split' | 'centered' | 'banner' | 'stacked' | 'minimal';
export type HeroStyle = 'standard' | 'fullbleed' | 'overlay' | 'split';
export type SidebarPosition = 'right' | 'left' | 'none';
export type CardStyle = 'classic' | 'magazine' | 'index';
export type StepStyle = 'circle' | 'numeral' | 'plain';
export type PostModule = 'ad-after-card' | 'share' | 'signup-end' | 'reviews' | 'author-box';
export type RecipeBadge = 'kitchen-tested' | 'freezer-friendly' | 'one-bowl' | 'kid-favorite'
  | 'make-ahead' | 'gluten-free' | 'dairy-free' | 'vegan' | 'under-30-min' | 'budget';

export interface SiteThemeSettings {
  schemaVersion: 1;
  level: 'v1' | 'studio';            // which option set this site uses (plan + feature flag)
  presetId: string | null;           // last preset applied; null once anything is edited
  mode: Mode;

  // v1
  theme: ThemeId;
  accentIndex: 0 | 1 | 2;            // index into the theme's accessible accent pairs
  fontPair: FontPair;
  header: 'split' | 'centered' | 'minimal';   // v1 subset of HeaderStyle
  layout: 'sidebar' | 'single';
  logoMediaId: string | null;
  faviconMediaId: string | null;

  // Studio (ignored when level = 'v1')
  brand: { siteName: string; tagline: string; monogram: string; markShape: MarkShape };
  color: { brand: string; highlight: string; tone: Tone };   // brand/highlight: '#rrggbb'
  type: { heading: HeadingFont; body: BodyFont; basePx: number; headingScalePct: number; dropCap: boolean };
  shape: { radiusPx: number; imageRadiusPx: number; buttons: ButtonStyle; texture: Texture };
  header2: { style: HeaderStyle; announcement: { enabled: boolean; text: string; href: string | null } };
  post: { hero: HeroStyle; sidebar: SidebarPosition; measurePx: number };
  card: { style: CardStyle; steps: StepStyle; showChefNote: boolean; jumpLabel: string };
  sections: {
    order: PostModule[];                                   // all 5, each exactly once
    hidden: PostModule[];                                  // subset of order
    gallery: boolean; inlineSignup: boolean; ads: boolean; relatedRow: boolean;
  };
  personal: { signOff: { enabled: boolean; text: string }; newsletterHeading: string; newsletterButton: string };
}
```

Per-recipe options (badges, chef note text) live on the recipe, not the site: `Recipe.badges: RecipeBadge[]` (max 4) and `Recipe.chefNote: string | null` (max 280 chars). The site setting `card.showChefNote` only controls whether the note renders.

### 3.2 C# (API)

Mirror the TypeScript as `record` types under `Modules/Sites/Domain/Theme/`. Enums serialize as kebab-case strings (`JsonStringEnumConverter` with a kebab-case naming policy). Validation lives in `SiteThemeSettingsValidator`.

### 3.3 Theme snapshot (what the renderer reads)

```ts
export interface ThemeSnapshot {
  id: string; siteId: string; createdUtc: string; settingsHash: string;
  attributes: Record<string, string>;            // every data-* attribute for .site
  tokens: { light: Record<string, string>; dark: Record<string, string>; shared: Record<string, string> };
  fonts: { heading: FontFace; body: FontFace; extra: FontFace[] };  // extra = Caveat when needed
  text: { siteName: string; tagline: string; monogram: string; announcement?: { text: string; href?: string };
          signOff?: string; newsletterHeading: string; newsletterButton: string; jumpLabel: string };
  sections: { order: PostModule[]; hidden: PostModule[]; gallery: boolean; inlineSignup: boolean; ads: boolean; relatedRow: boolean };
  contrastReport: ContrastReport;                // section 5.5
}
```

SSR writes `tokens.shared` and `tokens.light` as inline custom properties on `.site`, writes `tokens.dark` inside a generated `<style>` block (see 4.3), and sets `attributes` on `.site`.

---

## 4. Token contract

### 4.1 Color tokens

Each token exists as `--L-<name>` (light) and `--D-<name>` (dark). The active `--<name>` is chosen by mode.

| Token | Meaning | Used for |
| --- | --- | --- |
| `bg` | Page background | body, cards that sit on the page |
| `surface` | Raised or tinted panels | callouts, recipe tools bar, related row, rating box |
| `ink` | Body text | all running text |
| `muted` | Secondary text | captions, meta, labels (must still pass 4.5:1 on `bg` and `surface`) |
| `line` | Borders and dividers | 1px rules and dividers, which are decoration; a control's boundary is `muted` or `accent` (PP7.4) |
| `accent` | Brand fill | buttons, recipe card border, step circles, signup band, banner header |
| `accent-ink` | Text on `accent` | button labels, text in banner header and signup band |
| `accent-text` | Brand color used as text on `bg` and `surface` | links, tip labels, big numerals, sign-off, and the focus ring on either ground (PP7.4) |
| `hl` | Highlight | stars, badges, announcement bar, avatar; read only with `hl-ink`, so anything drawn in `hl` alone that carries meaning (stars) needs a measured outline (PP7.4, PP12) |
| `hl-ink` | Text on `hl` | announcement text, badge text |

v1 themes predate `accent-text` and `hl-ink`. In v1, set `accent-text = accent` and `hl-ink = #2a1d05`; the v1 accent pairs in 7.2 were picked to pass without them.

### 4.2 Shared tokens

| Token | Type | Studio source | v1 source |
| --- | --- | --- | --- |
| `--f-display` | font stack | `type.heading` (section 6) | theme or `fontPair` |
| `--f-body` | font stack | `type.body` | theme or `fontPair` |
| `--display-weight` | number | from heading font registry | theme |
| `--display-track` | em | from heading font registry | theme |
| `--base` | px | `type.basePx` | fixed 17px (16px under 560px container width) |
| `--hscale` | unitless | `type.headingScalePct / 100` | 1 |
| `--r` | px | `shape.radiusPx` | theme (Market 10, Hearth 18, Larder 2) |
| `--img-r` | px | `shape.imageRadiusPx` | same as `--r` |
| `--measure` | px | `post.measurePx` | 720px |

### 4.3 Mode resolution (CSS)

```css
.site { --bg: var(--L-bg); /* …every color token… */ }
.site[data-mode="dark"] { --bg: var(--D-bg); /* … */ color-scheme: dark; }
@media (prefers-color-scheme: dark) { .site[data-mode="auto"] { --bg: var(--D-bg); /* … */ color-scheme: dark; } }
```

*As built (PP7.4, `@pantrypress/ui/themes/tokens.css`):*
- The defaults (the Market preset) sit in `:where(.site)`, so a snapshot's values always win.
- Light sets `color-scheme: light`.
- A missing `data-mode` means auto, and an unknown value means light.
- Dark and auto hold only on a screen (`@media screen`), so a printed page is always light (CUS-STD-12).
- A focus ring is drawn in the ink of what it sits on: `accent-text` on a ground, `accent-ink` in an `accent` fill, and
  `hl-ink` in an `hl` fill.

The mockups also listen to the artifact viewer's `data-theme` attribute. The product does not need that; only `prefers-color-scheme` matters.

### 4.4 Data attributes on `.site`

`data-mode`, `data-theme-name` (v1), `data-fonts` (v1), `data-header`, `data-layout`, `data-hero`, `data-card`, `data-steps`, `data-btn`, `data-texture`, `data-mark`, and class `dropcap` when `type.dropCap` is true.

`data-layout` values are `right | left | single` in Studio. v1 `sidebar` maps to `right`.

*As built (PP7.5):* the site root writes exactly the nine attributes `design-system.md` lists (`data-mode`, `data-header`,
`data-layout`, `data-hero`, `data-card`, `data-steps`, `data-btn`, `data-texture`, `data-mark`), each only when its value
is lower-case words joined by single hyphens. The v1 `data-theme-name` and `data-fonts` are not written, because PP-D17
builds no v1 field. The `dropcap` class is PP11.5's to write. A snapshot that still carries the v1 names is harmless,
since they are dropped, but PP11.4's builder should stop emitting them.

---

## 5. Color rules (Studio)

### 5.1 Inputs

- `color.brand`: any `#rrggbb`. Default `#2f6b3a`.
- `color.highlight`: any `#rrggbb`. Default `#f2c94c`.
- `color.tone`: one of the five tones below. Default `white`.

Quick swatches offered in the admin (not limits):
brand `#2f6b3a #1f5f7a #8a2f4b #c2410c #6d28d9 #d9a400 #0f766e`; highlight `#f2c94c #ffb4a2 #9ad0ec #c8e6a0 #f6a5c0`.

### 5.2 Tones (fixed neutrals)

| Tone | Mode | bg | surface | ink | muted | line |
| --- | --- | --- | --- | --- | --- | --- |
| white | L | `#ffffff` | `#f4f4f1` | `#1c1c1c` | `#5c5c5c` | `#e2e2de` |
| white | D | `#131313` | `#1d1d1d` | `#ececec` | `#a3a3a3` | `#2e2e2e` |
| paper | L | `#fbf7ef` | `#f2ead9` | `#2b2318` | `#6b5d48` | `#e6dcc8` |
| paper | D | `#17140f` | `#221d16` | `#efe8dc` | `#b3a68f` | `#363024` |
| cool | L | `#f5f8fb` | `#e8eff6` | `#152230` | `#4f6173` | `#d6e0ea` |
| cool | D | `#0f141a` | `#18202a` | `#e6edf5` | `#9eb0c2` | `#2a3542` |
| blush | L | `#fdf6f5` | `#f7e6e3` | `#2d1a1a` | `#6e5250` | `#ecd6d2` |
| blush | D | `#1a1213` | `#251a1c` | `#f4e8e8` | `#bba2a2` | `#3b2a2c` |
| sage | L | `#f4f7f1` | `#e6eedf` | `#1b2618` | `#55654f` | `#d6e1cd` |
| sage | D | `#11160f` | `#1a2117` | `#e7eee3` | `#a1b09a` | `#2c3828` |

Each tone MUST be verified by a unit test: `ink` and `muted` at least 4.5:1 on both `bg` and `surface`, in both modes.

### 5.3 Math (WCAG 2.x)

```
channel(c) = c/255 <= 0.03928 ? (c/255)/12.92 : ((c/255 + 0.055)/1.055)^2.4
L(hex)     = 0.2126 R + 0.7152 G + 0.0722 B          (channels linearized)
ratio(a,b) = (max(La,Lb) + 0.05) / (min(La,Lb) + 0.05)
mix(a,b,t) = per-channel a + (b − a)·t, rounded, clamped 0–255
towards(c, target, grounds, min):
    t = 0; out = c
    while any(ratio(out, g) < min for g in grounds) and t < 1: t += 0.05; out = mix(c, target, t)
    return out
inkOn(c)   = ratio(c, #ffffff) >= ratio(c, #141414) ? #ffffff : #141414
```

### 5.4 Derived tokens

| Token | Light | Dark |
| --- | --- | --- |
| `accent` | `brand` | `towards(brand, #ffffff, [D.bg, D.surface], 3.0)` |
| `accent-ink` | `inkOn(L.accent)` | `inkOn(D.accent)` |
| `accent-text` | `towards(brand, #000000, [L.bg, L.surface], 4.5)` | `towards(brand, #ffffff, [D.bg, D.surface], 4.5)` |
| `hl` | `highlight` | `highlight` |
| `hl-ink` | `inkOn(highlight)` | `inkOn(highlight)` |

*Amended 2026-12-22 (PP7.4, owner-approved):* `towards` must clear the surface as well as the page. Tip labels and links
inside callouts are `accent-text` on `surface`, and buttons in the recipe tools bar are `accent` on `surface`. Against the
page alone, the Market brand's dark `accent-text` came out at `#598961`: 4.58:1 on `bg` but 4.15:1 on `surface`. The
paper, cool, blush and sage tones landed between 4.05:1 and 4.16:1. Its dark `accent` was 2.94:1 on `surface`. With both
grounds the values are `#63906b` (5.07:1 and 4.60:1) and `#447a4e` (3.66:1 and 3.32:1). The light `accent` stays the
brand as entered, under the first rule below.

Rules:

- `accent` as a fill must reach 3:1 against `bg` and `surface` (UI component contrast; `surface` since PP7.4). If the light `brand` fails 3:1 on `L.bg`, accept it as a fill but note it in the contrast report; borders and buttons still pass because `accent-ink` on `accent` is checked at 4.5:1.
- If `inkOn(accent)` still gives less than 4.5:1 (mid-tone colors such as `#888888`), the save is rejected with: "This brand color is too close to mid-grey for readable button text. Pick a darker or lighter shade." The admin suggests the nearest passing shade by running `towards` in both directions.
- Same rule for `highlight` with `hl-ink`.

### 5.5 Contrast report

Stored on the snapshot and shown next to the color picker:

```ts
interface ContrastReport {
  brandOnBg: number;            // e.g. 5.8
  linkAdjusted: boolean;        // accent-text != brand in light mode
  darkLinkAdjusted: boolean;
  accentInk: number; hlInk: number;
  status: 'pass' | 'auto-fixed' | 'rejected';
}
```

Admin display: `AA 5.8:1` (green) when it passes untouched, or `3.1:1 · text auto-darkened` (amber) when `accent-text` was adjusted.

---

## 6. Typography

### 6.1 Font registry

All self-hosted WOFF2 from the `@pantrypress/ui/themes/fonts` package (OFL-licensed, from Google Fonts sources). Only the weights listed ship.

| Key | Family | Role | Weights | `--display-weight` | `--display-track` | Fallback |
| --- | --- | --- | --- | --- | --- | --- |
| bricolage-grotesque | Bricolage Grotesque | heading | 500, 700, 800 | 800 | -0.02em | system-ui, sans-serif |
| fraunces | Fraunces | heading | 500, 700 | 700 | -0.01em | Georgia, serif |
| archivo | Archivo | heading | 500, 700, 800 | 800 | -0.025em | "Helvetica Neue", Arial, sans-serif |
| playfair-display | Playfair Display | heading | 700, 800 | 800 | -0.01em | Georgia, serif |
| dm-serif-display | DM Serif Display | heading | 400 | 400 | 0 | Georgia, serif |
| caprasimo | Caprasimo | heading | 400 | 400 | 0 | Georgia, serif |
| young-serif | Young Serif | heading | 400 | 400 | -0.01em | Georgia, serif |
| literata | Literata | body | 400, 600 | — | — | Georgia, serif |
| source-serif-4 | Source Serif 4 | body | 400, 600 | — | — | Georgia, serif |
| lora | Lora | body | 400, 600 | — | — | Georgia, serif |
| nunito-sans | Nunito Sans | body | 400, 700 | — | — | system-ui, sans-serif |
| karla | Karla | body | 400, 700 | — | — | system-ui, sans-serif |
| caveat | Caveat | accent only | 600 | — | — | "Segoe Script", cursive |

Caveat loads only when the sign-off is on or the card style is `index`. Preload only the heading font's display weight and the body 400 file.

### 6.2 Options

| Option | Type | Range / values | Default | Level |
| --- | --- | --- | --- | --- |
| `type.heading` | enum | 7 heading keys | bricolage-grotesque | Studio |
| `type.body` | enum | 5 body keys | literata | Studio |
| `type.basePx` | int | 15–20, step 1 | 17 | Studio |
| `type.headingScalePct` | int | 85–130, step 5 | 100 | Studio |
| `type.dropCap` | bool | | false | Studio |
| `fontPair` | enum | theme, serif (Fraunces + Source Serif 4), sans (Archivo + Nunito Sans) | theme | v1 |

### 6.3 Type scale

| Element | Size |
| --- | --- |
| Body | `var(--base)`, line-height 1.65; drops to 16px when `basePx` > 16 and the container is under 560px |
| Post title | `clamp(30px, 5.2cqi, 50px) × --hscale` |
| Overlay hero title | `clamp(30px, 5.6cqi, 60px) × --hscale` |
| Split hero title | `clamp(30px, 4.6cqi, 52px) × --hscale` |
| H2 in post | `28px × --hscale` |
| Recipe card title | `30px × --hscale` (index card: Caveat 44px, not scaled) |
| Masthead header wordmark | `clamp(40px, 9cqi, 92px)` |
| Banner header wordmark | `clamp(32px, 6cqi, 56px)` |

Headings use `text-wrap: balance`. Drop cap: first paragraph of the post body, display font, `3.6em`, floated, color `accent-text`.

---

## 7. Theme presets and v1 themes

### 7.1 v1 themes (THM-001)

| Theme | Heading / body | `--r` | Light bg / surface / ink / muted / line | Dark bg / surface / ink / muted / line |
| --- | --- | --- | --- | --- |
| Market | Bricolage Grotesque 800 / Literata | 10px | `#ffffff #f2f6f0 #1b231c #586a5b #dce4d9` | `#121712 #1b221c #e8eee6 #9fb0a0 #2c372d` |
| Hearth | Fraunces 700 / Nunito Sans | 18px | `#fbf8f6 #f3ebe7 #2a1d22 #6e5a61 #e8dcd6` | `#1a1215 #251a1f #f1e7ea #b9a3aa #3b2a31` |
| Larder | Archivo 800 / Source Serif 4 | 2px | `#f6f6f3 #ffffff #14161f #555a6e #d9dbe2` | `#0f1118 #181b25 #eceef5 #a2a7bb #2b2f3d` |

Highlight per theme: Market `#f2c94c` / `#e0b93f`, Hearth `#e8a33d`, Larder `#f4c430`.

Theme names are placeholders until THM-001's DECIDE is closed.

### 7.2 v1 accent pairs (`accentIndex`)

Each entry: light accent, dark accent, light accent-ink, dark accent-ink.

| Theme | 0 | 1 | 2 |
| --- | --- | --- | --- |
| Market | `#2f6b3a #7cc48a #fff #0d1a10` | `#1f5f7a #7cc3e0 #fff #0b1d26` | `#7a4b12 #e2b06a #fff #24170a` |
| Hearth | `#8a2f4b #e48aa6 #fff #2a0f19` | `#9b3a1c #f09a77 #fff #2a1108` | `#3d5a2a #a7cf8a #fff #132008` |
| Larder | `#2a3f8f #a3b3ff #fff #0f1430` | `#0f6b62 #6fd8cb #fff #062421` | `#8c1d2c #ff9aa6 #fff #2b070c` |

### 7.3 Studio presets

A preset writes every listed field and sets `presetId`. Any later edit sets `presetId = null`. Fields not listed keep their current values (text, sections, personal touches).

| Preset | brand | highlight | tone | heading / body | radius / image radius | buttons | texture | header | hero | sidebar | card | steps | mark | heading scale |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Market | `#2f6b3a` | `#f2c94c` | white | Bricolage / Literata | 10 / 10 | solid | none | split | standard | right | classic | circle | circle | 100 |
| Hearth | `#8a2f4b` | `#f6a5c0` | blush | Fraunces / Nunito Sans | 18 / 24 | pill | none | centered | standard | none | classic | circle | circle | 105 |
| Larder | `#1f3f9a` | `#f2c94c` | cool | Archivo / Source Serif 4 | 0 / 0 | shadow | lines | stacked | split | right | magazine | numeral | none | 115 |
| Farmhouse | `#b23a2e` | `#f2c94c` | paper | Young Serif / Lora | 6 / 4 | solid | gingham | banner | overlay | right | index | plain | stamp | 105 |
| Sunny | `#c2410c` | `#ffd166` | white | Caprasimo / Karla | 24 / 32 | pill | dots | banner | fullbleed | none | magazine | numeral | square | 110 |
| Supper Club | `#0f766e` | `#e9b872` | sage | DM Serif Display / Source Serif 4 | 2 / 2 | outline | grain | centered | split | left | classic | numeral | stamp | 120 |

Every preset MUST pass the full accessibility and performance test matrix (section 18) in both modes.

---

## 8. Brand and logo

| Option | Type | Rules | Default | Level |
| --- | --- | --- | --- | --- |
| `brand.siteName` | string | 1–60 chars | site name from signup | Studio (v1 uses the site record's name) |
| `brand.tagline` | string | 0–120 chars; empty hides it | "" | v1 + Studio |
| `brand.monogram` | string | 1–3 chars, letters, digits or `&` | initials of site name | Studio |
| `brand.markShape` | enum | circle, square, stamp, none | circle | Studio |
| `logoMediaId` | media | PNG, SVG (sanitized), WebP; at most 1200×400; when set it replaces the monogram mark | null | v1 |
| `faviconMediaId` | media | square, at least 512×512; generates 32, 180 and 512 sizes | monogram rendered on `accent` | v1 |

Mark rendering: 44px. Circle = `border-radius: 50%`, filled `accent`, text `accent-ink`. Square = `border-radius: calc(var(--r) × 0.6)`. Stamp = transparent with a double ring (`inset 0 0 0 2px accent, inset 0 0 0 5px bg, inset 0 0 0 6px accent`) and text in `accent-text`. None = wordmark only.

---

## 9. Shape and surface

| Option | Type | Range / values | Default | Level |
| --- | --- | --- | --- | --- |
| `shape.radiusPx` | int | 0–28 | 10 | Studio |
| `shape.imageRadiusPx` | int | 0–40, step 2 | 10 | Studio |
| `shape.buttons` | enum | solid, pill, outline, shadow | solid | Studio |
| `shape.texture` | enum | none, grain, dots, gingham, lines | none | Studio |

Buttons:

- **solid:** fill `accent`, text `accent-ink`, radius `--r`.
- **pill:** solid, but radius 999px (also applies to the servings and units pills).
- **outline:** primary buttons become transparent with a 1.5px `accent` border and `accent-text` label.
- **shadow** ("Offset" in the UI): 1.5px `ink` border and `box-shadow: 3px 3px 0 var(--ink)`.

Buttons inside the signup band and banner header always use inverted colors (`accent-ink` fill, `accent` text) whatever the button style.

*As built (PP7.4a):* each style above is a primary button's look. A secondary button looks the same in every style: no
fill, the words of what it sits in, and a 1.5px boundary in `muted` (or its context's ink). That way the outline style
never makes a primary look like a secondary. A toggle's pressed state is the primary fill, and its unpressed state is
secondary. The tag chip's radius follows `--r`, as the buttons' does, so `pill` applies to it too. The style rules
select `.site[data-btn=…] .ppr-button`; the primitives' own variant and state selectors sit in `:where()`, so a style
wins by its values.

Textures are CSS backgrounds on `.site`, built only from tokens so they follow the mode:

| Texture | CSS |
| --- | --- |
| grain | two `radial-gradient(color-mix(in srgb, var(--ink) 9% / 6%, transparent) 0.6px, transparent 0.8px)` layers at 7px and 11px, offset 3px 5px |
| dots | `radial-gradient(var(--line) 1.2px, transparent 1.4px)` at 18px |
| gingham | two crossing `linear-gradient(color-mix(in srgb, var(--accent) 7%, transparent) 50%, transparent 50%)` at 28px |
| lines | `repeating-linear-gradient(0deg, transparent 0 31px, var(--line) 31px 32px)` |

Textures apply to the page background only. Header, footer, recipe card, signup, callouts and inputs keep solid backgrounds so text never sits on a pattern.

---

## 10. Header

| Option | Type | Values | Default | Level |
| --- | --- | --- | --- | --- |
| `header` (v1) | enum | split, centered, minimal | split | v1 |
| `header2.style` | enum | split, centered, banner, stacked, minimal | split | Studio |
| `header2.announcement.enabled` | bool | | false | Studio |
| `header2.announcement.text` | string | 1–120 chars when enabled | "" | Studio |
| `header2.announcement.href` | url or null | `https://` or `/path` | null | Studio |

Header styles:

- **split:** mark and wordmark on the left, nav on the right, wrapping under 560px.
- **centered:** mark above a 36px wordmark, tagline below, nav centered under a top rule.
- **banner** (Studio): full-width `accent` band, 34px top padding, large wordmark, everything in `accent-ink`.
- **stacked** ("Masthead" in the UI, Studio): very large wordmark, no mark, nav between 2px `ink` rules with items spread across the width.
- **minimal:** small wordmark, no mark or tagline, nav collapses into a "Menu" button at every width.

Nav items come from the site menu (pages and categories, max 7 top-level), followed by the search pill. Announcement bar: sits above the header, `hl` background, `hl-ink` text, centered, 14px display font, with a trailing arrow when it has a link.

*As built (PP7.5, split only):*
- **Header:** the site's name links home, with the tagline below it and outside the link, so the link's name is the
  site's name alone. The menu items are body face 600 at 0.875em: Bricolage has no 600, and this way the frame adds no
  font file. Under a 560px container the menu takes its own line.
- **Link addresses:** a menu writes a link only to a site path (`/…`, never `//`) or an absolute `https:`, `http:` or
  `mailto:` address in printable ASCII with no user name. Any other item is dropped. A menu with no items left writes no
  `nav`.
- **Footer:** the site's name, the footer menu, and "Made with PantryPress" linking to `https://pantrypress.app/` while
  the site shows it. There is no copyright line, because page data has no year.
- **Text sizes:** tagline and footer words never drop below 13px.
- **Not yet:** the mark and logo are PP11.6's.

---

## 11. Post layout

| Option | Type | Values | Default | Level |
| --- | --- | --- | --- | --- |
| `layout` (v1) | enum | sidebar, single | sidebar | v1 |
| `post.sidebar` | enum | right, left, none | right | Studio |
| `post.hero` | enum | standard, fullbleed, overlay, split | standard | Studio |
| `post.measurePx` | int | 600–860, step 20 | 720 | Studio |

Hero styles:

- **standard:** the featured image sits in the text column under the post header.
- **fullbleed:** the featured image spans the page width under the site header, max 420px tall, cropped around the focal point (MED-003). The title stays in the column.
- **overlay:** full-width image, max 520px tall, with title and dek on a bottom gradient (`transparent → rgba(10,8,6,0.78)`), text white. The column header hides its title and dek. The renderer MUST check white text against the darkest part of the gradient over the image's focal area and fall back to `split` if it is under 4.5:1.
- **split:** two columns on `surface`: title and dek on the left, image on the right; stacks under 700px container width.

Sidebar: 280px column, right or left; drops below the article under 860px container width (left sidebar moves after the article). The sidebar holds a fixed widget set: about card, search, most popular, and the Pro ad slot.

Breakpoints are container queries on `.site` (`container-type: inline-size`), so the preview pane and real pages behave the same.

*As built (PP7.5):*
- **Where the sidebar goes:** the sidebar is the page's `<aside>`, beside `main` and never inside it. `data-layout` places
  it: right (also what no attribute means), left, or nowhere (`single`).
- **Width:** at a container of 860px or more it is beside the page; under 860px it comes after the page.
- **Empty sidebar:** with none there is no empty column.
- **No binding:** the sheet decides with `:has()`, so no binding is needed, and a browser without `:has()` puts it after
  the page.
- **Left in the DOM:** a left sidebar is still after `main`, so a keyboard reaches the page first.

*As built (PP7.6, standard hero only):*
- **Where the post sits:** one `<article>` at `--measure`, centred when nothing sits beside it.
- **Order inside it:** the breadcrumb, the post's header, then the featured image in the column, asked for first.
- **Running text:** paragraphs keep to 68ch and the excerpt to 60ch, however wide the column is set.
- **The other hero styles:** fullbleed, overlay and split span the page above the page-and-sidebar grid. CSS cannot lift
  the column's image there, so they need a place in the frame before `.pps-body` that the post fills by `data-hero` when
  it renders (PP11.9).

---

## 12. Recipe card

| Option | Type | Values | Default | Level |
| --- | --- | --- | --- | --- |
| `card.style` | enum | classic, magazine, index | classic | Studio |
| `card.steps` | enum | circle, numeral, plain | circle | Studio |
| `card.showChefNote` | bool | | true | Studio |
| `card.jumpLabel` | string | 2–24 chars | "Jump to recipe" | Studio |
| `Recipe.badges` | RecipeBadge[] | max 4, closed list | [] | Studio (per recipe) |
| `Recipe.chefNote` | string | 0–280 chars | null | Studio (per recipe) |

Card styles:

- **classic:** 2px `accent` border, radius `--r + 4px`, white `bg`.
- **magazine:** no border, soft shadow, header band in `accent` with `accent-ink` text, inverted buttons, times row on `surface`.
- **index:** 1px `line` border, radius 4px, ruled lines (`accent` at 16%, every 28px), a strip of "tape" in `hl` at 70% across the top center, red top rule under the header, Caveat title.

Step styles:

- **circle:** 26px `accent` circle with `accent-ink` number.
- **numeral:** 34px display-font numeral in `accent-text`, no fill.
- **plain:** "1." in `muted`, 15px.

Fixed parts of every card style, not configurable: title, summary, rating, print, rate, image, times row (prep, cook, additional, total, yield), servings ½×/1×/2×/3×, US/metric toggle, cook mode, ingredient groups, steps, equipment, notes, nutrition with disclaimer (RCP-006), course, cuisine, diet and keywords. JSON-LD output is the same for every style (RCP-008).

*As built (PP7.7), reconciling this section with the card the renderer ships:*

- **Order.** The card reads head (title, summary, byline, rating place, print), times row, ingredients beside the
  method, then a quieter foot of equipment, notes and nutrition, then the filing as one meta row, and the disclaimer
  last. The fixed-parts list above ends "nutrition with disclaimer, course, cuisine, diet and keywords"; the disclaimer
  is written last instead, after the filing, because it covers both the nutrition above it and the diet and allergen
  labels in that row (RND-004 asks for both, and the panel is shown only when a value was entered).
- **Allergens, not keywords.** Page data carries courses, cuisines, diets and **allergens** (`RecipeCard`), and no
  keywords field; RCP-008's JSON-LD does emit keywords. The card therefore files under Course, Cuisine, Diet and
  **Contains** - the word a label uses, because "Allergens" beside "Diet" can be read as what the recipe is free from.
  Whether keywords join page data and this row is PP7.10's or PP11.11's.
- **The byline.** The card shows "By {author}", which the fixed-parts list does not name: page data carries it
  (`RecipeCard.Author`, the post's byline) and a recipe read apart from its post should still say whose it is.
- **Ingredients** are plain dotted rules, not the mockup's accent tick-box: a box a reader cannot tick is a false
  affordance until something can tick it. PP7.8 did not build it - cook mode sets the recipe larger and holds the screen
  awake, and ticking a line off is a thing of its own, with its own state to keep - so the tick-box is still owed, and is
  PP11.11's with the rest of the card's look.
- **The photo** is a 200px square beside the recipe's words, 220px under them in a narrow container (the mockup's card
  head), never the full column: it is the post's own featured image (PP6.1b), already shown above the body.
- **Print** is the secondary button, so the page keeps one primary action ("Jump to recipe", PP7.6). Its page is PP7.9's,
  so the link leads nowhere until then, and it is written only when page data names a path on this site.
- Badges, the chef note, the jump label, the magazine and index styles and the other step styles are PP11.11's; the
  rating and the rate control are PP12's.

*As built (PP7.8), the controls:*

- **Where.** One band on `surface` between the times row and the recipe (the mockup's tools band), holding the size
  control, the units control and cook mode. The band, the times row and the recipe itself are the one part of a post
  that hydrates, because the yield in the times row changes with the size.
- **"Size", not "Servings".** The group's values are `½×` and `1×` as often as `12 servings`, and "Size" is what the
  editor's own control for the same thing is called. The mockup's label was "Servings".
- **Three unit systems, not two.** Page data carries as-written, US and metric, and the blogger's own measures are what
  a reader must be able to get back to (RCP-002), so the group is As written / US / Metric. The mockup showed US/Metric.
  Only the systems a card's variants really carry are offered, and neither group is offered when there is nothing to
  switch between.
- **Spoken words.** A size or unit whose visible words a screen reader reads wrongly ("½×" as "one half multiplication
  sign") carries the right words beside them, out of sight, never instead of them: an accessible name must still contain
  the words a reader sees (WCAG 2.2 AA 2.5.3).
- **Cook mode** sets the ingredients and steps larger, and holds the screen awake where the browser has a lock. "Screen
  stays on" is said only while a lock is really held, so a browser that has the API and refuses the lock never promises
  it. It is offered whatever the recipe has to switch, because it is about the screen.
- **Without JavaScript** the recipe is complete at the size page data names and the controls cannot answer, so a
  `<noscript>` beside them says so, whenever any control is shown - cook mode alone included, because it is a button a
  press cannot answer just as much. It carries text only: a browser with scripting on parses what is inside one as text,
  so an element there would be in the template and not in the DOM, and hydration would fail.
- **Weight.** The band is the card's lightest row, in the display face a size below the times row's values: the facts of
  the recipe are what the eye should land on, not the controls above them. Cook mode sits apart from the two groups, so
  three accent fills in a row never read as one set of choices.
- **A narrow container** breaks each group's shared boundary into separate pills, because a shared boundary cannot wrap:
  a cell left mid-air with square outer corners reads as a broken frame rather than one control.
- **An ask that names no variant** - a size page data carries in some unit systems and not others - is not taken, and
  nothing moves. Page data should never hold such a card (PP7.11 owes every pair), so this is a floor, not a feature;
  the alternative, withdrawing an option as the other control changes, would move the controls under the reader's hand.
- **Not built yet:** arrow-key movement within a group (every toggle is its own tab stop, which axe and WCAG allow but
  which is not how a segmented control usually moves), and any sign between a press and the island's code arriving - the
  press is replayed, so nothing is lost, but a reader on a slow link sees nothing for a moment.

*As built (PP7.9), the print page:*

- **The card alone**, at the address the card's print link writes, inside the frame's root with no header, no footer and
  no post. The size page data names is the size that prints: a reader's choice lives in a post's island, and a page may
  not render differently for a query string (ARCH-005). This closes the question PP7.8 left open.
- **The photo's switch** is the browser's own checkbox, read by the style sheet, so it works with JavaScript off and
  costs no script. It shows its effect on screen as well as on paper, so a reader sees what they will get, and it is
  offered only for a recipe that has a photo - a labelled control that can do nothing is the same false affordance the
  ingredient tick-box was refused for.
- **On paper** the card is one column, and the controls, cook mode (its larger type as well as its button), the jump
  button, the print link and the skip link are not printed - from any page, not only this one (`print.css`). Each line
  and each step is kept off two sheets, but never a whole list, which would push a long method to the next sheet and
  leave half of this one empty.
- **A printer drops fills**, so everything that says something through one is drawn again in ink: a step's number prints
  as `1.` in the page's own ink rather than white on the brand's circle, and the nutrients are set apart by a rule. No
  browser run can see this - print emulation still paints backgrounds - so the rules are what the tests hold.
- **The recipe's name is the page's one top-level heading** there, and its parts step up with it: on a post the post's
  own title holds that place, but here the card is the page.
- **The page says what it is for** in one line, because it holds no script and cannot open the browser's print dialog as
  the approved mockup's print view did. The foot carries the post's title and address - RND-008 says "the site URL", and
  the post's own address is the more useful thing to have in your hand - as a link back on screen, and as words without
  their scheme on paper.

Badge labels: Kitchen-tested, Freezer-friendly, One bowl, Kid favorite, Make-ahead, Gluten-free, Dairy-free, Vegan, Under 30 minutes, Budget. Rendered as uppercase pills in `hl` and `hl-ink`. Diet badges (Gluten-free, Dairy-free, Vegan) are blogger claims and also set `suitableForDiet` in JSON-LD only when the recipe's diet field agrees.

---

## 13. Sections and order

### 13.1 Modules after the recipe card

| Module | Label | Default visible | Rules |
| --- | --- | --- | --- |
| ad-after-card | After-card ad | yes | Renders only when ads are on and the plan allows ads |
| share | Share buttons | yes | Plain links, no third-party scripts |
| signup-end | End-of-post signup | yes | Double opt-in form (ENG-005) |
| reviews | Ratings & comments | yes | Can be moved, not hidden, when the post has a recipe (ratings feed AggregateRating) |
| author-box | About the author box | no | Uses the author's profile |

Default order: ad-after-card, share, signup-end, reviews, author-box. `order` must contain all five exactly once.

*As built (PP7.6):* the after-card ad's place is right after the post's first recipe card, and a post with no card has
none. Ratings and comments have one place after the body. Both are empty until PP15 and PP12. Share, end-of-post signup
and the author box are not yet placed (PP11.12, PP13.5).

### 13.2 Other section toggles

| Option | Default | Notes |
| --- | --- | --- |
| `sections.gallery` | true | Hides gallery blocks in the post body site-wide |
| `sections.inlineSignup` | true | Inline signup placed after the 4th block of the body |
| `sections.ads` | true | Master switch for all ad slots; ignored on Starter (no ads) |
| `sections.relatedRow` | true | "More from this category" row, 4 cards |

Ad placement rules (MON-002): in-content slot after the 2nd block, after-card slot, sidebar slot (Pro). No ad slot ever goes inside the recipe card, ingredients or steps, or directly above the jump button.

The same section types build the homepage (THM-002): featured recipe, latest posts, category rows, about strip and newsletter. Homepage section ordering uses the same order/hidden model.

---

### 13.3 Section library (homepage and site pages, PP-D18)

The homepage is an ordered list of these sections. Site pages can embed them as blocks. Sections have typed
options only and inherit all design settings; there are no per-section colors, fonts, or columns.

| Section | Options (type, limit) | Data source | Default on new homepage |
| --- | --- | --- | --- |
| featured-recipe | heading (≤60), recipe (picker), image side (left, right) | one published recipe post | 1st |
| latest-posts | heading (≤60), count (3–12, default 6), layout (grid, list), show excerpt (bool) | newest published posts, paginated on the homepage | 2nd |
| category-row | heading (≤60, defaults to category name), category (picker), count (3–8, default 4) | newest posts in the category | 3rd, for the top category |
| recipe-grid | heading (≤60), filter (category, tag, or badge), count (4–12, default 8), sort (newest, top rated) | published recipe posts matching the filter | — |
| about-strip | heading (≤60), text (≤300), photo (media), button label (≤24) to the About page | site settings and the About page | 4th |
| newsletter | uses the site's newsletter heading and button text; intro (≤140) | signup form slot (ENG-005) | 5th |
| start-here | heading (≤60), up to 6 links, each a post, page, or category with an optional label (≤40) | linked items | — |

Limits: at most 12 sections on the homepage and 8 section blocks per page. Each section has a visibility
switch. Data-backed sections are part of page data and rebuilt after a publish (SITE-011).

### 13.4 Page blocks and templates

Page-only blocks (site pages, not posts; POST-011):

| Block | Fields | Rules |
| --- | --- | --- |
| intro | image (media, focal point), heading (≤80), text (≤600, paragraphs and links), optional button (label ≤24, link) | Image left or right on wide screens, stacked on narrow |
| faq | up to 20 pairs: question (≤160), answer (≤1,000, paragraphs and links) | Rendered as native `details` elements; `FAQPage` JSON-LD off by default |
| social-links | none, reads site settings | Plain links, no third-party scripts |
| contact-form | intro (≤200) | At most one per page; ENG-007 delivery and spam controls |

Templates (SITE-012). Placeholders are marked `[[like this]]` and block publishing until replaced.

| Template | Blocks |
| --- | --- |
| About | intro (author photo, "Hi, I'm [[first name]]", [[two sentences about you and your kitchen]]), heading "Why I started this blog", paragraph placeholder, recipe-grid (top rated, 4), newsletter, social-links |
| Start here | paragraph ("New here? Start with these."), start-here (6 placeholder links), category-row for each of the top 3 categories, newsletter |
| Contact | intro ("Say hello"), contact-form, faq (3 starter questions about substitutions, sponsorships, and recipe use), social-links |

## 14. Personal touches

| Option | Type | Rules | Default |
| --- | --- | --- | --- |
| `personal.signOff.enabled` | bool | | false |
| `personal.signOff.text` | string | 1–40 chars | "Happy baking, {first name}" |
| `personal.newsletterHeading` | string | 1–80 chars | "Get new recipes in your inbox" |
| `personal.newsletterButton` | string | 1–24 chars | "Subscribe" |

Sign-off renders at the end of the post body, before the recipe card, in Caveat 600 at 30px, `accent-text`, rotated −2deg. Newsletter heading and button text apply to all three signup forms (inline, end-of-post, footer).

---

## 15. Plan gating

| Capability | Starter | Plus | Pro |
| --- | --- | --- | --- |
| Studio options | 2 presets (Market, Hearth), mode, logo, tagline, brand and highlight color | All presets and options except textures and the Banner and Masthead (`stacked`) headers (DECIDE) | All |
| Custom domain | No | Yes | Yes |
| Ads master switch | Hidden | AdSense slots | AdSense or allow-listed network, plus sidebar slot |
| "Made with PantryPress" badge | Required | Removable | Removable |

The Studio split between Plus and Pro is a proposal, recorded as open item D-17 in
`docs/architecture-decisions/pantrypress.md`.

---

## 16. Decision PP-D17: Studio customization (adopted 2026-10-22)

The Studio option set is adopted as typed settings, replacing THM-002's "light customization" wording with:

> THM-002 (revised): Customization through typed settings only: presets, brand color with enforced contrast, highlight color, background tone and texture, curated self-hosted fonts and scale, corner radius, button style, header style and announcement bar, hero style, sidebar position, text width, recipe card and step style, recipe badges, section toggles and order, and short personal text fields. No custom CSS, HTML, templates, scripts or font uploads.

Cost: 11 more SCRUB prompts (PP11 grew from 8 to 19), a larger accessibility test matrix, and a theme snapshot builder. Risk: more combinations to keep under the performance budget; mitigated by the snapshot tests in section 18.

---

## 17. Suggested SCRUB prompts

Each is one seam, plan first, verified before marking done.

1. **Settings schema.** `SiteThemeSettings` records, enums, defaults, validator, JSON column with `schemaVersion`, migration.
2. **Color engine.** Pure functions for section 5 in C# with unit tests (tones, derived tokens, rejection cases, report).
3. **Font registry.** Self-hosted WOFF2 package, registry table from 6.1, `@font-face` generation, preload rules.
4. **Snapshot builder.** Settings → `ThemeSnapshot` (tokens, attributes, fonts, text, sections, report), with hashing and the 20-snapshot history.
5. **SSR token injection.** Angular SSR writes tokens, the dark `<style>` block and attributes on `.site`; edge-cache purge on apply.
6. **Base theme CSS.** Token-driven component styles in `@pantrypress/ui/themes` for v1 themes and accent pairs.
7. **Header variants.** Five header styles and the announcement bar.
8. **Post layout.** Sidebar positions, measure and four hero styles with the overlay contrast fallback.
9. **Recipe card styles.** Three card styles, three step styles, badges, chef note, jump label.
10. **Shape and surface.** Radius, image radius, button styles, textures.
11. **Typography options.** Heading and body choice, base size, heading scale, drop cap.
12. **Sections.** Module order and visibility, toggles, ad placement rules.
13. **Personal touches.** Sign-off and newsletter copy.
14. **Presets.** Six presets from 7.3, apply and reset.
15. **Admin customizer.** Ten collapsible groups in this order: Starting look, Brand and logo, Color, Typography, Shape and surface, Header, Post layout, Recipe card, Sections and order, Personal touches. Live preview of the blogger's latest post, contrast badge, Apply, Discard, Revert to snapshot.
16. **Plan gating.** Entitlement checks per section 15 in API and admin.
17. **Test matrix.** Section 18 automated in CI.

---

## 18. Acceptance tests

| ID | Test |
| --- | --- |
| CUS-T01 | Every enum value of every option renders without layout overflow at container widths 360, 600, 900 and 1280px (Playwright screenshot plus `scrollWidth` check). |
| CUS-T02 | All six presets × 2 modes pass axe-core with zero serious or critical violations on a post page. |
| CUS-T03 | Color engine: for 500 random brand colors and every tone, either `status = rejected` or every derived pair meets its threshold (accent-text 4.5, accent-ink 4.5, hl-ink 4.5, dark accent 3.0). |
| CUS-T04 | Mid-grey brand `#888888` is rejected with the documented message and a suggested passing shade. |
| CUS-T05 | Text options reject markup and over-length input; output is HTML-encoded. |
| CUS-T06 | `sections.order` with a missing or duplicate module is rejected. |
| CUS-T07 | Overlay hero over a light focal area falls back to split. |
| CUS-T08 | Each preset's post page stays under the 100 KB first-party budget and loads at most 4 font files. |
| CUS-T09 | Recipe JSON-LD is byte-identical across all card and step styles for the same recipe. |
| CUS-T10 | No ad slot renders inside `.recipe` for any setting combination. |
| CUS-T11 | Downgrading Pro → Starter hides gated options at render time and restores them after re-upgrade with no data loss. |
| CUS-T12 | Apply creates a new snapshot, purges the site's edge cache, and Revert restores the prior snapshot exactly (same `settingsHash`). |
| CUS-T13 | Jump to recipe, print, scaling, units and cook mode are present for every setting combination. |
| CUS-T14 | Every section type and page block renders without overflow at the four widths, passes axe in every preset, and inherits design tokens (no literal colors in its CSS). |
| CUS-T15 | A page built from the About template cannot be published until every `[[placeholder]]` is replaced. |

---

## 19. Open decisions

- Which Studio options are Plus versus Pro (default in section 15).
- Final preset names and looks (THM-001).
- Whether `reviews` may be hidden on posts without a recipe card.
- Logo upload: allow SVG (needs a strict sanitizer) or raster only.
