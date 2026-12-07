# Media

Requirements MED-001 to MED-005, PSEC-006.

- Uploads go through the BFF to private staging with size limits and type sniffing. HEIC converts to JPEG.
- An upload (PP6.2, `POST …/media`, any member) is the file's bytes as the body and its name in `fileName`, at most
  `MediaLimits.MaxUploadBytes` (20 MiB). Its order is fixed: the name is checked before a byte is read; the type comes from
  the first bytes alone (`MediaSniffer`: JPEG, PNG, WebP, HEIC; never the name or the content type) before anything is
  written; the bytes stream once, counted and hashed, to `media-staging` as `{siteId}/{assetId}` (`If-None-Match: *`, never
  replacing another's file); only then is the `Staged` row saved, with the uploader, and a save that fails takes the file
  back out unless the row turns out to be there. A declared size over the limit is refused before a byte is read. The
  store's own failure is 503 `photo-storage-unavailable`, never a provider exception. The staged file's site is read from
  the entered site by `MediaUploadDataLayer`, never passed down. Nothing is decoded and nothing deduplicated. Staging is
  private, never served, and empties itself of anything older than a week (`MediaStorage.StagingRetentionDays`, Terraform's
  lifecycle rule). Only Media's staging gateway names the blob SDK.
- Every file is malware-scanned before acceptance, including imports and publishing-API fetches.
- The scan gate (PP6.3) fails closed. An upload's save stages `media.scan-due { assetId }` held 15 seconds; the Worker reads
  Defender for Storage's result from the staged file's index tags, on the delivery's site and the photo's id alone. Only
  `No threats found` lets a photo on: the Worker copies that scanned version (read `If-Match` on its ETag) into
  `media-originals/{siteId}/{assetId}` (written once), counted and hashed, and accepts it only when the size and SHA-256 are
  the row's. Anything else - malicious, error, not scanned, unknown, the file gone, other bytes, or no result an hour after
  upload or at the outbox's last attempt - is `Rejected` for good, with `media.file-removal` staged in the same commit and
  malware audited (`media.malware-found`). The result is believed because no PantryPress identity can write a tag
  (Contributor has no tag permission; the Worker's custom role only reads them) and no code does; tests hold both. Defender
  scans `media-staging` alone (the Terraform excludes the rest), and locally a Development-only stand-in refuses the EICAR test
  string. Originals are never rescanned: a late detection is an operator's.
- Normalization (PP6.4) is the Worker's, from `media.normalize-due { assetId }`, which an acceptance stages in its own commit.
  It reads the original as the type sniffed at upload (never one ImageMagick guesses), checks the header against
  `MediaLimits.MaxPhotoPixels` (50 MP) and `MaxPhotoSide` (20,000) before a pixel is decoded, takes the first frame, turns it
  upright once (a HEIC's turn is its container's), brings it into sRGB through its own profile (one that does not fit the
  pixels is set aside, as browsers do), and strips every piece of metadata - not only location. The copy is a JPEG (quality 92, 4:4:4), or a PNG with no ancillary chunk when any pixel is
  see-through, kept once in the private `media-normalized/{siteId}/{assetId}`; then `MakeReady` saves the size it is seen at,
  under `FindLockedAsync`. Unreadable, too large, or an original gone is `Rejected` for good with `media.file-removal` (which
  removes the copy too), not audited. The host's failures are never the photo's: the store's, and the reader's own once the
  header has passed (memory, temporary file, a reader missing from the build: `PhotoReaderUnavailableException`), are retried
  and poison with the photo left `Accepted`. Only `MagickPhotoNormalizer` names ImageMagick (Magick.NET, Apache-2.0);
  registering it (`AddMediaNormalizing`, the Worker alone) loads a security policy - read JPEG, PNG, WebP, and HEIC, write
  JPEG and PNG, nothing else, no delegates, no `@` paths, no memory maps - and proves it holds and that all four types read,
  or the Worker refuses to start, because ImageMagick ignores a policy loaded after anything else touched it. One photo is
  read at a time per process; pixels past 16 megapixels go to a temporary file and the JPEG is written in one pass, so a photo
  at the cap peaks at about 140 MiB (measured on the runtime image in 512 MiB). A read cannot be interrupted once started.
  What readers are sent is made from the copy, never the original (PP6.5). A scan that finds its photo accepted meanwhile
  never removes the original: only a refused photo's (PP6.4 review).
- A photo is a site-owned, private `MediaAsset` row (PP6.1) that fails closed: `Staged`, `Accepted` (scanned clean), `Ready`
  (may be used), `Rejected`. Only `Accept`, `MakeReady`, and `Reject` move it, one step at a time, and a refusal is final. Its
  name, type, size, and SHA-256 are settled when the row is made; dimensions are known only once `Ready`, because unscanned
  bytes are never decoded.
- The original is the bytes as uploaded, HEIC included, named `{siteId}/{assetId}` and nothing else: the table refuses any
  other name, so no row points at another site's file and a file is found again from the ids alone. A refusal or a delete
  removes the file through an outbox message staged with the same save.
- A site may hold the same file twice. A hash names nothing across sites, and nothing is decided from a hash alone.
- No other module has a foreign key to a photo: it asks Media through its contract. `IMediaReferences.FindUsableAsync`
  (PP6.1a) answers which ids are the entered site's `Ready` photos, and takes no site and no account. It locks nothing, so a
  photo refused just after is caught where it is shown: only a `Ready` one is. `LockUsableAsync` (PP6.7) answers the same
  and holds each photo's row (`UPDLOCK, ROWLOCK`, one at a time in id order) to the caller's commit: a save asks it, under
  its post's lock, for the photos it names anew, so the order is always a post's lock, then a photo's. A post's featured and
  pinnable images (PP6.1b) are asked about the same way, beside its body's photos. Focal points are whole thousandths.
- Originals are private and immutable. What readers are sent (PP6.5) is made from the normalized copy by the Worker, so no
  metadata reaches it: AVIF, WebP and a JPEG fallback at every rung of `MediaDerivatives.Widths` below the photo's own width
  plus its own width capped at `MaxWidth`, never stretched, and one 1000×1500 JPEG pin cropped to the largest 2:3 region
  holding the focal point. Each file goes to `media-public/{siteId}/{folder}/{variant}`, written once: the folder is a digest
  of the site, **the photo's own id**, the original's SHA-256 and `MediaDerivatives.SpecVersion`. The id is what makes the
  folder one photo's and no other's, so one row's refusal never removes a second row's files where a site holds the same file
  twice, and - being the one part no outsider holds - what keeps a public address from telling anyone who has the file that
  the site holds it. A crop's name carries its focal point, because that moves within one row. A photo's reading stages `media.derivatives-due { assetId }` in the commit that makes it `Ready`;
  delivering it again makes only what is missing, so anything that changes what a photo owes stages it again. The job writes
  files, and of the row only its problem (PP6.6): a copy gone or unreadable poisons the message with the photo left `Ready` for
  an operator, never refused, because readers may already be seeing it. A refusal's `media.file-removal` takes the whole folder too.
- The library's preview (PP6.9a, `GET …/media/{mediaId}/preview`, any member, `IMediaPreviewFacade`, its own `media-preview`
  allowance) is one file readers are sent - the JPEG at the first rung of at least `MediaDerivatives.PreviewWidth` (640), or
  the photo's own width when narrower - read by ApiService from `media-public` (read only) while O-04 keeps it private. Never
  the original or its normalized copy; only a `Ready` photo's, from the folder the entered site, the row's id, and its hash
  settle. `photo-preview-not-ready` (404) when there is nothing to show, `photo-preview-unavailable` (503) when the store
  cannot be read. A strong `ETag` (the folder and the file's name) and `private, no-cache`: every showing is asked again,
  so the policy and the status are decided each time, and a copy still good is a 304 with no file read.
- Alt text, caption, credit, and focal point per image. Missing alt text is a readiness warning.
- The library (PP6.6, `IMediaLibraryFacade`): every member lists and reads every photo, newest first (`IX_MediaAssets_List`,
  led by the site); an Owner or Editor changes and deletes any, an Author only the ones they uploaded (`photo-not-yours`,
  told only once the photo is found). A change sends every word back, kept exactly - empty is none, blank is refused -
  under the row's lock and the blogger's own version (`EditVersion`, `photo-changed`), which only such a change moves: the
  Worker's scan, reading, and making move the row but never it, so words written while an upload is still being checked
  are saved. One that changes nothing answers whatever version it sent. A
  focal point moved on a `Ready` photo stages `media.derivatives-due` with the save, and `media.sweep-due` held the grace
  period from the move, which the row dates (`FocalMovedAt`, PP6.7). A
  photo's words are its own: a post keeps its own for each use, so a change here changes no post.
- What went wrong with a photo is on its row (`MediaAssets.Problem`, PP6.6): why it was refused (the scan's and the
  reading's reasons, written with `Reject`), or, while it is `Ready`, why nothing readers are sent could be made (a copy
  over `MaxNormalizedBytes` kept apart from the rest, written by the making under the row's lock and cleared when a later
  making succeeds). A blogger is told it coarsely (`MediaPhotoProblem`): malware only as `unsafe`, nothing about bytes or
  limits. A photo refused before PP6.6 has none.
- Usage tracking: deleting an in-use image is blocked. "In use" is asked of every module that names photos through
  `IPhotoUses`, which Media declares and Posts answers (Media names no Posts type): a post whose working copy names the photo
  - either image or its body, the trash included - or a live post whose latest published revision does. Posts answers from
  its uses index (`PostPhotoUses`, PP6.7, site-owned, `(SiteId, MediaAssetId)` index), written under the post's lock in the
  commit that changes what it names: a create, a save, and a restore write the working copy's places, a publish writes
  `published` as what it makes live, an unpublish removes it. Recipes name no photo yet; one that does answers too (a
  boundary test holds it). A host where nothing answers refuses every delete as a bug. The delete asks under the photo's
  lock, which a save naming the photo anew holds to its commit, so a use committed first is found and none can be added
  before the delete commits; race tests hold each order. A refused delete is 409 `photo-in-use` with the uses; an Author is
  told a post they cannot open uses the photo, never which.
- The sweep (PP6.7, MED-004; owner decision): what readers are sent that no photo's current plan names - a pin a moved
  focal point left, a folder an earlier `MediaDerivatives.SpecVersion` made, everything of a photo gone or refused - is
  removed once `MediaSweep.GracePeriod` (7 days, DECIDE default) has passed since it became unused, never earlier: not a
  file younger than it, not one whose photo's point moved more recently, not an earlier specification's folder until
  today's holds the whole plan and has for the grace. A living photo keeps its current files whether or not a post shows
  it: they are made on upload (MED-002) and the library shows them. It runs from `media.sweep-due { assetId, contentHash }`,
  staged by a focal move and a delete (a third look) and by itself for what was not yet due - never a scan of site data -
  on the delivery's site alone, deciding from one listing per folder (`MediaSweepRules`, pure) with nothing of the store
  inside a transaction. It ships in dry run everywhere (`Media:Sweep:Remove` false): it logs and counts
  (`pantrypress.media.sweep.files`) what it would remove, removes nothing, and looks again a grace period on, so what it
  reported goes within a week of an operator setting it. A point moved back while it looked has the pin it removed made
  again. A refusal stages no sweep: a photo is refused before it is ever `Ready`, and only a ready photo has files readers
  are sent. A specification bump owes a backfill that stages the making and a sweep for every ready photo; nothing stages
  one yet. The grace guards a focal move and a specification's files; a delete removes its photo's files at once.
- A delete (PP6.6, its own allowance) removes the row under its lock and stages `media.photo-deleted { assetId, contentHash
  }` with that save, twice - at once and held `SecondLook` (15 minutes, three leases) - the hash because the folder of what
  readers are sent cannot be named again from the id once the row is gone. The Worker removes the staged file, the
  original, the normalized copy, and that folder, only while no row of that id is on the delivery's site. The scan and the
  reading treat a row gone as refused - taking back what they just kept, and, delivered again with the row gone, removing
  by the ids alone what a failed removal left. The making reads the row again once its files are kept and removes them
  itself when the photo is gone or no longer ready; a removal of its own that fails is the second look's. A photo gone
  mid-making is never poisoned as a broken copy.
- Storage (PP6.8, MED-005, owner-approved) counts each original's `SizeBytes` while its photo is `Staged`, `Accepted`, or
  `Ready` (`MediaStorageRules`, pure): a refused photo's file is gone, a deleted one has no row, and the normalized copy and
  what readers are sent never count. It is a sum over the rows through the site filter (`IX_MediaAssets_Storage`, led by the
  site), never a counter. The allowance is asked of `IMediaStorageAllowance`, never a plan: until PP14.10 one configured
  number per site (`Media:Quota:SiteBytes`, 2 GiB, the smallest plan's), which PP14.10 answers from the entitlements facade.
  An upload is checked beside the name and size, before a byte is read (the declared length, or any byte at all when none
  was declared), and again when its row is saved, after the landed-commit check, under the site's own application lock
  (`media-storage:{siteId}`, five seconds, `51034` if not granted) with the bytes really read, so two uploads that each fit
  alone are never both kept; one that no longer fits has its staged file taken back out. Over is 409 `storage-full`. A
  library past a smaller allowance keeps everything (BILL-004); only new uploads are refused. `GET …/media/storage` answers
  `{ usedBytes, limitBytes }` to every member. An instance streams at most `RateLimits:PhotoUploadsAtOncePerInstance` (16)
  uploads at once, whoever sends them, and one site at most `PhotoUploadsAtOncePerSite` (4) of those, counted before the
  route's own allowance; a refusal is 429 `too-many-requests` with `Retry-After: 5` and words that blame nobody.
- URL fetches (publishing API, import) use the SSRF-safe fetcher: HTTPS only, no private ranges, size and
  time limits.
- Rendering uses `srcset`, `sizes`, width and height, lazy loading below the fold, and
  `fetchpriority="high"` on the LCP image (RND-006).
- Use `add-media-feature`.
