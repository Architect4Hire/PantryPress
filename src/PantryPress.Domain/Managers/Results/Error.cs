namespace PantryPress.Domain.Managers.Results;

/// <summary>What kind of expected failure an <see cref="Error"/> is. Hosts map each kind to one HTTP status.</summary>
public enum ErrorKind
{
    /// <summary>The input breaks a rule; <see cref="Error.Fields"/> says which fields.</summary>
    Validation,

    /// <summary>The request is well formed but cannot be applied as asked (a bad or expired link, a wrong code).</summary>
    Rejected,

    NotFound,

    /// <summary>The current state does not allow the change (already on, changed by someone else).</summary>
    Conflict,

    /// <summary>The caller is known but not allowed to do this.</summary>
    Forbidden,

    /// <summary>Too many attempts; the caller should wait before trying again.</summary>
    TooManyAttempts,

    /// <summary>What was asked for is there but cannot be answered for now (a site not open yet, or closed for a while).</summary>
    Unavailable,

    /// <summary>What was asked for is gone for good (a deleted site).</summary>
    Gone,

    /// <summary>
    /// What was sent is more than this route's content may be (a photo over its limit, declared or found while it is read;
    /// PP6.2). A body past the route's whole ceiling never reaches a facade: the edge refuses it first, with its own code.
    /// </summary>
    TooLarge,

    /// <summary>What was sent is not a kind of content this route takes, found from the content itself (PP6.2).</summary>
    UnsupportedContent,
}

/// <summary>
/// An expected failure returned by a facade (backend.md). <see cref="Code"/> is stable and machine-readable;
/// <see cref="Title"/> is plain language a blogger can read (api-contract.md). Neither ever carries personal data.
/// </summary>
public sealed record Error(ErrorKind Kind, string Code, string Title)
{
    /// <summary>Plain-language messages per field, for <see cref="ErrorKind.Validation"/> errors only.</summary>
    public IReadOnlyDictionary<string, string[]> Fields { get; init; } = new Dictionary<string, string[]>();

    /// <summary>
    /// How long to wait before trying again, for <see cref="ErrorKind.TooManyAttempts"/> and
    /// <see cref="ErrorKind.Unavailable"/>: hosts send it as <c>Retry-After</c>, so the plain title has a machine-readable
    /// half (PP1.12, SEO-007).
    /// </summary>
    public TimeSpan? RetryAfter { get; init; }

    /// <summary>The problem document's own members, which no extension may take (PP6.6).</summary>
    private static readonly string[] ReservedExtensions = ["type", "title", "status", "detail", "instance", "errors", "traceId", "code"];

    private readonly IReadOnlyDictionary<string, object> _extensions = new Dictionary<string, object>();

    /// <summary>
    /// More of the answer than a code and a title, when a caller needs it to act - such as where a photo that cannot be
    /// deleted is used (PP6.6). ApiService writes each one into the problem document under its name, beside <c>code</c>; the
    /// public site's host writes none, and no error it is given carries one. A name is camelCase - a lower-case ASCII letter,
    /// then ASCII letters and digits - and never <c>code</c>, <c>errors</c>, <c>traceId</c>, or one RFC 9457 defines, which
    /// is refused here, when the error is made. Ids, titles the caller may already read, and codes only: never personal
    /// data, never another site's.
    /// </summary>
    public IReadOnlyDictionary<string, object> Extensions
    {
        get => _extensions;
        init
        {
            ArgumentNullException.ThrowIfNull(value);
            foreach (var name in value.Keys)
            {
                if (name.Length == 0
                    || !char.IsAsciiLetterLower(name[0])
                    || !name.All(char.IsAsciiLetterOrDigit)
                    || ReservedExtensions.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    throw new ArgumentException($"'{name}' cannot name a problem's extension.", nameof(value));
                }
            }

            _extensions = value;
        }
    }

    public static Error Validation(IReadOnlyDictionary<string, string[]> fields) =>
        new(ErrorKind.Validation, "validation-failed", "Some of the details need another look.") { Fields = fields };
}
