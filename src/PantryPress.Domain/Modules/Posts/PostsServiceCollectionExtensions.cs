using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Managers.Outbox;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.DataLayer;
using PantryPress.Domain.Modules.Posts.Facades;
using PantryPress.Domain.Modules.Posts.Repositories;
using PantryPress.Domain.Modules.Posts.Validation;

namespace PantryPress.Domain.Modules.Posts;

public static class PostsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Posts module (PP5). So far it holds the block document (PP5.2): its schema, the reader that checks a
    /// document as sent and the writer of its canonical form, both pure, and the validator the routes use at the facade
    /// edge; the post's table (PP5.3), which the model picks up from its configuration; a post's draft history
    /// (PP5.4) through <see cref="IPostRevisionsFacade"/>, on the request's site; and a site's categories and tags
    /// (PP5.5) through <see cref="IPostTermsFacade"/>, whose routes this host serves; and a site's posts as its members
    /// write them (PP5.6) through <see cref="IPostsFacade"/>, whose routes this host serves too - a put-back among them,
    /// which may take a new address when the old one was taken while the post was in the trash (PP5.21); and a post's publish
    /// readiness (POST-006; PP5.13) through <see cref="IPostReadinessFacade"/>, which asks Accounts whether the caller may
    /// publish and Recipes what its cards' recipes lack; and publishing and taking down (PP5.14) through
    /// <see cref="IPostPublishingFacade"/>, which freezes the cards' recipes through Recipes and stages the page build's
    /// messages through the outbox, which the host registers; a publish that moves a post also leaves a redirect from the
    /// address readers were last shown (POST-007; PP5.15); scheduling (PP5.16) through <see cref="IPostScheduleFacade"/>; and
    /// the review workflow (POST-010; PP5.17) through <see cref="IPostReviewFacade"/>, which with publishing and scheduling
    /// asks Sites whether the blog asks for review (<c>ISiteReviewPolicy</c>); and who a post may be by (PP5.19) through
    /// <see cref="IPostAuthorsFacade"/>, which asks Sites for the members (<c>ISiteActiveMembers</c>) and Accounts for their
    /// names (<c>IAccountNames</c>), as every post answered with does for its author. ApiService is the first host to call
    /// this.
    /// <para>
    /// The host also registers the Recipes module: the categories a new blog is offered are that module's own vocabulary
    /// words, asked for through its contract rather than copied (PP5.5), and a post's save asks it which of the recipes
    /// its cards name are the site's own (PP5.6). It registers the Media module too, which a save and a publish ask which of
    /// the photos a post names the site may use (<c>IMediaReferences</c>; PP6.1a), and which Posts answers in turn where the
    /// site's posts use a photo, before one is deleted (<see cref="IPhotoUses"/>; PP6.6).
    /// </para>
    /// </summary>
    public static IServiceCollection AddPosts(this IServiceCollection services)
    {
        services.AddScoped<IValidator<BlockDocumentInput>, BlockDocumentInputValidator>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IPhotoUses, PostPhotoUses>());
        services.AddScoped<PostRepository>();
        services.AddScoped<PostRevisionRepository>();
        services.AddScoped<PostsUnitOfWork>();
        services.AddScoped<PostCaller>();
        services.AddScoped<PostRecipeCards>();
        services.AddScoped<PostPhotos>();
        services.AddScoped<PostPhotoUseRepository>();
        services.AddScoped<PostPhotoUsesDataLayer>();
        services.AddScoped<PostRevisionsDataLayer>();
        services.AddScoped<IValidator<SaveDraftRevisionRequest>, SaveDraftRevisionRequestValidator>();
        services.AddScoped<IValidator<ListPostRevisionsRequest>, ListPostRevisionsRequestValidator>();
        services.AddScoped<IValidator<ComparePostRevisionsRequest>, ComparePostRevisionsRequestValidator>();
        services.AddScoped<IValidator<RestorePostRevisionRequest>, RestorePostRevisionRequestValidator>();
        services.AddScoped<IPostRevisionsFacade, PostRevisionsFacade>();
        services.AddScoped<PostTermRepository>();
        services.AddScoped<PostTermsDataLayer>();
        services.AddScoped<IValidator<ListPostTermsRequest>, ListPostTermsRequestValidator>();
        services.AddScoped<IValidator<CreatePostTermRequest>, CreatePostTermRequestValidator>();
        services.AddScoped<IValidator<UpdatePostTermRequest>, UpdatePostTermRequestValidator>();
        services.AddScoped<IValidator<AddSuggestedCategoriesRequest>, AddSuggestedCategoriesRequestValidator>();
        services.AddScoped<IPostTermsFacade, PostTermsFacade>();
        services.AddScoped<PostRedirectRepository>();
        services.AddScoped<PostsDataLayer>();
        services.AddScoped<PostDetailReader>();
        services.AddScoped<IValidator<ListPostAuthorsQuery>, ListPostAuthorsQueryValidator>();
        services.AddScoped<IPostAuthorsFacade, PostAuthorsFacade>();
        services.AddScoped<IValidator<PostContent>, PostContentValidator>();
        services.AddScoped<IValidator<UpdatePostRequest>, UpdatePostRequestValidator>();
        services.AddScoped<IValidator<ListPostsQuery>, ListPostsQueryValidator>();
        services.AddScoped<IValidator<RestorePostRequest>, RestorePostRequestValidator>();
        services.AddScoped<IPostsFacade, PostsFacade>();
        services.AddScoped<PostChecklist>();
        services.AddScoped<IPostReadinessFacade, PostReadinessFacade>();
        services.AddScoped<IValidator<PostPublishingRequest>, PostPublishingRequestValidator>();
        services.AddScoped<PostPublisher>();
        services.AddScoped<IPostPublishingFacade, PostPublishingFacade>();
        services.AddScoped<IValidator<SchedulePostRequest>, SchedulePostRequestValidator>();
        services.AddScoped<IPostScheduleFacade, PostScheduleFacade>();
        services.AddScoped<IValidator<ReturnPostRequest>, ReturnPostRequestValidator>();
        services.AddScoped<IPostReviewFacade, PostReviewFacade>();

        // IPostScheduledPublishing is the Worker's alone (AddPostsWorker): no route can name it, so the internal answer
        // a schedule's publish meets (PostPublisher.NotDue) can never reach a caller.
        return services;
    }

    /// <summary>
    /// What the Worker does for the Posts module (PP5.16): publish a post whose time has come, from the outbox, through the
    /// same publisher a publish now takes - and nothing else of the module, so the Worker carries no route's validators or
    /// facades. The host also registers <c>PantryPressDbContext</c>, the clock, the outbox dispatcher, and the four things
    /// a publish asks of other modules through their contracts: Recipes' publishing (the freeze and readiness), Accounts'
    /// publishing eligibility (ACCT-001), Sites' membership and review policy (PP5.17), and Media's references (PP6.1a),
    /// each the narrow registration its module offers.
    /// </summary>
    public static IServiceCollection AddPostsWorker(this IServiceCollection services)
    {
        services.AddOutbox();
        services.TryAddScoped<PostRepository>();
        services.TryAddScoped<PostRevisionRepository>();
        services.TryAddScoped<PostTermRepository>();
        services.TryAddScoped<PostRedirectRepository>();
        services.TryAddScoped<PostsUnitOfWork>();
        services.TryAddScoped<PostsDataLayer>();
        services.TryAddScoped<PostPhotoUseRepository>();
        services.TryAddScoped<PostPhotoUsesDataLayer>();
        services.TryAddScoped<PostPhotos>();
        services.TryAddScoped<PostChecklist>();
        services.TryAddScoped<PostPublisher>();
        services.TryAddScoped<IPostScheduledPublishing, PostScheduledPublishingFacade>();
        services.AddOutboxHandler<PostScheduleDueMessage, PostScheduleDueHandler>();
        return services;
    }
}
