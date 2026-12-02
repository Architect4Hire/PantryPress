using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Modules.Media.Contracts;
using PantryPress.Domain.Modules.Media.DataLayer;
using PantryPress.Domain.Modules.Media.Facades;
using PantryPress.Domain.Modules.Media.Gateways;
using PantryPress.Domain.Modules.Media.Repositories;
using PantryPress.Domain.Modules.Media.Validation;

namespace PantryPress.Domain.Modules.Media;

public static class MediaServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Media module (PP6) for the host that serves its routes: which of a site's photos may be named
    /// (<see cref="AddMediaReferences"/>; PP6.1a) and uploading one to staging (<see cref="IMediaUploadFacade"/>; PP6.2).
    /// ApiService calls this. Staging writes through the host's blob client, which the host registers from its <c>blobs</c>
    /// reference; a host without one can still name photos, and fails only when an upload is made.
    /// </summary>
    public static IServiceCollection AddMedia(this IServiceCollection services)
    {
        services.AddMediaReferences();
        services.TryAddScoped<IValidator<MediaUploadRequest>, MediaUploadRequestValidator>();
        services.TryAddScoped<IMediaStaging, AzureBlobMediaStaging>();
        services.TryAddScoped<MediaUnitOfWork>();
        services.TryAddScoped<MediaUploadDataLayer>();
        services.TryAddScoped<IMediaUploadFacade, MediaUploadFacade>();
        return services;
    }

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
