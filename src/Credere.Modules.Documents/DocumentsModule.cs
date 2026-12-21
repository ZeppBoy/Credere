using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Credere.Modules.Documents;

/// <summary>DI extension methods for the Documents module.</summary>
public static class DocumentsModuleExtensions
{
    /// <summary>Registers the Documents module's services. Registration follows the handlers in M3-03.</summary>
    public static IServiceCollection AddDocumentsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        return services;
    }
}
