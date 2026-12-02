using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;
using PantryPress.Domain.Modules.Media.Facades;
using PantryPress.Domain.Modules.Media.Repositories;

namespace PantryPress.Domain.Modules.Media;

public static class MediaServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Media module (PP6) for the host that will serve its routes. So far it holds a site's photos as rows
    /// (PP6.1), which the model picks up from their configuration, and answers which of them may be named
    /// (<see cref="AddMediaReferences"/>; PP6.1a). ApiService calls this.
    /// </summary>
    public static IServiceCollection AddMedia(this IServiceCollection services) => services.AddMediaReferences();

    /// <summary>
    /// What a post's save and publish ask of Media and nothing more (PP6.1a): which photos the entered site may use
    /// (<see cref="IMediaReferences"/>). For the Worker, which publishes a post whose time has come and has no media route.
    /// The host also registers <c>PantryPressDbContext</c>. Each is a TryAdd, so a host that also calls
    /// <see cref="AddMedia"/> adds nothing more.
    /// </summary>
    public static IServiceCollection AddMediaReferences(this IServiceCollection services)
    {
        services.TryAddScoped<MediaAssetRepository>();
        services.TryAddScoped<MediaDataLayer>();
        services.TryAddScoped<IMediaReferences, MediaReferencesFacade>();
        return services;
    }
}
