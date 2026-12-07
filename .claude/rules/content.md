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
  filtered on the posts that are not deleted so the address is released, and restoring one needs an address free again.
  Only a `Draft` or an `Unpublished` post is deleted; a post readers see, or are about to, is unpublished first (PP5.14).
- A put-back settles **one** address (PP5.21), the way a save settles one: its own when that is still free and still an
  address a post may hold - a redirect leading from it is no obstacle, as none is to a save keeping the address its post
  already has - the one the caller sent, never moved for them and checked against posts alone (`post-slug-taken` when
  another post has it), or, when the caller asks for a new one, the first free address **counting up** from its own, and
  that counting passes over the site's own words, the addresses its posts hold, and the ones its redirects lead from. A
  put-back that asks for nothing is the answer it always was. Landing somewhere new writes the draft revision that
  address change owes, so history never claims an address the post no longer has; it writes no redirect, because the
  address a 301 is owed from is the one readers were last shown, which the next publish compares. A put-back of a post
  that is **not** in the trash changes nothing, whatever it asks for: moving a live post's address is the editor's.
- One lock, one token. Every save of a post takes its row lock and moves its row in the same transaction - its words, its
  byline, its images, and the words it is filed under are all guarded by its one version - and writes its draft revision
  there too, so the working copy and its history are never half a save apart. A stale version is `post-changed`, never last-write-wins.
- Who reaches a post (SITE-010) is the facade's, never a controller's: an Owner or Editor any of the site's, an Author only
  a post they are the author of - and for them anyone else's is `post-not-found`, the same answer an id that never existed
  gets, because an Author sees only their own. (Recipes answers a 403 `recipe-not-yours` instead, because every member sees
  every recipe; one rule for both would be a decision of its own.)
- Who a post may be by (PP5.19): `GET …/post-authors` gives an Owner or Editor the site's active members, and an Author
  themself alone, each as an id and a name; the members list stays the Owner's. A post answers `authorName`, its author's
  name **now**, by its own `authorId` - someone suspended or gone included - built in `PostDetailReader` alone, after reach
  is decided. A byline only ever moves to an active member, which is what keeps a save from naming a stranger. No name is
  in a revision, and the Worker reads none.
- A reference a body holds is checked where the save is made: a recipe card names one of the site's own recipes, asked of
  Recipes through its contract, and a save that names anything else is refused at that card's own JSON path.
- The photos a body names (PP6.1a) are the site's own and `Ready`, asked of Media (`IMediaReferences`) through `PostPhotos`
  alone; unknown, another site's, not ready, and refused are one sentence at the photo's own path. A save and a restore
  judge only a photo the working copy does not already name, so one refused later never stops an autosave; a stale save is
  `post-changed` before its photos are judged. Anything that would show a post judges every photo it names
  (`photo-unavailable`). A save, a create, and a restore lock the photos they name anew, after the post's lock, to their
  commit (`IMediaReferences.LockUsableAsync`, PP6.7), so a photo's delete never comes between a save's check and its commit;
  nothing else locks a photo row, and a publish shows only what its working copy - already indexed - names.
- Where a post names photos is the uses index (`PostPhotoUses`, PP6.7), staged in the commit that changes it under the post's
  lock: the working copy's places (featured, pinnable, body) by a create, a save, and a restore, and `published` - what the
  latest published revision shows - by a publish, and removed by an unpublish. The trash keeps its rows.
- A post's featured and pinnable images (PP6.1b, POST-004) are each a photo id and the post's words for it (`{ mediaId,
  alt }`, the alt held to a body photo's rules), on the row (`FeaturedImageId`/`Alt`, `PinnableImageId`/`Alt`, together or
  neither, no foreign key). A save sends them back as read, since one left out is cleared. They are checked with the body's
  photos, fields first: a photo the post already names anywhere - body or either image - is passed over by a save, and a
  refused one it adds is told at `featuredImage.mediaId` or `pinnableImage.mediaId`. Like the byline and the filing they are
  not a draft revision's words: a save of an image alone moves the version and keeps no revision, and a restore leaves them
  as they stand.
