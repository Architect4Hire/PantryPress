using FluentValidation;
using FluentValidation.Results;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;

namespace PantryPress.Domain.Modules.Posts.Validation;

/// <summary>
/// A block document at the facade edge (POST-001; PP5.2): every rule <see cref="BlockDocumentReader"/> holds, each failure
/// at its own JSON path. A request that carries a document among other fields checks it with <see cref="Check"/> under its
/// own prefix (<c>body.</c>), as recipes do.
/// </summary>
internal sealed class BlockDocumentInputValidator : AbstractValidator<BlockDocumentInput>
{
    public BlockDocumentInputValidator() =>
        RuleFor(d => d).Custom((document, context) => Check(document, string.Empty, context.AddFailure));

    public static void Check(BlockDocumentInput document, string prefix, Action<ValidationFailure> addFailure) =>
        BlockDocumentReader.Read(document, prefix, (path, message) => addFailure(new ValidationFailure(path, message)));
}
