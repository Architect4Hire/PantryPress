using System.Text.Json.Serialization;

namespace PantryPress.Domain.Modules.Media.Contracts;

/// <summary>
/// What a photo's original file is (MED-001; PP6.1): what its bytes were found to be, never what its name or the request
/// said (media.md). Stored as these numbers, so they never change. Numbered from one, so a type nobody set is refused by the
/// table rather than read as a JPEG. On the wire (PP6.2) each is its kebab-case name, WebP spelled as the format is.
/// </summary>
public enum MediaType
{
    Jpeg = 1,

    Png = 2,

    /// <summary>The kebab-case rule would write <c>web-p</c>, which no one calls it.</summary>
    [JsonStringEnumMemberName("webp")]
    WebP = 3,

    /// <summary>Kept as uploaded, like any original; what readers are sent is made from it (PP6.4, PP6.5).</summary>
    Heic = 4,
}
