namespace PantryPress.Domain.Modules.Rendering.Contracts.PageData;

/// <summary>
/// What every page of a site shows of the site itself (PP7.2b): its name, where it lives, its design, and its menus. Built from
/// site settings (ARCH-004); never its id, its owner, or anything private.
/// </summary>
/// <param name="Name">The site's name.</param>
/// <param name="Tagline">Its tagline; none for none.</param>
/// <param name="Origin">
/// Its canonical origin (<c>https://apple-pie.pantrypress.app</c>), from which canonical and Open Graph addresses are made,
/// never from the request (PP7.13a).
/// </param>
/// <param name="Locale">Its language, a BCP 47 tag (<c>en-US</c>), for <c>&lt;html lang&gt;</c>.</param>
/// <param name="Theme">Its design, as the theme snapshot gives it (THM-007).</param>
/// <param name="Logo">Its logo; none for none.</param>
/// <param name="Navigation">Its menus (PP8.6).</param>
/// <param name="MadeWithPantryPress">Whether the footer shows the "Made with PantryPress" badge (an entitlement removes it).</param>
public sealed record SiteData(
    string Name,
    string? Tagline,
    string Origin,
    string Locale,
    ThemeData Theme,
    Image? Logo,
    SiteNavigation Navigation,
    bool MadeWithPantryPress);

/// <summary>
/// The renderer's half of a theme snapshot (customization spec 3.3, THM-007): the <c>data-*</c> attributes and tokens SSR writes
/// on the site root, and the font files they name. The snapshot's id, site, hash, and contrast report stay out: readers need none.
/// SSR writes these into the site root's attributes and a <c>&lt;style&gt;</c> block, so <see cref="PageDataJson"/> holds
/// them to a shape that cannot leave either (a name is <c>data-</c> or <c>--</c> and lower-case words; a value has none of
/// <c>&lt; &gt; { } ; \</c> or a control character), refusing a document that breaks it on writing and on reading, and writes
/// every map in ordinal order of its keys, whatever order it was filled in, so the same snapshot writes the same bytes.
/// </summary>
/// <param name="Attributes">
/// Every <c>data-*</c> attribute for the site root, by name (customization spec 4.4): names <c>data-</c> and lower-case words.
/// </param>
/// <param name="Classes">The site root's classes (<c>dropcap</c>), lower-case words.</param>
/// <param name="Tokens">The tokens, as custom properties by name.</param>
/// <param name="Fonts">The self-hosted font files the tokens name, at most four (rendering.md).</param>
public sealed record ThemeData(
    IReadOnlyDictionary<string, string> Attributes,
    IReadOnlyList<string> Classes,
    ThemeTokens Tokens,
    IReadOnlyList<ThemeFont> Fonts);

/// <summary>A theme's custom properties: light (<c>--L-*</c>), dark (<c>--D-*</c>), and shared (customization spec 4).</summary>
/// <param name="Light">The light colors.</param>
/// <param name="Dark">The dark colors.</param>
/// <param name="Shared">Fonts, sizes, radii, and the measure.</param>
public sealed record ThemeTokens(
    IReadOnlyDictionary<string, string> Light,
    IReadOnlyDictionary<string, string> Dark,
    IReadOnlyDictionary<string, string> Shared);

/// <summary>
/// One self-hosted font file (the curated registry; no remote fonts). Not <c>FontFace</c>, which the browser's own types
/// already name.
/// </summary>
/// <param name="Family">The family the tokens name.</param>
/// <param name="Weight">Its weight, or weight range (<c>400</c>, <c>300 800</c>).</param>
/// <param name="Style">Its style (<c>normal</c>, <c>italic</c>).</param>
/// <param name="Src">The file's address.</param>
public sealed record ThemeFont(string Family, string Weight, string Style, string Src);

/// <summary>A site's menus (PP8.6).</summary>
/// <param name="Header">The header's links, in order.</param>
/// <param name="Footer">The footer's links, in order.</param>
public sealed record SiteNavigation(IReadOnlyList<Link> Header, IReadOnlyList<Link> Footer);
