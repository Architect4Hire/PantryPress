namespace PantryPress.Domain.Modules.Media.Business;

/// <summary>What making a photo's files came to (PP6.5).</summary>
internal enum PhotoRenderStep
{
    /// <summary>Made; <see cref="PhotoRendering.Variants"/> holds one for each that was wanted.</summary>
    Rendered,

    /// <summary>The normalized copy is not a copy that can be read: not one of its two shapes, damaged, or cut short.</summary>
    Unreadable,

    /// <summary>It claims more pixels, or a longer side, than may be read (<see cref="PhotoNormalizing.Fits"/>).</summary>
    TooManyPixels,

    /// <summary>
    /// It is more bytes than a copy may be read at (<see cref="Contracts.MediaLimits.MaxNormalizedBytes"/>). Told apart from
    /// the pixels, because it is the one of the two an operator can do something about.
    /// </summary>
    TooManyBytes,

    /// <summary>
    /// It is not the size the photo is recorded at, so the plan is not its own. Nothing is made rather than every file being
    /// stretched to a shape the photo never had.
    /// </summary>
    NotTheSizeRecorded,
}

/// <summary>One file made, with the bytes to keep (PP6.5).</summary>
internal sealed record RenderedDerivative(DerivativeVariant Variant, byte[] Content);

/// <summary>
/// A rendering's step, and the files when it made them (PP6.5). <see cref="Variants"/> is set exactly when it rendered.
/// Here beside the rules rather than with the gateway that fills it, as a reading's own answer is
/// (<see cref="PhotoNormalization"/>), so a facade can read what came back without naming a gateway (backend.md's seam).
/// </summary>
internal sealed record PhotoRendering(PhotoRenderStep Step, IReadOnlyList<RenderedDerivative>? Variants = null)
{
    public static PhotoRendering Unreadable { get; } = new(PhotoRenderStep.Unreadable);

    public static PhotoRendering TooManyPixels { get; } = new(PhotoRenderStep.TooManyPixels);

    public static PhotoRendering TooManyBytes { get; } = new(PhotoRenderStep.TooManyBytes);

    public static PhotoRendering NotTheSizeRecorded { get; } = new(PhotoRenderStep.NotTheSizeRecorded);
}
