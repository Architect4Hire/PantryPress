# Media

Requirements MED-001 to MED-005, PSEC-006.

- Uploads go through the BFF to private staging with size limits and type sniffing. HEIC converts to JPEG.
- Every file is malware-scanned before acceptance, including imports and publishing-API fetches.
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
- Originals are private and immutable. Public derivatives (AVIF and WebP at responsive widths, JPEG fallback,
  1000×1500 pinnable image) are generated on demand by the Worker. EXIF location is stripped.
- Alt text, caption, credit, and focal point per image. Missing alt text is a readiness warning.
- Usage tracking: deleting an in-use image is blocked; unused derivatives are cleaned up after a grace period.
- Storage counts against the plan quota through the entitlements facade.
- URL fetches (publishing API, import) use the SSRF-safe fetcher: HTTPS only, no private ranges, size and
  time limits.
- Rendering uses `srcset`, `sizes`, width and height, lazy loading below the fold, and
  `fetchpriority="high"` on the LCP image (RND-006).
- Use `add-media-feature`.
