using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using PantryPress.Domain.Modules.Posts.Contracts;
using PantryPress.Domain.Modules.Posts.Validation;

namespace PantryPress.Domain.Modules.Posts;

public static class PostsServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Posts module (PP5). So far it holds the block document (PP5.2): its schema, the reader that checks a
    /// document as sent and the writer of its canonical form, both pure, and the validator the routes use at the facade
    /// edge - and the post's table (PP5.3), which the model picks up from its configuration. Its routes (PP5.6) come next.
    /// ApiService is the first host to call this.
    /// </summary>
    public static IServiceCollection AddPosts(this IServiceCollection services)
    {
        services.AddScoped<IValidator<BlockDocumentInput>, BlockDocumentInputValidator>();
        return services;
    }
}
