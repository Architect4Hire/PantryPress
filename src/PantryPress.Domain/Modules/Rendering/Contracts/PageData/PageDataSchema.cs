namespace PantryPress.Domain.Modules.Rendering.Contracts.PageData;

/// <summary>
/// The shape page data is built to (ARCH-004, ARCH-005; PP7.1). It is part of every <see cref="PageDataVersion"/>, so
/// bumping it gives every site a new version at once and the next build writes every route afresh under it, the way
/// <c>MediaDerivatives.SpecVersion</c> moves every photo's folder: a reviewed decision, never a tidy-up.
/// <list type="bullet">
/// <item>1 (PP7.1): the identity alone; no document was ever written to it.</item>
/// <item>2 (PP7.2b): the page-data contracts (<c>Contracts/PageData/</c>), each document carrying this number.</item>
/// </list>
/// Public since PP7.2b, beside the contracts it numbers: the generated TypeScript exports it
/// (<c>PAGE_DATA_SCHEMA_VERSION</c>), so the SSR server can refuse a document of another schema (PP7.13a).
/// </summary>
public static class PageDataSchema
{
    /// <summary>The page-data schema the build writes today.</summary>
    public const int Version = 2;
}
