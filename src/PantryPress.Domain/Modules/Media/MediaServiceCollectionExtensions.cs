using FluentValidation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PantryPress.Domain.Managers.Audit;
using PantryPress.Domain.Managers.Outbox;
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
    /// (<see cref="AddMediaReferences"/>; PP6.1a), uploading one to staging (<see cref="IMediaUploadFacade"/>; PP6.2), and the
    /// library - listing, reading, changing, and deleting one (<see cref="IMediaLibraryFacade"/>; PP6.6), and showing one
    /// (<see cref="IMediaPreviewFacade"/>; PP6.9a) - and how much of its storage a site uses
    /// (<see cref="IMediaStorageFacade"/>; PP6.8), against an allowance bound from
    /// <see cref="MediaQuotaOptions.Section"/> of the host's configuration and checked when the host starts. ApiService calls
    /// this. Staging writes through the host's blob client, which the host registers from its <c>blobs</c> reference; a host
    /// without one can still name photos, and fails only when an upload is made. An upload's save stages its scan's message
    /// (PP6.3), and a delete's its files' removal, so the outbox comes too.
    /// <para>
    /// The library asks the caller's role of Sites, and where a photo is used of every module that names photos
    /// (<see cref="IPhotoUses"/>): the host registers those modules too, and a delete in a host where none answers is refused
    /// as a bug rather than decided as a photo used nowhere.
    /// </para>
    /// </summary>
    public static IServiceCollection AddMedia(this IServiceCollection services)
    {
        services.AddMediaReferences();
        services.AddOutbox();
        services.TryAddScoped<IValidator<MediaUploadRequest>, MediaUploadRequestValidator>();
        services.TryAddScoped<IMediaStaging, AzureBlobMediaStaging>();
        services.TryAddScoped<MediaUnitOfWork>();
        services.TryAddScoped<MediaUploadDataLayer>();
        services.TryAddScoped<IMediaUploadFacade, MediaUploadFacade>();
        services.AddOptions<MediaQuotaOptions>()
            .BindConfiguration(MediaQuotaOptions.Section)
            .Validate(o => o.SiteBytes > 0, "Media:Quota:SiteBytes must be positive.")
            .ValidateOnStart();
        services.TryAddScoped<IMediaStorageAllowance, ConfiguredMediaStorageAllowance>();
        services.TryAddScoped<IMediaStorageFacade, MediaStorageFacade>();
        services.TryAddScoped<IValidator<ListMediaQuery>, ListMediaQueryValidator>();
        services.TryAddScoped<IValidator<UpdateMediaPhotoRequest>, UpdateMediaPhotoRequestValidator>();
        services.TryAddScoped<MediaLibraryDataLayer>();
        services.TryAddScoped<IMediaLibraryFacade, MediaLibraryFacade>();

        // The library's preview (PP6.9a) reads one file readers are sent, so this host reads the public store too.
        services.TryAddScoped<IMediaPublic, AzureBlobMediaPublic>();
        services.TryAddScoped<MediaPreviewDataLayer>();
        services.TryAddScoped<IMediaPreviewFacade, MediaPreviewFacade>();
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

    /// <summary>
    /// The malware scanning gate (MED-001, PSEC-006; PP6.3), for the Worker alone: an uploaded photo's scan is looked for from
    /// the outbox, and a refused photo's files are removed from it. The staged file, the originals, and the scan's result all
    /// go through the host's blob client, which the host registers from its <c>blobs</c> reference. An acceptance stages its
    /// photo's reading (<see cref="AddMediaNormalizing"/>; PP6.4), and a refusal's removal takes any normalized copy and
    /// anything kept for readers (PP6.5) too. A deleted photo's files are removed here as well (PP6.6), since this is the one
    /// registration holding every store.
    /// </summary>
    /// <param name="useDevelopmentScanner">
    /// True on a developer's machine alone, where no Defender scans Azurite: <see cref="DevelopmentMediaScanVerdicts"/> stands
    /// in for it. Anywhere else the result is Defender's (<see cref="DefenderMediaScanVerdicts"/>), and the stand-in is never
    /// registered, so nothing deployed can pass a file without the real scan.
    /// </param>
    public static IServiceCollection AddMediaScanning(this IServiceCollection services, bool useDevelopmentScanner)
    {
        services.AddMediaReferences();
        services.AddOutbox();
        services.AddAuditLog();
        services.TryAddScoped<IMediaStaging, AzureBlobMediaStaging>();
        services.TryAddScoped<IMediaOriginals, AzureBlobMediaOriginals>();
        services.TryAddScoped<IMediaNormalized, AzureBlobMediaNormalized>();
        services.TryAddScoped<IMediaPublic, AzureBlobMediaPublic>();
        if (useDevelopmentScanner)
        {
            services.TryAddScoped<IMediaScanVerdicts, DevelopmentMediaScanVerdicts>();
        }
        else
        {
            services.TryAddScoped<IMediaScanVerdicts, DefenderMediaScanVerdicts>();
        }

        services.TryAddScoped<MediaUnitOfWork>();
        services.TryAddScoped<MediaScanDataLayer>();
        services.TryAddScoped<MediaScanFacade>();
        services.AddOutboxHandler<MediaScanDueMessage, MediaScanDueHandler>();
        services.AddOutboxHandler<MediaFileRemovalMessage, MediaFileRemovalHandler>();
        services.AddOutboxHandler<MediaPhotoDeletedMessage, MediaPhotoDeletedHandler>();
        return services;
    }

    /// <summary>
    /// Reading an accepted photo into its normalized copy (MED-001, MED-002; PP6.4), for the Worker alone, from the outbox
    /// message its acceptance staged. The original and the copy go through the host's blob client.
    /// <para>
    /// Registering it loads the photo reader's security policy there and then, and proves it holds
    /// (<see cref="MagickPhotoNormalizer.EnsureConfigured"/>): the policy is in force only when loaded before anything else
    /// touches the image library, so it is loaded as the host is composed, and a host where it would not hold refuses to start.
    /// </para>
    /// </summary>
    public static IServiceCollection AddMediaNormalizing(this IServiceCollection services)
    {
        services.AddMediaReferences();
        services.AddOutbox();
        services.TryAddScoped<IMediaOriginals, AzureBlobMediaOriginals>();
        services.TryAddScoped<IMediaNormalized, AzureBlobMediaNormalized>();
        services.AddPhotoLibrary();
        services.TryAddScoped<MediaUnitOfWork>();
        services.TryAddScoped<MediaNormalizeDataLayer>();
        services.TryAddScoped<MediaNormalizeFacade>();
        services.AddOutboxHandler<MediaNormalizeDueMessage, MediaNormalizeDueHandler>();
        return services;
    }

    /// <summary>
    /// Making the files readers are sent of a ready photo (MED-002, RND-006; PP6.5), for the Worker alone, from the outbox
    /// message that photo's reading staged. The normalized copy and the files go through the host's blob client.
    /// <para>
    /// Registering it loads the image library's security policy there and then, as reading does
    /// (<see cref="AddMediaNormalizing"/>), and proves that every shape readers are sent can be written by this build - so a
    /// host that could make no files refuses to start rather than poison a message for every photo.
    /// </para>
    /// </summary>
    public static IServiceCollection AddMediaDerivatives(this IServiceCollection services)
    {
        services.AddMediaReferences();
        services.AddOutbox();
        services.TryAddScoped<IMediaNormalized, AzureBlobMediaNormalized>();
        services.TryAddScoped<IMediaPublic, AzureBlobMediaPublic>();
        services.AddPhotoLibrary();
        services.TryAddScoped<MediaUnitOfWork>();
        services.TryAddScoped<MediaDerivativesDataLayer>();
        services.TryAddScoped<MediaDerivativesFacade>();
        services.AddOutboxHandler<MediaDerivativesDueMessage, MediaDerivativesDueHandler>();
        return services;
    }

    /// <summary>
    /// The sweep of what readers are sent (MED-004; PP6.7), for the Worker alone, from the messages a focal point's move and a
    /// photo's delete stage, and its own for what was not yet due. Through the host's blob client. It is bound from
    /// <see cref="MediaSweepOptions.Section"/> and runs in dry run unless that section sets <c>Remove</c>: it reports what it
    /// would remove, and removes nothing.
    /// </summary>
    public static IServiceCollection AddMediaSweep(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddMediaReferences();
        services.AddOutbox();
        services.AddMetrics();
        services.AddOptions<MediaSweepOptions>().Bind(configuration);
        services.TryAddScoped<IMediaPublic, AzureBlobMediaPublic>();
        services.TryAddScoped<MediaUnitOfWork>();
        services.TryAddScoped<MediaSweepDataLayer>();
        services.TryAddScoped<MediaSweepFacade>();
        services.TryAddSingleton<MediaSweepMetrics>();
        services.AddOutboxHandler<MediaSweepDueMessage, MediaSweepDueHandler>();
        return services;
    }

    /// <summary>
    /// The one image library in a process, behind both the interfaces it answers - reading an original into its normalized
    /// copy (PP6.4) and making what readers are sent (PP6.5). One instance, registered as itself and reached through each
    /// interface, because the gate that holds it to one photo at a time is the instance's own: two would hold two photos'
    /// pixels. Its security policy is loaded as the host is composed, because the library ignores one loaded after anything
    /// else has touched it, and a host where it would not hold refuses to start
    /// (<see cref="MagickPhotoNormalizer.EnsureConfigured"/>).
    /// </summary>
    private static IServiceCollection AddPhotoLibrary(this IServiceCollection services)
    {
        MagickPhotoNormalizer.EnsureConfigured();
        services.TryAddSingleton<MagickPhotoNormalizer>();
        services.TryAddSingleton<IPhotoNormalizer>(provider => provider.GetRequiredService<MagickPhotoNormalizer>());
        services.TryAddSingleton<IPhotoDerivatives>(provider => provider.GetRequiredService<MagickPhotoNormalizer>());
        return services;
    }
}
