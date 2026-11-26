using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// A video block holds a host and an id, never an address (PP5.2, owner-approved): the renderer builds the embed's address
/// from them (PP7.3), so what the blogger pasted never reaches an iframe. The editor reads the id from a pasted address
/// (PP5.9); this only checks its shape. Not kept in version 1: a Vimeo unlisted video's hash, and a YouTube start time.
/// </summary>
public static class BlockVideos
{
    /// <summary>A YouTube video's id is exactly this long.</summary>
    public const int YoutubeIdLength = 11;

    /// <summary>A Vimeo video's id is a number, at most this many digits.</summary>
    public const int MaxVimeoIdLength = 12;

    public static bool IsVideoId(VideoProvider provider, string id) => provider switch
    {
        VideoProvider.Youtube => id.Length == YoutubeIdLength && id.All(IsYoutubeChar),
        VideoProvider.Vimeo => id.Length is >= 1 and <= MaxVimeoIdLength && id[0] != '0' && id.All(char.IsAsciiDigit),
        _ => false,
    };

    private static bool IsYoutubeChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
}
