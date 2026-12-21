namespace Credere.Api.Composition;

/// <summary>Authentication and authorization composition for the API host.</summary>
public static class AuthenticationExtensions
{
    /// <summary>
    /// Registers JWT bearer validation, the scope policies and, in development only, the OpenIddict issuer
    /// (ADR-0014).
    /// </summary>
    /// <remarks>Planned (M3-05). The method is empty until then so that <c>Program.cs</c> is edited only once.</remarks>
    /// <param name="services">The service collection to register into.</param>
    /// <param name="configuration">The host configuration, which carries the <c>Authentication</c> section.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddCredereAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        return services;
    }
}
