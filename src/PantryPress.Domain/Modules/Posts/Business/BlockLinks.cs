namespace PantryPress.Domain.Modules.Posts.Business;

/// <summary>
/// The addresses a link in a post may hold (POST-002; PP5.2): absolute <c>https:</c> and <c>http:</c> web addresses, and
/// <c>mailto:</c> addresses, each scheme spelled exactly so. The admin editor normalizes what is typed before it sets a
/// link (PP5.7), so anything that would read one way here and another way in a browser is refused rather than guessed at:
/// a character outside printable ASCII, white space, a backslash, a user name before the host. So are the characters
/// RFC 3986 never allows unescaped (<c>" &lt; &gt; ` { } | ^</c>): a link holding one is not a normalized address, and
/// refusing them keeps quotes and angle brackets out of every writer that puts a link in a page, a feed, or JSON-LD.
/// The editor percent-encodes them before it sets a link (PP5.7).
/// </summary>
public static class BlockLinks
{
    private const string Https = "https://";
    private const string Http = "http://";
    private const string Mailto = "mailto:";

    public static bool IsAllowed(string href)
    {
        if (href.Length == 0)
        {
            return false;
        }

        foreach (var c in href)
        {
            if (c is < '!' or > '~' or '\\' or '"' or '<' or '>' or '`' or '{' or '}' or '|' or '^')
            {
                return false;
            }
        }

        if (href.StartsWith(Mailto, StringComparison.Ordinal))
        {
            return IsMailAddress(href.AsSpan(Mailto.Length));
        }

        var scheme = href.StartsWith(Https, StringComparison.Ordinal) ? Https
            : href.StartsWith(Http, StringComparison.Ordinal) ? Http
            : null;
        if (scheme is null)
        {
            return false;
        }

        // The authority as written, between the scheme and the first '/', '?', or '#', so no normalizing parser decides it.
        var rest = href.AsSpan(scheme.Length);
        var end = rest.IndexOfAny('/', '?', '#');
        var authority = end < 0 ? rest : rest[..end];
        if (authority.IsEmpty || authority.Contains('@'))
        {
            return false;
        }

        return Uri.TryCreate(href, UriKind.Absolute, out var uri)
            && uri.Scheme == (scheme == Https ? Uri.UriSchemeHttps : Uri.UriSchemeHttp)
            && uri.UserInfo.Length == 0
            && uri.Host.Length != 0
            && uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6;
    }

    // Who the mail is to, before any '?': at least one address with something either side of its '@'.
    private static bool IsMailAddress(ReadOnlySpan<char> address)
    {
        var query = address.IndexOf('?');
        var to = query < 0 ? address : address[..query];
        if (to.IsEmpty)
        {
            return false;
        }

        foreach (var recipient in to.ToString().Split(','))
        {
            var at = recipient.IndexOf('@', StringComparison.Ordinal);
            if (at <= 0 || at == recipient.Length - 1 || recipient.IndexOf('@', at + 1) >= 0 || recipient.Contains('/', StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
