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
  photo refused or deleted just after is caught where it is shown: only a `Ready` one is. A post's featured and pinnable
  images (PP6.1b) are asked about the same way, beside its body's photos. Focal points are whole thousandths.
- Originals are private and immutable. What readers are sent (PP6.5) is made from the normalized copy by the Worker, so no
  metadata reaches it: AVIF, WebP and a JPEG fallback at every rung of `MediaDerivatives.Widths` below the photo's own width
  plus its own width capped at `MaxWidth`, never stretched, and one 1000×1500 JPEG pin cropped to the largest 2:3 region
  holding the focal point. Each file goes to `media-public/{siteId}/{folder}/{variant}`, written once: the folder is a digest
  of the site, **the photo's own id**, the original's SHA-256 and `MediaDerivatives.SpecVersion`. The id is what makes the
  folder one photo's and no other's, so one row's refusal never removes a second row's files where a site holds the same file
  twice, and - being the one part no outsider holds - what keeps a public address from telling anyone who has the file that
  the site holds it. A crop's name carries its focal point, because that moves within one row. A photo's reading stages `media.derivatives-due { assetId }` in the commit that makes it `Ready`;
  delivering it again makes only what is missing, so anything that changes what a photo owes stages it again. The job writes
  files and never a row: a copy gone or unreadable poisons the message with the photo left `Ready` for an operator, never
  refused, because readers may already be seeing it. A refusal's `media.file-removal` takes the whole folder too.
- Alt text, caption, credit, and focal point per image. Missing alt text is a readiness warning.
- Usage tracking: deleting an in-use image is blocked; unused derivatives are cleaned up after a grace period.
- Storage counts against the plan quota through the entitlements facade.
- URL fetches (publishing API, import) use the SSRF-safe fetcher: HTTPS only, no private ranges, size and
  time limits.
- Rendering uses `srcset`, `sizes`, width and height, lazy loading below the fold, and
  `fetchpriority="high"` on the LCP image (RND-006).
- Use `add-media-feature`.
