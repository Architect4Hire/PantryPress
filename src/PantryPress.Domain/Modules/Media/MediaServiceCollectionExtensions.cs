using FluentValidation;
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
    /// (<see cref="AddMediaReferences"/>; PP6.1a) and uploading one to staging (<see cref="IMediaUploadFacade"/>; PP6.2).
    /// ApiService calls this. Staging writes through the host's blob client, which the host registers from its <c>blobs</c>
    /// reference; a host without one can still name photos, and fails only when an upload is made. An upload's save stages
    /// its scan's message (PP6.3), so the outbox comes too.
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
    /// photo's reading (<see cref="AddMediaNormalizing"/>; PP6.4), and a refusal's removal takes any normalized copy too.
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
        MagickPhotoNormalizer.EnsureConfigured();
        services.AddMediaReferences();
        services.AddOutbox();
        services.TryAddScoped<IMediaOriginals, AzureBlobMediaOriginals>();
        services.TryAddScoped<IMediaNormalized, AzureBlobMediaNormalized>();

        // One for the process: it reads one photo at a time, whichever delivery asks.
        services.TryAddSingleton<IPhotoNormalizer, MagickPhotoNormalizer>();
        services.TryAddScoped<MediaUnitOfWork>();
        services.TryAddScoped<MediaNormalizeDataLayer>();
        services.TryAddScoped<MediaNormalizeFacade>();
        services.AddOutboxHandler<MediaNormalizeDueMessage, MediaNormalizeDueHandler>();
        return services;
    }
}
