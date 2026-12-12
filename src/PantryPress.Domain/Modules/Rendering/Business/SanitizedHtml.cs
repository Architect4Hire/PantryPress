namespace PantryPress.Domain.Modules.Rendering.Business;

/// <summary>
/// HTML that has passed <see cref="BodyHtmlSanitizer"/> (RND-002; PP7.3): the only HTML page data may carry. Its constructor
/// is private and its one maker, beside the sanitizer in <c>BodyHtmlSanitizer.cs</c>, runs the library, so the compiler -
/// not a scan of the source - holds that a page-data builder with one in hand holds HTML the allow-list has passed.
/// </summary>
internal sealed partial record SanitizedHtml
{
    private SanitizedHtml(string value) => Value = value;

    /// <summary>The HTML, as the SSR server inserts it.</summary>
    public string Value { get; }

    public override string ToString() => Value;
}
