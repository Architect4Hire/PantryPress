using Microsoft.AspNetCore.Mvc;
using PantryPress.Domain.Modules.Media.Contracts;

namespace PantryPress.ApiService.Http;

/// <summary>
/// The problem document a refused photo delete answers with (MED-004; PP6.6): <c>photo-in-use</c>, and where the photo is
/// used. Declared for the admin document alone: the answer itself is written from the facade's error, whose extension
/// carries the same list under the same name (<see cref="MediaErrors.UsesExtension"/>).
/// </summary>
internal sealed class PhotoInUseProblem : ProblemDetails
{
    /// <summary>
    /// Every post that names the photo, most recently saved first: its id and title when the caller may open it, where in it
    /// the photo is named, and whether it is in the trash.
    /// </summary>
    public IReadOnlyList<PhotoUse> Uses { get; init; } = [];
}
