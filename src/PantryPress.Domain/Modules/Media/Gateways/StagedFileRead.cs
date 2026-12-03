namespace PantryPress.Domain.Modules.Media.Gateways;

/// <summary>What opening a staged file found (PP6.3).</summary>
internal enum StagedFileState
{
    /// <summary>It is there, and open.</summary>
    Opened,

    /// <summary>There is no such file.</summary>
    Missing,

    /// <summary>It is there, but not the version asked for: it was written again since.</summary>
    Changed,
}

/// <summary>
/// A staged file opened for reading, or why it was not (PP6.3). <see cref="Content"/> and <see cref="Version"/> are set exactly
/// when it is <see cref="StagedFileState.Opened"/>; the caller disposes the content.
/// </summary>
internal sealed record StagedFileRead(StagedFileState State, Stream? Content = null, string? Version = null)
{
    public static StagedFileRead Missing { get; } = new(StagedFileState.Missing);

    public static StagedFileRead Changed { get; } = new(StagedFileState.Changed);

    public static StagedFileRead Opened(Stream content, string version) => new(StagedFileState.Opened, content, version);
}
