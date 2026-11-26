# Food photographs: provenance

These are image files only. Nothing in PantryPress reads the CreatorPantry repository at build time or at runtime, so
there is no dependency on it (CLAUDE.md, ADR 0007).

- **Owner and permission.** The photographs belong to the owner of both PantryPress and CreatorPantry, who allows their
  reuse here (landing-page prompts, decision 13).
- **Source.** The camera originals of photos 3, 4, 10, and 12 in the CreatorPantry repository at commit `bdcb6f1`
  (2026-10-09), path `src/web/public/images/food/photo-<n>.jpg`. The numbers are CreatorPantry's, kept so the two sets
  can be matched.
- **Content.** Food only: no photo shows a person or a real blog.
- **Renditions.** Each is cropped to a 2:3 portrait and built at 640, 1080, and 1600 px wide in AVIF (quality 50) and
  WebP (quality 72), plus a 640 px JPEG (quality 72) for browsers that take neither. All metadata, location included, is
  stripped. 1600 px is there because the account screens show a photo up to about half a wide window.
- **Where they are shown.** The account screens' photo pane (`features/auth/auth-photos.ts`): sign in (12), create an
  account (3), password help (10), and email confirmation (4).

PPL.7 later adds the landing page's set and the `make:images` script that rebuilds every rendition from the originals.
