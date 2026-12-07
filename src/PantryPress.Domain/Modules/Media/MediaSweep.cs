namespace PantryPress.Domain.Modules.Media;

/// <summary>
/// The sweep of what readers are sent (MED-004; PP6.7): files no photo's current plan names any more - a pin a moved focal
/// point left behind, a folder an earlier <see cref="Business.MediaDerivatives.SpecVersion"/> made, everything of a photo that
/// is gone or was refused - removed once the grace period has passed. A living photo keeps the files its current plan names,
/// whether or not a published post shows it (owner decision, PP6.7): they are made on upload (MED-002) and the library shows
/// them.
/// </summary>
internal static class MediaSweep
{
    /// <summary>
    /// How long a file no plan names is kept before the sweep may remove it (DECIDE default, PP6.7: 7 days). A file is written
    /// once and may be held anywhere for a year (<c>immutable</c>), so a page built before a focal move or a new specification
    /// can still name it for as long as that page is served; a week covers a page's rebuild and the edge's purge with room to
    /// spare. The sweep removes nothing inside it: not a file younger than it, and not one whose photo's focal point moved more
    /// recently. A deleted photo's files are not the sweep's first removal - its delete removes them at once
    /// (<see cref="MediaPhotoDeletedMessage"/>), and the sweep is only a third look - and a delete is refused while a live post
    /// names the photo.
    /// </summary>
    public static readonly TimeSpan GracePeriod = TimeSpan.FromDays(7);
}

/// <summary>
/// How the sweep runs (PP6.7), bound from <c>Media:Sweep</c> in the Worker. It ships in dry run in every environment: it
/// decides and reports what it would remove, and removes nothing until an operator, having read those reports, sets
/// <see cref="Remove"/>.
/// </summary>
public sealed class MediaSweepOptions
{
    /// <summary>The configuration section the Worker binds.</summary>
    public const string Section = "Media:Sweep";

    /// <summary>
    /// Whether files are removed. False - the default, everywhere - is the dry run: each file the sweep would remove is logged
    /// and counted (<c>pantrypress.media.sweep.files</c>, <c>action=would-remove</c>) and left where it is.
    /// </summary>
    public bool Remove { get; set; }
}
