namespace Credere.Api.Composition;

/// <summary>Committed-event delivery composition for the API host.</summary>
public static class EventDeliveryExtensions
{
    /// <summary>
    /// Registers the host-owned delivery of committed outbox events to the document handlers
    /// (ADR-0013).
    /// </summary>
    /// <remarks>Planned (M3-04). The method is empty until then so that <c>Program.cs</c> is edited only once.</remarks>
    /// <param name="services">The service collection to register into.</param>
    /// <param name="configuration">The host configuration.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddCredereEventDelivery(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        return services;
    }
}
