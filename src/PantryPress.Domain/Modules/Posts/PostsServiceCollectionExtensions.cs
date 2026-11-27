using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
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
    /// write them (PP5.6) through <see cref="IPostsFacade"/>, whose routes this host serves too.
    /// ApiService is the first host to call this.
    /// <para>
    /// The host also registers the Recipes module: the categories a new blog is offered are that module's own vocabulary
    /// words, asked for through its contract rather than copied (PP5.5), and a post's save asks it which of the recipes
    /// its cards name are the site's own (PP5.6).
    /// </para>
    /// </summary>
    public static IServiceCollection AddPosts(this IServiceCollection services)
    {
        services.AddScoped<IValidator<BlockDocumentInput>, BlockDocumentInputValidator>();
        services.AddScoped<PostRepository>();
        services.AddScoped<PostRevisionRepository>();
        services.AddScoped<PostsUnitOfWork>();
        services.AddScoped<PostCaller>();
        services.AddScoped<PostRecipeCards>();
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
        services.AddScoped<PostsDataLayer>();
        services.AddScoped<IValidator<PostContent>, PostContentValidator>();
        services.AddScoped<IValidator<UpdatePostRequest>, UpdatePostRequestValidator>();
        services.AddScoped<IValidator<ListPostsQuery>, ListPostsQueryValidator>();
        services.AddScoped<IPostsFacade, PostsFacade>();
        return services;
    }
}
