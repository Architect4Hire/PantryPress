# PantryPress: Front End Specification

The detailed contract behind `.claude/rules/frontend.md`, which keeps only the always-binding invariants. A reference to
`frontend.md` by section, rule number, or prompt means the matching text here. A change to this behavior updates this file in
the same commit, and the rule file only when an invariant itself changes.

Workspace `web/`: `pantrypress-ui` (library), `pantrypress-admin` (the platform home on `pantrypress.app`),
`pantrypress-site` (SSR).

## The platform home (PP-D19, ADR 0019)

- `pantrypress-admin` builds every page on the apex. Its public routes - `/`, `/pricing`, and the legal pages - are
  prerendered at build into static HTML that reads complete without JavaScript; `/sign-in`, `/sign-up`,
  `/verify-email`, `/forgot-password`, `/reset-password`, and everything under `/dashboard` are client-rendered. Only
  the build prerenders: no Node server runs for the apex. Every link an email carries opens one of these (the
  account-security page at `/dashboard/account/security`, an invitation at `/dashboard/join`; PP2.14).
- The public paths are one list, `PUBLIC_PATHS` in `app/public-paths.ts` (PPL.2): `app.routes.server.ts` prerenders
  exactly those and renders every other route in the browser (`outputMode: "static"`, so the build emits
  `browser/<path>/index.html` per public path and `index.csr.html` for the rest, and no server). The gateway's list is
  tested against that file read as text (PPL.3), so it stays one literal array.
- A prerendered route reads no session, account, site, or price. Pricing, and anything else the server publishes, is
  fetched in the browser after the first paint and renders nothing when it cannot be read. On the server - only ever
  the build's prerender - `provideApi()` refuses every request (`refuse-on-server.ts`).
- Each page owns its one `<main>` and its one `h1`. The app shell (`app.html`) is the router outlet, the one toast
  region, and a progress bar while the router waits, drawn only after the first render in the browser so a prerendered
  page hydrates as it was rendered. Under `/dashboard` the dashboard's shell owns the `<main>` and each screen brings
  its one `h1`; after each move inside the dashboard, focus goes to that heading (PP3.9).
- No document may carry inline script: the gateway serves them under `script-src 'self'` and refuses to start on a
  build that has any (PPL.3). So the admin build turns off critical-CSS inlining (`optimization.styles.inlineCritical:
false`), and hydration runs without event replay or incremental hydration (on by default since Angular 22, and it
  brings event replay with it: `withNoIncrementalHydration()`). JSON data blocks (hydration state, JSON-LD) are not script.
  `npm run build` checks the admin build for it (`check:admin-build`). Without event replay a click before hydration
  is lost, so a control on a prerendered page works as a plain link or form first.
- The landing page lives in `features/landing/` and follows the "public page" shape in
  `src/web/PANTRYPRESS-DESIGN-SYSTEM.md` (PPL.6). Its build is `docs/prompts/pantrypress-landing-page-scrub-prompts.md`
  (PPL.*), whose honesty rules bind every claim it makes: a capability is shown as available only when it ships, and
  as "Coming soon" with its prompt named until then.
- The dashboard's routes live under `/dashboard`, joining a site from an invitation's link included
  (`/dashboard/join#token=…`; PP2.14); a new top-level path on the apex is a public page, and is added to
  `PUBLIC_PATHS`, the closed list the prerender configuration and the gateway's document serving read (a spec fails on a
  top-level route that is neither listed nor browser-only). Only the landing page's addresses, `/` and `/pricing`, are
  also in `SIGNED_IN_REDIRECT_PATHS`, the list the gateway's signed-in redirect is tested against: a signed-in owner
  can still read the legal pages (PPL.2).
- A link to a path the gateway decides for a signed-in visitor (`/`, `/pricing`) is a plain `href`, a document load,
  never a `routerLink`: drawn in the browser, the landing page would reach a signed-in visitor without the gateway's
  redirect (PPL-001).
