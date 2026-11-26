using FluentValidation;
using PantryPress.Domain.Managers.Results;
using PantryPress.Domain.Managers.Time;
using PantryPress.Domain.Managers.Validation;
using PantryPress.Domain.Modules.Posts.Business;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.Domain.Modules.Posts.Validation;
using PantryPress.Domain.Modules.Recipes.Contracts;

namespace PantryPress.Domain.Modules.Posts.Facades;

/// <inheritdoc cref="IPostTermsFacade"/>
/// <remarks>
/// Every call works on the site the route's policy entered (tenancy.md rule 4); who may make a change is the route's
/// policy to decide, because a shelf is the site's, never one member's. One word is one row, so no call takes a lock: the
/// word's row version is the last word on two edits at once, and the unique slug index on two words racing for one
/// address - the database is asked again rather than read for error numbers, so its message never reaches a caller. Each
/// id a call mints is minted before its save, so a save run again after a commit that landed meets its own row rather
/// than adding another; an add from the starter offer mints fresh ids for each of its attempts, because an attempt that
/// was refused saved nothing.
/// <para>
/// Nothing here is audited or sent through the outbox: arranging a site's shelves changes nothing a reader sees until page
/// data is rebuilt (PP-D04), which PP8 does after a publish. Nothing here is gated either, so no entitlement is asked.
/// </para>
/// </remarks>
internal sealed class PostTermsFacade(
    IValidator<ListPostTermsRequest> listValidator,
    IValidator<CreatePostTermRequest> createValidator,
    IValidator<UpdatePostTermRequest> updateValidator,
    IValidator<AddSuggestedCategoriesRequest> addValidator,
    PostTermsDataLayer data,
    IRecipesFacade recipes,
    IClock clock) : IPostTermsFacade
{
    /// <summary>How many times an add from the offer may meet another request taking one of its addresses first.</summary>
    private const int Attempts = 3;

    public async Task<Result<PostTermPage>> ListAsync(
        PostTermKind kind,
        ListPostTermsRequest request,
        CancellationToken cancellationToken)
    {
        if (await listValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        PostTermPosition? after = null;
        if (request.Cursor is not null)
        {
            // The validator reads it first, so anything here is a bug, not a caller's mistake.
            after = PostTermCursor.TryRead(request.Cursor, out var position)
                ? position
                : throw new InvalidOperationException("A cursor the validator accepted was not read.");
        }

        var limit = request.Limit ?? PostTermCursor.DefaultLimit;

        // One more than asked for, so the answer knows whether there is another page without counting every word.
        var page = await data.ListAsync(kind, after, limit + 1, cancellationToken);
        var more = page.Count > limit;
        var items = more ? page.Take(limit).ToList() : page;
        return new PostTermPage(
            [.. items.Select(Detail)],
            more ? PostTermCursor.After(new PostTermPosition(items[^1].Name, items[^1].Id)) : null);
    }

    public async Task<Result<PostTermDetail>> GetAsync(
        PostTermKind kind,
        PostTermId term,
        CancellationToken cancellationToken) =>
        await data.FindAsync(kind, term, cancellationToken) is { } row ? Detail(row) : PostErrors.NotFound(kind);

    public async Task<Result<PostTermDetail>> CreateAsync(
        PostTermKind kind,
        CreatePostTermRequest request,
        CancellationToken cancellationToken)
    {
        if (await createValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var name = request.Name!;
        if (request.Slug is not { } chosen)
        {
            // Derived from the name, so a blogger types one thing. A name with nothing a web address can hold is asked
            // for an address of its own rather than given one nobody meant.
            if (!PostTermSlugs.TryDerive(name, out chosen))
            {
                return Error.Validation(new Dictionary<string, string[]>
                {
                    [PostTermSlugs.Field] = [PostTermSlugs.UnreadableNameMessage],
                });
            }
        }

        // Asked before the save so the answer is the friendly one; the unique index is still what decides, because
        // another request may take the address between the two.
        if (await data.SlugHeldAsync(kind, chosen, except: null, cancellationToken))
        {
            return PostErrors.SlugTaken(kind);
        }

        var term = PostTermRules.New(new PostTermId(Guid.NewGuid()), kind, name, chosen, request.Description, clock.UtcNow);
        data.StageNew(term);
        return await data.SaveNewAsync(kind, [term], cancellationToken) switch
        {
            PostTermSaveOutcome.Saved => Detail(term),
            PostTermSaveOutcome.SlugTaken => PostErrors.SlugTaken(kind),
            var outcome => throw new InvalidOperationException($"A new word cannot be {outcome}."),
        };
    }

    public async Task<Result<PostTermDetail>> UpdateAsync(
        PostTermKind kind,
        PostTermId term,
        UpdatePostTermRequest request,
        CancellationToken cancellationToken)
    {
        if (await updateValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (!PostVersion.TryRead(request.Version, out var expected))
        {
            throw new InvalidOperationException("A version the validator accepted was not read.");
        }

        if (await data.FindTrackedAsync(kind, term, cancellationToken) is not { } row)
        {
            return PostErrors.NotFound(kind);
        }

        if (!PostVersion.IsCurrent(expected, row.Version))
        {
            return PostErrors.Changed(kind);
        }

        if (request.Slug is { } moved && !string.Equals(row.Slug, moved, StringComparison.Ordinal)
            && await data.SlugHeldAsync(kind, moved, except: term, cancellationToken))
        {
            return PostErrors.SlugTaken(kind);
        }

        // A change that is no change writes nothing, so a repeated save neither moves the version nor the time.
        if (!PostTermRules.Apply(row, request.Name!, request.Slug, request.Description, clock.UtcNow))
        {
            return Detail(row);
        }

        return await data.SaveChangeAsync(kind, row, removal: false, cancellationToken) switch
        {
            PostTermSaveOutcome.Saved => Detail(row),
            PostTermSaveOutcome.SlugTaken => PostErrors.SlugTaken(kind),
            PostTermSaveOutcome.Changed => PostErrors.Changed(kind),
            _ => PostErrors.NotFound(kind),
        };
    }

    public async Task<Result<PostTermRemoved>> DeleteAsync(
        PostTermKind kind,
        PostTermId term,
        CancellationToken cancellationToken)
    {
        if (await data.FindTrackedAsync(kind, term, cancellationToken) is not { } row)
        {
            return PostErrors.NotFound(kind);
        }

        // Counted before the removal, which takes the rows with it: a post filed under the word at this instant, and so
        // what the blogger is told the removal came to.
        var posts = await data.CountPostsAsync(term, cancellationToken);
        data.StageRemoved(row);
        return await data.SaveChangeAsync(kind, row, removal: true, cancellationToken) switch
        {
            PostTermSaveOutcome.Saved => new PostTermRemoved(posts),
            PostTermSaveOutcome.Changed => PostErrors.Changed(kind),
            var outcome => throw new InvalidOperationException($"A removal cannot be {outcome}."),
        };
    }

    public async Task<Result<PostCategorySuggestions>> GetCategorySuggestionsAsync(CancellationToken cancellationToken)
    {
        var vocabulary = recipes.GetVocabulary();
        var held = await data.HeldSlugsAsync(
            PostTermKind.Category,
            [.. StarterCategories.Words(vocabulary).Select(word => word.Slug)],
            cancellationToken);
        return new PostCategorySuggestions(StarterCategories.Offer(vocabulary, held.ToHashSet(StringComparer.Ordinal)));
    }

    public async Task<Result<PostCategoriesAdded>> AddSuggestedCategoriesAsync(
        AddSuggestedCategoriesRequest request,
        CancellationToken cancellationToken)
    {
        if (await addValidator.CheckAsync(request, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var asked = request.Slugs!.Select(slug => slug!).ToHashSet(StringComparer.Ordinal);
        var offered = StarterCategories.Words(recipes.GetVocabulary());
        if (asked.Count != offered.Count(word => asked.Contains(word.Slug)))
        {
            return Error.Validation(new Dictionary<string, string[]>
            {
                [PostTermMessages.SlugsField] = [PostTermMessages.ChooseFromTheList],
            });
        }

        // Each attempt reads what the site holds now and adds the rest in one save. A request that took one of these
        // addresses first makes the save fail; the next attempt then sees that word as one the site holds, which is what
        // the caller asked for, so asking twice adds nothing the second time.
        for (var attempt = 1; ; attempt++)
        {
            var held = (await data.HeldSlugsAsync(PostTermKind.Category, [.. asked], cancellationToken))
                .ToHashSet(StringComparer.Ordinal);

            // In the offer's own order, so what was added reads as the list the blogger ticked, not as a dictionary's.
            var wanted = offered.Where(word => asked.Contains(word.Slug)).ToList();
            var missing = wanted.Where(word => !held.Contains(word.Slug)).ToList();
            var alreadyHeld = wanted.Where(word => held.Contains(word.Slug)).Select(word => word.Slug).ToList();
            if (missing.Count == 0)
            {
                return new PostCategoriesAdded([], alreadyHeld);
            }

            var now = clock.UtcNow;
            var staged = missing
                .Select(word => PostTermRules.New(
                    new PostTermId(Guid.NewGuid()),
                    PostTermKind.Category,
                    word.Name,
                    word.Slug,
                    description: null,
                    now))
                .ToList();
            foreach (var term in staged)
            {
                data.StageNew(term);
            }

            var outcome = await data.SaveNewAsync(PostTermKind.Category, staged, cancellationToken);
            if (outcome is PostTermSaveOutcome.Saved)
            {
                return new PostCategoriesAdded([.. staged.Select(Detail)], alreadyHeld);
            }

            if (outcome is not PostTermSaveOutcome.SlugTaken)
            {
                throw new InvalidOperationException($"A new category cannot be {outcome}.");
            }

            if (attempt == Attempts)
            {
                return PostErrors.CategorySlugTaken;
            }
        }
    }

    private static PostTermDetail Detail(PostTerm term) => new(
        term.Id.Value,
        PostVersion.Write(term.Version),
        term.Kind,
        term.Name,
        term.Slug,
        term.Description,
        term.CreatedAt,
        term.UpdatedAt);
}
