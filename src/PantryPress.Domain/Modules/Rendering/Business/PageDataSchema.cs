namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// The shape page data is built to (ARCH-004, ARCH-005; PP7.1). It is part of every <see cref="PageDataVersion"/>, so
/// bumping it gives every site a new version at once and the next build writes every route afresh under it, the way
/// <c>MediaDerivatives.SpecVersion</c> moves every photo's folder: a reviewed decision, never a tidy-up.
/// </summary>
internal static class PageDataSchema
{
    /// <summary>The page-data schema the build writes today.</summary>
    public const int Version = 1;
}
