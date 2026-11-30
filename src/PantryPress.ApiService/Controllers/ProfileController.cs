using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PantryPress.ApiService.Hosting;
using PantryPress.ApiService.Http;
using PantryPress.Domain.Modules.Accounts.Contracts;

namespace PantryPress.ApiService.Controllers;

/// <summary>
/// What the signed-in account is called on what it writes (POST-004; PP5.19a): its own profile, and nobody else's.
/// </summary>
[Route(ApiSurfaces.AdminV1Route + "/account/profile")]
[Authorize]
[EnableRateLimiting(ApiRateLimits.SignedInAccount)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized, ApiProblems.ContentType)]
[ProducesResponseType<ProblemDetails>(
    StatusCodes.Status404NotFound,
    ApiProblems.ContentType,
    Description = "account-not-found: the account was closed as this request ran.")]
public sealed class ProfileController(IAccountProfileFacade profile) : ApiControllerBase
{
    /// <summary>The signed-in account's profile: the name on what it writes, or null until one is set.</summary>
    [HttpGet]
    [ProducesResponseType<AccountProfile>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        User.TryGetAccountId(out var account)
            ? OkOr(await profile.GetAsync(account, cancellationToken))
            : Challenge();

    /// <summary>Replaces the signed-in account's profile, and answers with it as it now stands.</summary>
    [HttpPut]
    [EndpointDescription(
        "The name is the account's own, the same on every blog it writes for, and is kept exactly as sent. It is what the "
        + "posts the account is the author of are named by, the ones already written included. Send null, or leave it out, "
        + "to have no name. Safe to retry: setting the name the account already has changes nothing and answers 200 again, "
        + "and a retry sent after another change sets this name once more. It takes no Idempotency-Key, so the name is in no "
        + "stored answer of its own. It ends no session.")]
    [ProducesResponseType<AccountProfile>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(
        StatusCodes.Status400BadRequest,
        ApiProblems.ContentType,
        Description = "validation-failed: displayName is longer than 100 characters, has nothing in it to see, or holds a "
            + "line break, a control character, a mark that turns text around, or half of a surrogate pair; errors names it.")]
    [ProducesResponseType<ProblemDetails>(
        StatusCodes.Status409Conflict,
        ApiProblems.ContentType,
        Description = "changed-elsewhere: the account was changed at the same moment, and the name was not set; send it again.")]
    public async Task<IActionResult> Set(SetAccountProfileRequest request, CancellationToken cancellationToken) =>
        User.TryGetAccountId(out var account)
            ? OkOr(await profile.SetAsync(account, request, cancellationToken))
            : Challenge();
}
