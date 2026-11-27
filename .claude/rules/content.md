# Content: blocks, sanitization, publishing

Requirements POST-001 to POST-011, SITE-007, SITE-011, PP-D04, PP-D18.

## Block document

- Posts and site pages are versioned block documents with an allow-listed block and mark schema
  (editor: TipTap 3 through a thin Angular wrapper of our own, never `ngx-tiptap` or `StarterKit`; POST-001,
  decided at PP5.1).
- The document is `{ "version": 1, "doc": … }`: the editor's ProseMirror JSON in a versioned envelope (PP5.2).
  `BlockDocumentReader` (Posts' Business) is the authority, because the editor checks no attribute in stored JSON: it
  refuses, at each failure's JSON path, anything the editor cannot write - an unknown node, mark, attribute, or key; a
  block out of place; marks out of the order `link`, `bold`, `italic` or repeated; an empty `content` or `marks`; two
  neighbouring runs with the same marks. Key case, key order, white space, and a repeated key are the binder's (the last
  wins), so what is stored and hashed is always `BlockDocumentJson`'s canonical writing of what the reader returned, never
  the request's bytes; the writer refuses a document built in code that breaks the schema. The admin types
  (`core/posts/block-document.ts`) mirror the contracts, held together by `BlockDocumentExampleTests`.
- Headings are levels 2 and 3, with no marks. Callouts hold paragraphs and lists, quotes paragraphs only; a list item is a
  paragraph and at most one nested list, three deep; a paragraph has no line break. Limits: `BlockDocumentLimits`.
- Links are absolute `https:`, `http:`, or `mailto:`, printable ASCII, with none of `` " < > ` { } | ^ `` and no user name
  before the host. A video is a host (YouTube or Vimeo) and an id, never an address. A photo is a media id with this
  post's words for it. A recipe card is a recipe id. That a referenced recipe or photo is the site's own is checked where
  a save is made, never by the reader.
- Post blocks: paragraph (bold, italic, link), heading, image, gallery, list, quote, tip and note callouts,
  allow-listed video embed, recipe card (reference), divider.
- Site-page extras: section blocks from the section library and page blocks (intro, FAQ, social links,
  contact form). No recipe card on site pages.
- No page builder: no columns, free positioning, or per-block colors and fonts (PP-D18).
- New blocks use `add-editor-block` and need: schema, editor UI, sanitizer rules, page-data mapping, SSR
  component, import mapping, and publishing-API mapping.

## Categories and tags (PP5.5)

- One site-owned table holds both kinds (`PostTerms`, `Kind` Category or Tag): they differ only in which archive they
  file a post under, and neither nests. How a post is filed is `PostTermLinks`, keyed by site on both sides, written by
  the post's own save.
- A slug is settled when the word is made - from the name unless one is sent - and a rename never moves it. It is unique
  per site and kind, so a category and a tag may share one; a taken address is a 409, never a quietly different one.
- Every member reads the lists, because the editor offers them; only an Editor or Owner changes them. Removing a word
  takes it off the posts that carried it and says how many.
- A new blog is offered starter categories: the course, cuisine, and diet words of the recipe vocabulary (PP4.1), asked
  of Recipes rather than copied, plus Posts' own four seasons. Nothing is created by being offered.

## Posts (PP5.6)

- A post's address is the blogger's: one the caller **sent** is never moved (`post-slug-taken`), one **derived** from the
  title counts up to the first free address, and `ReservedPostSlugs` (code-only, versioned) keeps the words the public site
  answers on at the root, which PP8 extends with each route it adds.
- Deleting a draft is a soft delete (`DeletedAt`), because history is append-only: the row stays, `UX_Posts_Slug` is
  filtered on the posts that are not deleted so the address is released, and restoring one needs that address free again.
  Only a `Draft` is deleted; a post readers have seen is unpublished first.
- One lock, one token. Every save of a post takes its row lock and moves its row in the same transaction - its words, its
  byline, and the words it is filed under are all guarded by its one version - and writes its draft revision there too, so
  the working copy and its history are never half a save apart. A stale version is `post-changed`, never last-write-wins.
- Who reaches a post (SITE-010) is the facade's, never a controller's: an Owner or Editor any of the site's, an Author only
  a post they are the author of - and for them anyone else's is `post-not-found`, the same answer an id that never existed
  gets, because an Author sees only their own. (Recipes answers a 403 `recipe-not-yours` instead, because every member sees
  every recipe; one rule for both would be a decision of its own.)
- A reference a body holds is checked where the save is made: a recipe card names one of the site's own recipes, asked of
  Recipes through its contract, and a save that names anything else is refused at that card's own JSON path. A photo's id
  waits for the media library (PP6.1), which is the first prompt with a row to check it against.
- History (PP5.12) is reached as the post is: the history, compare, and restore routes decide SITE-010 in the facade, and
  an Author's answer for anyone else's post is `post-not-found`. A restore is a save: never into the trash
  (`post-deleted`), its recipe cards re-checked as the site's own, its address, byline, and filing left as they stand,
  and its answer the post itself (`current`) with `kept`, the revision holding the words it replaced.
- A save the database refuses is explained or it is a bug: a taken address, or a word the save named that the blog no
  longer has, or - only for a post that is there, and only when its version really moved - `post-changed`. Anything else
  lets the database's failure out, so nobody is told to reload a save no reload can fix.

## Sanitization

- All HTML from the editor, imports, and the publishing API passes the allow-list sanitizer when page data
  is built (RND-002). No inline handlers, `javascript:` URLs, iframes outside allow-listed video hosts, or
  raw HTML blocks.
- Affiliate links get `rel="sponsored nofollow"` automatically (MON-003).

## Publishing

- Publishing creates an immutable published revision: blocks, referenced recipe revisions, media refs, SEO
  fields, taxonomy (PP-D04). Drafts never reach page data.
- Autosave, revisions with compare and restore, schedule in the site time zone, unpublish, republish.
- Slug changes create 301s automatically (POST-007).
- The readiness check lists blocking and warning items in plain language (POST-006), including template
  placeholders (`[[like this]]`) that block publishing.
