using AngleSharp.Dom;
using Ganss.Xss;

namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// The allow-list sanitizer every piece of HTML passes before it reaches page data (RND-002, API-007; PP7.3). It is the
/// maintained <c>HtmlSanitizer</c> (mganss, MIT), which parses with AngleSharp as a browser does and writes the tree out
/// again - so markup a browser would read differently from how it was written (mutation XSS) is decided on the tree, never
/// on the text - set up from an empty allow-list to keep exactly <see cref="BodyHtmlAllowList"/>, then a pass of its own
/// that holds every attribute to its tag's rule and drops a frame or a photo left with nowhere to load from.
/// <para>
/// Only this file names the library (<c>BodyHtmlSanitizerTests</c>). One instance is set up once and shared: the library's
/// <c>Sanitize</c> is safe from many threads once nothing changes its settings, and nothing here does. Pure and
/// deterministic: the same HTML in gives the same HTML out, and its output passed through again comes out unchanged.
/// </para>
/// </summary>
internal static class BodyHtmlSanitizer
{
    /// <summary>Keeps of <paramref name="html"/> only what the allow-list permits, read as a fragment of a page's body.</summary>
    public static SanitizedHtml Sanitize(string html) => SanitizedHtml.Of(html);

    /// <summary>The library, set up to the allow-list. Made once, by <see cref="SanitizedHtml"/>'s one maker below.</summary>
    internal static HtmlSanitizer CreateLibrary()
    {
        var options = HtmlSanitizerOptions.Empty();
        foreach (var (tag, attributes) in BodyHtmlAllowList.Tags)
        {
            options.AllowedTags.Add(tag);
            foreach (var attribute in attributes.Keys)
            {
                options.AllowedAttributes.Add(attribute);
            }
        }

        // The library's own screening runs first; the rules in the allow-list then hold each value to its tag.
        options.UriAttributes.Add("href");
        options.UriAttributes.Add("src");
        options.UriListAttributes.Add("srcset");
        foreach (var scheme in BodyHtmlAllowList.LinkSchemes)
        {
            options.AllowedSchemes.Add(scheme);
        }

        options.AllowDataAttributes = false;
        options.AllowCssCustomProperties = false;

        var sanitizer = new HtmlSanitizer(options) { KeepChildNodes = false };
        sanitizer.RemovingAttribute += (_, e) => e.Cancel = IsPlainWords(e);
        sanitizer.PostProcessDom += (_, e) => HoldToTheAllowList(e.Document.Body);
        return sanitizer;
    }

    // The library refuses any attribute value holding "&{" (Netscape 4's script entities). In alt and title - words a
    // browser shows and never runs - that refusal would only lose the blogger's words (a description "Salt &{pepper}"), so
    // those two keep their value; the allow-list's own pass still holds them to its rule.
    private static bool IsPlainWords(RemovingAttributeEventArgs e) =>
        e.Reason == RemoveReason.NotAllowedValue && e.Attribute.NamespaceUri is null && e.Attribute.Name is "alt" or "title";

    private static readonly string[] FrameAttributes = ["src", "title", "loading", "allow", "referrerpolicy", "sandbox"];

    private static void HoldToTheAllowList(IElement? body)
    {
        if (body is null)
        {
            return;
        }

        foreach (var element in body.QuerySelectorAll("*").ToList())
        {
            if (element.NamespaceUri != NamespaceNames.HtmlUri || !BodyHtmlAllowList.Tags.ContainsKey(element.LocalName))
            {
                element.Remove();
                continue;
            }

            foreach (var attribute in element.Attributes.ToList())
            {
                if (attribute.NamespaceUri is not null
                    || !BodyHtmlAllowList.Allows(element.LocalName, attribute.Name, attribute.Value))
                {
                    element.RemoveAttribute(attribute.Name);
                }
            }

            // A photo with nothing to load is nothing a reader can see; a frame ships only as the renderer writes it - its
            // source, its title for a screen reader, lazy, and every restriction - whoever wrote the HTML (an import, PP17).
            if ((element.LocalName == "img" && !element.HasAttribute("src"))
                || (element.LocalName == "iframe" && !FrameAttributes.All(element.HasAttribute)))
            {
                element.Remove();
            }
        }
    }
}

/// <summary>The one maker of <see cref="SanitizedHtml"/>: whatever it is given, it keeps only what the library and the allow-list do.</summary>
internal sealed partial record SanitizedHtml
{
    private static readonly HtmlSanitizer Library = BodyHtmlSanitizer.CreateLibrary();

    internal static SanitizedHtml Of(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        return new SanitizedHtml(Library.Sanitize(html));
    }
}
