using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// The embed address of a post's video (PP7.3, owner-approved: YouTube and Vimeo, the hosts PP4.11 approved for recipe
/// videos). A video block holds a host and an id, never an address (PP5.2), so the address a frame loads is built here and
/// nowhere else: YouTube's privacy-enhanced player, which sets no cookie until the reader plays, and Vimeo's player told not
/// to track (<c>dnt=1</c>). The per-site CSP's <c>frame-src</c> names exactly these two origins (PP9).
/// </summary>
internal static class VideoEmbeds
{
    public const string YoutubeOrigin = "https://www.youtube-nocookie.com";

    public const string VimeoOrigin = "https://player.vimeo.com";

    /// <summary>The address the frame loads. The id's shape was checked when the post was saved (<c>BlockVideos</c>).</summary>
    public static string Address(VideoProvider provider, string videoId) => provider switch
    {
        VideoProvider.Youtube => $"{YoutubeOrigin}/embed/{videoId}",
        VideoProvider.Vimeo => $"{VimeoOrigin}/video/{videoId}?dnt=1",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Not a video host a post may embed."),
    };

    /// <summary>The frame's title, which a screen reader announces: the host, in plain words.</summary>
    public static string Title(VideoProvider provider) => provider switch
    {
        VideoProvider.Youtube => "Video from YouTube",
        VideoProvider.Vimeo => "Video from Vimeo",
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, "Not a video host a post may embed."),
    };
}