- The session (PP3.8): `SessionClient` and `AccountClient` in `core/session/`. `signedInGuard` on `/dashboard` asks the
  gateway (`GET /session`) each time the dashboard is entered, and every refusal goes to `/sign-in` with a `next`
  under `/dashboard` and a reason - never to `/` or `/pricing`, which would loop with the gateway's 302. Every address
  under `/dashboard` matches a dashboard route (an unknown one as its not-found child), so the guard runs for all of
  them. A screen that meets `second-factor-required` offers to finish or drop the half-finished sign-in. A `next` never
  carries a fragment (`signInFor`): a fragment holds an emailed link's secret, and in a query string a reload would send
  it to the gateway (PP3.9).
- Sites in the dashboard (PP3.9): a site's screens are under `/dashboard/sites/{siteSlug}/…`, as the API's are, so a slug
  never sits beside a word of the dashboard's own (`join`, `account`). The site comes from that route alone - the site
  switcher is links to other sites' addresses, never a stored choice - and the API decides whether the caller may have
  it (`site-not-found` is one answer for no such site and no membership). The shell's navigation lists only screens that
  exist (`site-sections.ts`) and hides nothing by role.
- An invitation's link (PP3.9): `keepInvitationLink`, on the parent of the dashboard's route so it runs before
  `signedInGuard`, keeps the token from `/dashboard/join#token=…` in `PendingInvitation` (this browser's local storage)
  with an `Idempotency-Key` - kept for retries, renewed after a refusal the person can fix, because the API replays a
  stored 403 for a day - so it comes through signing in, and signing up and confirming in another
  tab, without ever entering an address. `/dashboard/join` takes it out of the address bar and accepts it as the page
  opens; the link is forgotten once accepted, refused for good, replaced, or on signing out from the account menu.
- Autosave (PP4.13, PNFR-007): the recipe editor has no Save button. `RecipeAutosave` saves 1.5 seconds after a pause,
  one save at a time, and `pp-save-status` in the page header says where saving stands - aloud only on trouble and on
  recovery. Every edit is kept at once in `RecipeDrafts` (local storage, filed by account, site slug, and recipe or `new`)
  until the server has it, and signing out from the account menu forgets every draft. A save sent and never answered is
  sent again exactly - key, version, and body - before anything newer, because it may have landed; every other answer
  ends that key. A recipe changed elsewhere (`recipe-changed`) is never overwritten unasked: the person keeps their
  edited fields over the newer copy or takes the newer copy. A new recipe is made by its first save with a title, under a
  key kept in its draft, and its address then changes with `SAME_SCREEN_STATE`, which the shell reads as a move that
  keeps focus where it is. A recipe that cannot be changed (read-only, archived, gone) makes its text boxes `readonly`,
  never `disabled`, so the words can still be read and copied; only the chips, which have no read-only state, are
  disabled. Every way of setting typed words aside - the newer copy, a blank recipe, showing the recipe as it is - offers
  Undo in its toast. The post editor and the design studio (PP5, PP10) are meant to reuse this shape.
- Lists in an autosaved editor (PP4.14: a recipe's ingredient and step groups, `RecipePartsCard`). Every part carries a
  key of the screen's own beside the server's id (null until a save answers). A save keeps which key went in which slot
  (`OutstandingSave.keys`, in the draft too), so the answer - whose parts come back in the order sent (PP4.11) - gives
  each new part its id, and a field error at `ingredientGroups[0].lines[2]` is shown on that part wherever it has moved.
  Ids come only from the autosave, by key, so a form that has not caught up can neither drop one nor bring one back. A
  blank part stays on the screen and in the draft, never sent; a save that left out a part that had an id removed its
  row, so the part loses that id and is saved as new when typed in again. A draft naming a row the recipe no longer has,
  and "Keep my changes" over a newer copy that removed a part, likewise save that part as new rather than be refused. Reordering is never drag-only: Move up, Move down, and Remove buttons on every row, and Alt+Up and Alt+Down in a
  row's box; moving past a group's end goes into the next group. Focus stays with what moved - put back in the same task,
  so a second quick Alt+Up still reaches the box - and the announcer says where it went. Removing anything with words in
  it offers Undo (one Undo toast per list at a time), and an undone part comes back as new. A pasted list
  (RCP-003) is read by the paste route, reviewed with what was read shown in the blogger's own words, and only what is
  ticked is added, with Undo; nothing is saved until autosave sends it and the server reads every line again. A line the
  server could not read is flagged under its box (`PpFieldMessage`, warning) for as long as its words are the ones read.
- Equipment, notes, and nutrition (PP4.13a, RCP-001, RCP-006). The editor holds every part of a recipe, so a save sends
  the whole recipe as the person sees it; nothing is echoed back unseen. Equipment is one box, a piece on each line;
  notes are a box each (`RecipeNotes`), since a note may run to several lines, with the same Move up, Move down, Remove,
  Alt+Up and Alt+Down, and Undo as a list's rows. A note's Undo belongs to its recipe and is taken down on leaving it.
  Notes have no server id, so a note's error (`notes[2]`) is placed on the box it names among those with words in, and
  an equipment error on the box, quoting its line. Both are placed by the form as it is now, so for one autosave an
  edit above a refused note can show its error one box off. Every text is sent as typed; an empty line or note box
  (white space or format characters only, as `RecipeText` counts them) is none. Nutrition per serving sits behind a
  disclosure, opened on a recipe that has it or by an error inside, and closed only by the person. The screen reads each
  amount's form alone (a plain number), refuses one whose digits a JavaScript number cannot keep rather than send it
  rounded, and leaves range and decimal places to the server, so nothing is rounded, derived, or totalled here. Every box
  empty is no nutrition. Each of the three is one group for "Keep my changes", and a draft kept before PP4.13a reads back
  with the recipe's own.
- The recipe preview (PP4.15, `RecipePreviewCard`): the last card on the editor, the recipe as last saved as its card
  would read. It asks `RecipesClient.preview` once per saved version, after a short pause, and drops an answer to an older
  question; "Updating…" shows only while a save is pending or a question is waiting or asked, never for a version that
  differs for good (a failed ask, a newer save from elsewhere). Every fixed size and unit system comes in one answer, so
  switching is instant and announced; a number of servings is asked for, offered only when the server says the recipe
  offers servings, and going back to a fixed size asks nothing. Everything shown is the server's: the lines, why one is
  kept as written (tied to it by `aria-describedby`), and each search issue with its severity and who supplies it, worded
  in `recipe-preview-words.ts` without "JSON-LD". The post's author and date are one sentence, its photo is asked for on
  its own, and an issue nothing here can close (`video-not-described`) is said once as a fact, never listed as a task. A
  failed update keeps the last preview under a warning with Try again; servings that could not be shown say so alone.
- The block editor (PP5.7 to PP5.10, POST-001, POST-002; `features/posts/editor/`): `ppa-block-editor` is a post's body
  as one named multi-line text box (`role="textbox"`, always a tab stop, `aria-readonly` when it cannot be changed) under
  a formatting toolbar (`pp-toolbar`: Text, Heading, Subheading, Bold, Italic, Link, Bulleted list, Numbered list, Quote,
  Undo, Redo) and an Insert menu (Photo, Gallery, Video, Recipe card, Tip box, Note box, Divider). It loads TipTap from
  `block-editor-engine.ts` when it opens - TipTap and ProseMirror are one lazy chunk, and the ESLint boundary keeps
  `@tiptap/*` in the engine and schema files alone, and out of the site app and the library - and says "Opening the
  editor…" until it has, or that it could not, with Try again. It injects no CSS and sets no inline style. The schema
  (`post-schema.ts`) is the PP5.2 set and nothing more: our own `link` mark holding only `href`, headings 2 and 3 with no
  marks, `orderedList` with `start` only, a list item of a paragraph and one list, a quote of paragraphs, our own callout,
  photo, gallery, video, and recipe card. A document loads only if the editor raises no content error and gives it back
  exactly as given (`sameJson`); otherwise it shows what it can read, read-only, under a notice, and reports no change. A
  link is set only from what `readLink` gives (`https://` added, the scheme lower-cased, the host in ASCII, everything RFC
  3986 escapes percent-encoded; other schemes and a user name refused in plain words); a pasted link it would refuse keeps
  its words and loses its link. A video is a host and an id read by `readVideo` from a YouTube or Vimeo address or an
  allow-listed embed; any other iframe is dropped. Keys: Alt+F10 to the toolbar and Escape back; Mod+B, I, K; Mod+Shift+8,
  7, B; Mod+Alt+0, 2, 3; Mod+Z, Mod+Shift+Z, Mod+Y; Markdown `## `, `### `, `- `, `1. `, `> `, `---`, `**…**`, `*…*`.
  Tab nests a list item, never past three deep. A press on a toolbar button keeps focus and the selection in the text; a
  command puts focus back there. A new block goes after the top-level block the cursor is in (or in place of an empty
  paragraph), never inside a list or callout, and is selected; a photo, gallery, video, or recipe card is changed in its
  dialog from the button that appears when it is selected, from Enter, or from a double click, and every dialog opens from
  the text box so closing it puts focus back on the words. A gallery's photos are ordered with Move up and Move down.
  Photos come from `MEDIA_LIBRARY`, a stand-in until PP6 that has no photos in the app (the dialog says so) and sample
  ones in the development sandbox. A recipe card names its recipe (RCP-009), picked from the site's recipes or made new
  from a title, at most ten a post; its title is read once per recipe for the editor alone. `/editor-sandbox` (development
  builds only) shows the editor on its own.
- Your name (PP5.19b, POST-004, PNFR-007): the account's own screens are under `/dashboard/account`, beside no site, since
  one name serves every blog the person writes for; the security page account emails link to
  (`/dashboard/account/security`) is still unbuilt and meets the dashboard's not-found screen. `/dashboard/account` is one
  box and one **Save**, reached from the account menu in both of its layouts (`Your name`, marked as where the reader is in
  weight, a bar, and the tint, as the panel's own items are; in the narrow screen's drawer the shell closes the drawer on
  the press, as it does for the navigation). The header says where the name shows - every post they wrote, on every blog,
  the published ones included - before anything is saved, and nothing ever offers an email address as a name: the box
  starts empty, with no placeholder and nothing drawn from the session. It says `(optional)`, because having no name is a
  choice, and takes at most the 100 characters the API keeps, so a long paste is stopped at the box rather than refused.
  The name is sent exactly as typed, since the API keeps it that way (PP5.19a), and an empty box is `null`, which goes
  back to having no name; white space alone is sent as it stands and meets the API's own words under the box.
  - Saving is a press, not an autosave, which would rename the person mid-word on every post they have written (PP5.19a's
    hand-off). So a change the server does not have is kept on the screen, **Undo changes** beside Save puts the saved
    name back, leaving asks in an alert dialog whose default is to stay - and that question names the name the posts
    would keep - and closing the tab asks the browser. There is no local draft, so a reload drops an unsaved name, as the
    sign-up and reset forms do. What a press came to is said beside the box and is taken down as soon as the box changes,
    so "Your name is saved." never sits over a name that is not.
  - Words typed while a save was on its way are the person's own: the box is put right only when it still holds what was
    sent. `changed-elsewhere` means nothing was written, so the same name is sent once more rather than shown as a
    failure; a save that would change nothing sends nothing and says so, about the screen's own state and never about
    what the account holds now. No session (401) and an account closed as the request ran (`account-not-found`) both go
    to `/sign-in` with `next=/dashboard/account`, never held up by the leave question, because neither can save a name;
    any other failure is said in the API's words with the typed name kept, and a read that failed offers Try again.
- The post editor (PP5.11, POST-003, POST-004, PNFR-007): the posts list is `/dashboard/sites/{siteSlug}/posts` (a page at
  a time, New post the one primary action) and a post is `…/posts/{id}`, or `…/posts/new` until its first save. The title
  and the block editor are the page; a sidebar holds the address (made from the title unless one is typed, shown as the
  reader's address once there is one), the excerpt, who the post is by, categories and tags as chips (an Editor or
  Owner adds a word by name), and what search engines show (title and description with their character counts against
  what results show, and the original address behind "First published somewhere else?", opened by a value or an error and
  closed only by the person). The featured and Pinterest images (PP6.1b, PP6.9) sit under the excerpt, each a form control
  (`PostImagePick`) that chooses a photo in the photo dialog and holds the post's own words for it; every save sends both
  back, a draft kept on the device keeps them, and the publish panel's "Show me" finds each by `data-field`. A post and a list row read
  `authorName` (PP5.19), which is never sent back. `PostAutosave` is the recipe editor's
  shape - 1.5 seconds after a pause, one save at a time, every edit kept at once in `PostDrafts` (local storage, filed by
  account, site slug, and post or `new`, forgotten on signing out), an unanswered save sent again exactly before anything
  newer, `post-changed` never overwritten unasked (Keep my changes, or Use the newer copy with Undo), a post in the trash
  read-only until Put it back - at a nearby address once its own has been found taken (PP5.21, PP5.22). Leaving with a
  change the server does not have yet waits up to three seconds for the save
  on its way, then asks in an alert dialog whose default is to stay (`unsavedPostGuard`); closing the tab asks the browser
  to. Either way the change stays on this device.
- Who a post is by (PP5.20, POST-004, POST-006): the sidebar's **Who it's by**. An Owner or Editor chooses from a list
  (`GET …/post-authors`, every page, `bylinePicker`): "No one yet" only while the post has none, so choosing is never a
  step back; themself first, as themself ("Robin Baker (you)", or "You" while their own name is not known); then the
  blog's other people by name, with "Someone with no name yet" after them, never an address; and last, when the post is
  already by somebody the blog no longer offers, that person, by the post's own `authorName`, kept selected so no save
  hands their post away. The box's own hint carries what has to be read with it: where the name shows (once the post is
  published), that an author can only open a post they are named on, so moving a byline moves who can open the post
  (SITE-010), and - only when the list was read, since a list that failed knows nothing about anybody - that this post
  is by somebody who does not write here now. The byline is a form field like any other, so a choice autosaves, a
  refusal shows beside the box, and the trash makes it read-only. No picker before the post exists - a new
  post is its maker's (PP5.6) and sends no `authorId`, their own included, which is what an Author's new post needs -
  and the writer the first save settled on fills the box the moment the post has one. An Author reads a sentence
  instead ("Written by Sam Crumb.", "No one is named as its writer yet."), since their posts are their own. A name is
  its writer's account's, so the way to change your own is a link to Your name (`/dashboard/account`, the one
  `ACCOUNT_PATH`), offered beside the picker and, in the sentence, only when the name in it is the reader's own;
  nothing here edits anyone else's name.
  - The readiness item "Choose who this post is by" (`author-missing`) is the panel's own place `Who it's by`, and
    **Show me** closes the drawer and focuses the box. For an Author it is still listed - it is why their post's search
    result is thin - but it says who chooses instead (`whoFixes`, the editor's one sentence) and offers no way on, since
    they have no box for it.
- A post's history (PP5.12, POST-003): **History** in the editor's header, once the post has been saved, opens the History
  drawer: the versions kept as it was written, newest first, a page at a time ("Show older versions", which takes focus
  to the first version it brought and says how many). Choosing one shows what differs from the post as it is now,
  marked by what using it would do: the details that differ, each with "This version" and "Now" (the web address with
  the note that using a version keeps the address the post has), and the post part by part - a removed block met at
  once by an added one is one "Changes" row (named "Paragraph, now a heading" when its kind changed, and "Only the bold,
  italic, or links differ" when only that did), a block only in the version "Comes back", one only in the post "Goes",
  and each run of unchanged parts folds behind "N parts unchanged". Blocks are drawn by `ppa-block-preview` from
  `previewOf` (words only, a link never live, a heading never a page heading). The one action, **Use this version**,
  sits in the drawer's footer so it stays in sight; it is disabled with its reason while saving has stopped (the trash,
  a newer copy to decide on, a post no longer here), while an edit here cannot be saved until it is fixed, or when the
  version says what the post says. It asks first in an alert dialog whose default is Cancel; then every edit here is
  saved, the form is read-only, and the version is put back under one key per request (the version asked for at the
  post's version), kept until a final answer. The editor carries on from the post the answer holds - anything typed
  meanwhile is kept over it and saved next - the question closes before the drawer so focus comes home to History, and
  a toast offers Undo, which puts back the version the restore kept and is taken away once the post is written on
  again. A final refusal (a recipe card the blog no longer has) is said in plain words with Close; a question closed
  while its request was on its way says the answer in a toast. A post changed since it was opened shows its newest
  copy and puts nothing back.
- Publishing a post (PP5.18; POST-005, POST-006, POST-010, BIZ-001): **Publish** in the editor's header ("Submit" for an
  Author on a blog that asks for review), beside a pill saying where the post stands, opens one drawer. It says where the
  post stands, what the readiness check found, and when; its one primary action is in the footer, with what came of the
  last press beside it. Opening it saves what is waiting, then checks; a check of another version reads the post again.
  - Each item is the server's words, its place ("Search description", "Part 3 of the post"), and a way on: **Show me**
    closes the drawer and goes to the box or selects the block (`BlockEditor.goToBlock`), a recipe's opens the recipe, and
    an unconfirmed address is sent its email again. Something that must be fixed disables the action, with its reason.
  - `panelMode` chooses what is offered: publish (now, or later in the site's zone, never the browser's), submit, or
    approve and send back. The server decides; a `review-required` answer turns the panel to submitting on the spot.
    Anyone who may publish a live post may take it down, after an alert dialog whose default is to keep it up.
  - A live post's address is the one its newest published version has (history, then compare), never the one being edited;
    when they differ the panel says the old address will lead to the new one.
  - A schedule is called missed only after the server, asked once its time is two minutes past, still holds it. The
    Worker's reason is not on the post, so a likely reason is worded as likely, and none is given before the check answers.
  - Every action is `PostAutosave.act`, which History's restore uses too: save first, act at the version read, carry on
    from the answer. No save goes while one is on its way. Words typed meanwhile are kept over the person's own answer, and
    over another copy only when its words are the same; otherwise saving stops and the person chooses. A 2xx that cannot be
    read is taken as landed, and the post is read again. One key per request, kept for a lost answer, new after a refusal.
  - A refusal that comes after the drawer was closed is said in a toast that stays. A question closes before the drawer.
- The post list (PP5.18, PP5.22) has three tabs: **All posts**, **Waiting for review** (`?review=submitted`) for an Editor
  or Owner only - an Author has no such tab whatever the address says - and **Trash** (`?deleted=true`), which everyone
  has, holding their own posts as the API answers them (SITE-010). It searches by title on the server (`?q=`), with "No
  posts match" and **Show all posts** (or "Show everything in the trash") when nothing does - named after what it does,
  so it is never the search field's own Clear search under another name - and says a refused search in the API's own
  words. The page's description follows the tab, and the All tab's empty state never claims a first post, because
  everything may be in the trash. The address
  holds the tab and the search, never the page: changing list starts again from its first page, and no cursor crosses
  lists - dropped as the list changes rather than when a page lands, so a list whose first read failed is tried again
  from its own start. A row names its writer (`authorName`) for an Editor or Owner only, after the date it was edited;
  an Author's rows are all their own, so it would say nothing to them (PP5.20's hand-off, decided at PP5.22).
  - **Deleting** (PP5.22) is each row's quiet action on All posts, and **Delete** in the editor's header beside History.
    It asks first in an alert dialog whose default is Cancel; a post readers see, or are about to, is told to be taken
    down or unscheduled first instead, with a way to the post (the list) or to the Publish panel (the editor), and no
    delete offered - and a `post-not-draft` answer, which is what a status moved in another tab gets, is said in the
    API's words. A post that goes to the trash says so in a toast with **Undo**; from the editor the post stays on
    screen, read-only, with its own "This post is in the trash" notice as the second way back. The trash is never
    emptied, and nothing deletes a post for good.
  - **Putting back** (PP5.22, PP5.21) is the Trash tab's row action, which asks for no address at all. When another post
    took the address while it was in there (`post-slug-taken`), a second question offers the one way on - a nearby
    address the server settles - and the toast then names where the post landed, because its address changed. The
    editor's notice does the same once its own put-back has been refused. Typing a particular address is the editor's
    Address field, afterwards.
  - A row that leaves the list it was in moves focus to the list region, never to a button that is no longer there, and
    in the editor focus goes to the trash notice's own Put it back. What a question did is said **after** that question
    has closed: while a modal is open the page behind it is inert, so neither a toast's words nor a move of focus would
    land, and the words would be read out twice. A reload after deleting or putting back says nothing of its own, so the
    toast and its Undo are not talked over, and an Undo toast is taken away before the next delete or put-back.
  - A row's own action stays focusable while it is working (`busy`, never `disabled`), so the question it opens has
    something to give focus back to. A post whose scheduled time has passed is told that, not that it is "set to
    publish later"; a put-back that moved the post says where it landed, in the editor as in the list; and the refusal a
    server-settled address can meet is said at its field, since a validation failure's own title names nothing.
- The photo library (PP6.9; MED-001 to MED-005) is `/dashboard/sites/{siteSlug}/media`, "Photos" in the site's
  navigation. Upload photos is the one primary action (`pp-uploader`); picked photos are checked first as far as the
  browser can tell - type, 20 MB, the storage left beside what is already being sent, and a JPEG, PNG, or WebP's pixels -
  and refused ones are named, with deleting photos offered when one does not fit. `PhotoUploads` sends two at a time (the
  server's own per-account cap), each with its progress through `ApiClient.upload` - the only place a file leaves the app,
  as its own bytes (`application/octet-stream`) with `fileName` in the query - and a 429 waits out `Retry-After` as
  "Waiting", never as the blogger's error. Storage reads "1.2 GB of 2 GB used", never naming a plan. The list pages by
  cursor with `?status=&mine=true` in the address; each photo is a button with its picture (the preview route, PP6.9a,
  `alt=""` beside its name), its standing in words (`photoState`: the server's `problem` wherever it is set, else how
  long it has waited - checking past 75 minutes, preparing past 15, both DECIDE defaults - so a stuck photo offers
  uploading it again), and is looked at again every five seconds while it is still being checked or prepared. Its details
  are a drawer: the subject (`FocalPointControl`, two sliders in whole percent and a click on the picture, never a drag),
  its words autosaved as a post's are (`PhotoDrafts`, forgotten on signing out; `photo-changed` never saved over unasked),
  its facts, and Delete, which asks first and, refused as `photo-in-use`, lists each post with a link where the caller may
  open it. An Author sees another's photo read-only. The photo dialog (`MEDIA_LIBRARY`) lists the site's ready photos with
  their pictures, a page at a time with Show more photos, offers a photo's own words as the post's when it is chosen, and,
  with none ready, links to Photos in a new tab so the post is not left.
- The admin client's readers accept only the enum values they know (`UnscaledReason`, `RecipeJsonLdIssue`, severity,
  source, as `IngredientParseProblem` already does), so a new server value makes the whole answer unreadable until the
  client learns it. Admin and API ship together, so for this client a new enum value is shipped with its reader.
- The app's one `pp-toast-region` is in `app.html`, so every page has the polite announcer a notice speaks through;
  no screen or shell draws another.

## Everywhere

- Standalone components, signals for state, `OnPush` everywhere, typed reactive forms.
- The admin app talks only to the BFF through a typed API client generated or written from the contracts.
  No tokens in the browser.
- The admin app imports `@pantrypress/ui`; the site imports `@pantrypress/ui/themes`. Never cross them.
- Admin UI slices use `add-admin-component`; public components use `add-theme-component`.
- The "easy as pie" rule: one obvious primary action per step, autosave, preview before public changes,
  undo or revision history, plain language, no infrastructure jargon.
- WCAG 2.2 AA: keyboard reachable, visible focus, labels, no drag-only interactions (reorder by keyboard).
- No `any`. Strict TypeScript. ESLint and Prettier clean.
- Tests: component tests for logic, Playwright for flows, axe in both.
