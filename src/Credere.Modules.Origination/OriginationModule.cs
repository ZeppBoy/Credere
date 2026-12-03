using Credere.Modules.Origination.Application;
using Credere.Modules.Origination.Application.Commands.AcceptTerms;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Application.Commands.SubmitApplication;
using Credere.Modules.Origination.Application.Commands.WithdrawApplication;
using Credere.Modules.Origination.Application.Queries.GetApplication;
using Credere.Modules.Origination.Application.Queries.ListApplications;
using Credere.Modules.Origination.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Credere.Modules.Origination;

/// <summary>
/// DI extension methods for the Origination module.
/// </summary>
public static class OriginationModuleExtensions
{
    /// <summary>The name of the connection string the module reads from the host's configuration.</summary>
    internal const string ConnectionStringName = "SqlServer";

    /// <summary>
    /// Registers the Origination module: its persistence, its handlers and the <see cref="IOriginationModule"/> facade.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The host configuration. It holds the <c>SqlServer</c> connection string.</param>
    /// <returns>The same collection.</returns>
    /// <remarks>
    /// The host registers an <c>NodaTime.IClock</c>, because <c>SystemClock.Instance</c> appears only in host
    /// composition (AGENTS.md section 5). The facade is a singleton that opens a scope for each call.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The configuration has no <c>SqlServer</c> connection string.</exception>
    public static IServiceCollection AddOriginationModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var connectionString = configuration.GetConnectionString(ConnectionStringName)
            ?? throw new InvalidOperationException(
                $"The configuration has no connection string named '{ConnectionStringName}' for the Origination module.");

        services.AddOriginationPersistence(connectionString);
        services.AddScoped<SubmitApplicationHandler>();
        services.AddScoped<DecideApplicationHandler>();
        services.AddScoped<AcceptTermsHandler>();
        services.AddScoped<WithdrawApplicationHandler>();
        services.AddScoped<GetApplicationHandler>();
        services.AddScoped<ListApplicationsHandler>();
        services.AddSingleton<IOriginationModule, OriginationFacade>();
        return services;
    }
}
