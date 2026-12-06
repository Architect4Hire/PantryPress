using PantryPress.Domain.Modules.Accounts.Contracts;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Sites.Contracts;

namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>Why a word the blogger wrote for a photo cannot be kept (MED-003; PP6.6).</summary>
internal enum MediaWordsProblem
{
    /// <summary>Only white space: nothing written is none, never blank, and nothing is ever trimmed.</summary>
    Blank,

    /// <summary>Longer than its column.</summary>
    TooLong,

    /// <summary>A control character other than a tab, or half of a surrogate pair, which would not come back as written.</summary>
    Unreadable,
}

/// <summary>
/// The library's rules (MED-003, MED-004, SITE-010; PP6.6), pure: who may change a photo, how the blogger's words are kept,
/// and what a blogger is told went wrong with one.
/// </summary>
internal static class MediaPhotoRules
{
    /// <summary>
    /// Whether <paramref name="caller"/>, with <paramref name="role"/> on the photo's site, may change or delete a photo
    /// <paramref name="uploader"/> uploaded: an Owner or Editor any, an Author only their own - so never one no person
    /// uploaded by hand, or whose uploader is gone.
    /// </summary>
    public static bool CanChange(SiteRole role, AccountId caller, AccountId? uploader) =>
        role is SiteRole.Owner or SiteRole.Editor || (role == SiteRole.Author && uploader == caller);

    /// <summary>Whether <paramref name="role"/> may open everything of the site's, and so be told everything that uses a photo.</summary>
    public static bool SeesAll(SiteRole role) => role is SiteRole.Owner or SiteRole.Editor;

    /// <summary>The word a request's <paramref name="sent"/> keeps: none for none or empty, otherwise exactly what was sent.</summary>
    public static string? Kept(string? sent) => string.IsNullOrEmpty(sent) ? null : sent;

    /// <summary>Why <paramref name="sent"/> cannot be kept in a column of <paramref name="maxLength"/>, or null when it can.</summary>
    public static MediaWordsProblem? Check(string? sent, int maxLength)
    {
        if (Kept(sent) is not { } words)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(words))
        {
            return MediaWordsProblem.Blank;
        }

        if (words.Length > maxLength)
        {
            return MediaWordsProblem.TooLong;
        }

        for (var i = 0; i < words.Length; i++)
        {
            var c = words[i];
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= words.Length || !char.IsLowSurrogate(words[i + 1]))
                {
                    return MediaWordsProblem.Unreadable;
                }

                i++;
            }
            else if (char.IsLowSurrogate(c) || (char.IsControl(c) && c != '\t'))
            {
                return MediaWordsProblem.Unreadable;
            }
        }

        return null;
    }

    /// <summary>What a blogger is told of <paramref name="problem"/>: malware only as unsafe, and nothing about bytes or limits.</summary>
    public static MediaPhotoProblem? Told(MediaProblem? problem) => problem switch
    {
        null => null,
        MediaProblem.Malicious => MediaPhotoProblem.Unsafe,
        MediaProblem.NotChecked or MediaProblem.ScanTimedOut or MediaProblem.StagedFileMissing or MediaProblem.NotTheUpload =>
            MediaPhotoProblem.NotChecked,
        MediaProblem.Unreadable or MediaProblem.OriginalMissing => MediaPhotoProblem.Unreadable,
        MediaProblem.TooLarge => MediaPhotoProblem.TooLarge,
        MediaProblem.CopyTooLarge or MediaProblem.CopyUnusable => MediaPhotoProblem.NotPrepared,
        _ => throw new ArgumentOutOfRangeException(nameof(problem), problem, "A problem no blogger has been told how to read."),
    };

    /// <summary>The reason kept for a scan's refusal (PP6.3).</summary>
    public static MediaProblem ForScan(MediaScanRefusal refusal) => refusal switch
    {
        MediaScanRefusal.Malicious => MediaProblem.Malicious,
        MediaScanRefusal.NotChecked => MediaProblem.NotChecked,
        MediaScanRefusal.TimedOut => MediaProblem.ScanTimedOut,
        MediaScanRefusal.FileMissing => MediaProblem.StagedFileMissing,
        MediaScanRefusal.Differs => MediaProblem.NotTheUpload,
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null),
    };

    /// <summary>The reason kept for a reading's refusal (PP6.4).</summary>
    public static MediaProblem ForReading(MediaNormalizeRefusal refusal) => refusal switch
    {
        MediaNormalizeRefusal.Unreadable => MediaProblem.Unreadable,
        MediaNormalizeRefusal.TooLarge => MediaProblem.TooLarge,
        MediaNormalizeRefusal.OriginalMissing => MediaProblem.OriginalMissing,
        _ => throw new ArgumentOutOfRangeException(nameof(refusal), refusal, null),
    };
}

/// <summary>
/// A photo's version as the API carries it (PP6.6): its <see cref="MediaAsset.EditVersion"/>, which only a change to the
/// blogger's own words moves, written in invariant decimal digits, in its one spelling. Opaque to the client all the same:
/// it is sent back as given.
/// </summary>
internal static class MediaVersion
{
    public static string Write(int version) => version.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The version a text names, when it is one <see cref="Write"/> made: exactly those characters, that spelling.</summary>
    public static bool TryRead(string? version, out int value)
    {
        value = 0;
        if (version is not { Length: > 0 and <= 10 }
            || !version.All(char.IsAsciiDigit)
            || !int.TryParse(version, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var read)
            || !string.Equals(Write(read), version, StringComparison.Ordinal))
        {
            return false;
        }

        value = read;
        return true;
    }
}
