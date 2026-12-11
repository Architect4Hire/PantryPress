using Microsoft.Extensions.DependencyInjection;

namespace PantryPress.Domain.Modules.Rendering;

public static class RenderingServiceCollectionExtensions
{
    /// <summary>
    /// Registers the Rendering module (PP7): page data built from published revisions and site settings (ARCH-004) under a
    /// version named by what it was built from (ARCH-006). PP7.1 adds only that identity, which is pure and needs nothing
    /// registered; the build (PP7.11), the live pointer (PP7.12), and the read path (PP7.13) register here as they come.
    /// </summary>
    public static IServiceCollection AddRendering(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services;
    }
}