- History (PP5.12) is reached as the post is: the history, compare, and restore routes decide SITE-010 in the facade, and
  an Author's answer for anyone else's post is `post-not-found`. A restore is a save: never into the trash
  (`post-deleted`), its recipe cards and the photos it adds re-checked as a save checks them, its address, byline, images,
  and filing left as they stand, and its answer the post itself (`current`) with `kept`, the revision holding the words it
  replaced.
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
- Publish and unpublish (PP5.14) are `IPostPublishingFacade` behind `POST …/posts/{postId}/publish` and `/unpublish`,
  `{ version }`, `[Idempotent]`, reached as the post is (SITE-010; an Author publishes their own). A publish refuses, in
  order, `post-not-found`, `post-deleted`, `email-not-verified` (the caller's own address, ACCT-001), `post-not-ready`
  (anything blocking), `post-changed`; then Recipes freezes each card's recipe as a published revision as it stands
  (`PublishForPostAsync`, its own unit of work, locks in id order), and under the post's lock the check runs again over
  exactly what was frozen and the published revision, the status, and `posts.published` commit together. A publish that
  would change nothing changes nothing, whatever version it sent.
- **Live only when built.** A first publish, or one after a take-down, makes the post `Publishing`; only the page build's
  confirmation makes it `Published` (PP7.12). A live post being updated stays `Published`. `FirstPublishedAt` is set at
  the first publish and kept. Unpublish makes it `Unpublished` and stages `posts.unpublished`. A post `Unpublished` may be
  deleted; one `Publishing` or `Published` may not. Both messages live in Posts' `Contracts/`, for PP7.11's handler.
- **Scheduling (PP5.16)** is `IPostScheduleFacade` behind `POST …/posts/{postId}/schedule` (`{ version, date, time }`) and
  `/unschedule` (`{ version }`), `[Idempotent]`, the `posts-publish` allowance, reached as the post is. The local date and
  time are read in the **site's** zone (`ISiteTimeZone`), never the browser's; a skipped time moves forward by the gap and
  a repeated one is its first occurrence (PP0.5). Only a `Draft` or `Unpublished` post (or one already `Scheduled`) is set
  for later; a live one is `post-already-live`. Refusals in order: `post-not-found`, `post-deleted`, `review-required`
  (PP5.17), `email-not-verified`, `post-already-live`, `post-not-ready`, a field error for a time come or more than two
  years ahead, `post-changed`. The
  same time again, or a cancel of a post set for no time, is `changed: false` whatever version it sent. Cancelling puts the
  post back to `Draft`, or `Unpublished` if it was published before.
- **The outbox is the schedule.** A schedule stages `posts.schedule-due { postId, scheduledAt, accountId }` held until its
  instant (`IOutbox.Enqueue(…, availableAt)`); nothing ever scans posts for due work. The Worker's handler publishes through
  `PostPublisher`, the same steps a publish now takes, with no version check (the post as it then stands). It acts only
  while the post is set for exactly that time - a cancel, a move, a publish now, or a second delivery does nothing. The
  scheduler's standing is asked again as it then is (PP5.17): no longer an active member (a deleted site has none), an
  Author no longer the post's author, an Author on a blog that now asks for review, unconfirmed, or a post something now
  blocks, and the schedule is missed - nothing is published, nothing is retried, and the post stays `Scheduled` for its
  passed time; never turned into a submission. A database failure is retried by the outbox and poisoned at its last
  attempt.
- **Review (POST-010; PP5.17).** An Owner may ask that Authors' posts be reviewed (`Sites.ReviewRequired`, `PUT
  …/review-policy`, `SiteOwner`, audited `site.review-policy-changed`; Posts reads it through `ISiteReviewPolicy`). While it
  is on, an Author's publish and schedule are 403 `review-required`, right after `post-not-found` and `post-deleted`;
  cancelling stays theirs. Where a post stands with its reviewers is `Posts.ReviewState` (`none`, `submitted`, `returned`),
  a column of its own, never a status, with `ReviewNote` (returned only, as written, up to 1,000) and `ReviewChangedAt`.
  `IPostReviewFacade` behind `POST …/posts/{postId}/submit` (`SiteAuthor`), `/approve`, and `/return` (`SiteEditor`), all
  `[Idempotent]` on the `posts-publish` allowance, reached as the post is. Anyone who reaches a post may submit it, policy
  or none; refusals in order `post-not-found`, `post-deleted`, `post-scheduled`, `email-not-verified`, `post-not-ready`,
  `post-changed`; already submitted is `changed: false` right after the trash check, whatever was edited since. Approve is
  a publish now through `PostPublisher` on the approver's address; `post-not-submitted` when nothing waits. Return takes
  `{ version, note }`. A post being reviewed is still edited; the version decides what is approved. Any publish, a
  schedule, and deleting clear the review; unpublishing does not. A publish of an update showing readers nothing new that
  answers a review is `changed: true` with no revision and no build message. The policy is read before the post's lock
  (only for an Author): a policy turned on in that moment lets one publish through, and a due schedule asks again. No
  email is sent; the queue is the list's `review=submitted`.
- A published revision's snapshot is format 3 (PP6.1b): the words exactly as format 1 writes them, then the filing (id,
  name, and slug as at the publish), the pinned recipe revisions in card order, the body's photo ids, then the featured and
  pinnable images (`{ mediaId, alt }` or null). Format 2 (PP5.14) is format 3 without the images: never written again, read
  for ever as a publish with neither, and a post published in it and published again unchanged is a repeat (compared in
  today's format). Draft revisions stay format 1, so saves and draft history hash words alone; `PostSnapshotJson.Read`
  answers the words of any, so history, compare, and restore read them all. A card naming an archived recipe blocks the
  publish (`recipe-archived`, RCP-009).
- Autosave, revisions with compare and restore, schedule in the site time zone, unpublish, republish.
- Slug changes create 301s automatically (POST-007, PP5.15). A publish that writes a new published revision compares it
  with the latest `Published` revision (never the working copy): moving from that address stages a `PostRedirect` (table
  `Redirects`) from it to the **post id**, so no redirect leads to another; taking back an address removes the post's own
  redirect from it. Rows are written only under their post's lock, with the revision, or not at all. A live post at an
  address always comes before a redirect from it (PP8.9 serves by that). A derived address passes over one a redirect
  leads from; one the blogger sends is accepted. Deleting a post makes none.
- "Updated on" (`Posts.UpdatedOn`, `dateModified`) moves only at a material republish (`PostPublishing.IsMaterial`): the
  title, excerpt, body, or a pinned recipe revision changed. Slug, SEO title, meta description, canonical URL, filing, and
  the featured and pinnable images (PP6.1b) alone do not; a first publish never does. It lives on the row, never in the hashed snapshot.
- The readiness check lists blocking and warning items in plain language (POST-006), including template
  placeholders (`[[like this]]`) that block publishing. It is `PostReadinessCheck` (Posts' Business, pure) behind
  `GET …/posts/{postId}/readiness` (PP5.13), reached as the post is (SITE-010), and it saves nothing. Blocking: the
  caller's own unconfirmed address (`IAccountPublishingEligibility`, ACCT-001), a slug `ReservedPostSlugs` has since
  taken, a placeholder in a field, an image's words, or the body, a card's recipe that is archived, a photo the site may
  not use, the two images included. Warnings: no meta description, no byline, a photo with no words (MED-003; empty is
  right for decoration; the featured image's too, never the pinnable one's), a card's recipe with an empty group, what its
  search result lacks that the recipe itself supplies (`IRecipeReadiness`, the preview's own list), and no featured image
  (`featured-image-missing`, PP6.1b, once at `featuredImage`; with a card it says the recipe takes its image from it).
  Each item has a stable code, a server-written message, and a path as a save's field errors name places. The order is
  fixed: blocking first, then the codes' order, then the order a reader meets them - the fields, the images under the
  summary, then the body. PP5.14's publish decides with the same pure check and
  `IsReady` under the post's lock, judging the recipe revisions it freezes, never `IRecipeReadiness` (its own unit of work),
  and the photos as Media answers for them then.
