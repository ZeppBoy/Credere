using Credere.Api.Auth.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Credere.Api.Auth.LocalIssuer;

/// <summary>
/// Development only. Migrates the identity schema and registers the confidential client with its redirect URIs,
/// its allowed flows and the scopes (ADR-0014, D1). The client secret is rewritten on every start so that a
/// rotated secret takes effect.
/// </summary>
internal sealed class LocalIssuerSeeder(IServiceScopeFactory scopes, IOptions<AuthenticationOptions> options) : IHostedService
{
    internal static readonly string[] PlatformScopes = [Scopes.OpenId, Scopes.Profile, Scopes.OfflineAccess];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var issuer = options.Value.LocalIssuer;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        await db.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);

        var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        var descriptor = Describe(issuer);
        var existing = await manager.FindByClientIdAsync(issuer.ClientId, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            await manager.CreateAsync(descriptor, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await manager.UpdateAsync(existing, descriptor, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static OpenIddictApplicationDescriptor Describe(LocalIssuerOptions issuer)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = issuer.ClientId,
            ClientSecret = issuer.ClientSecret,
            ClientType = ClientTypes.Confidential,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = "Credere banker workbench",
            Permissions =
            {
                Permissions.Endpoints.Authorization,
                Permissions.Endpoints.Token,
                Permissions.Endpoints.EndSession,
                Permissions.GrantTypes.AuthorizationCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code,
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange },
        };

        foreach (var scope in PlatformScopes.Concat(CredereScopes.All))
        {
            descriptor.Permissions.Add(Permissions.Prefixes.Scope + scope);
        }

        foreach (var uri in issuer.RedirectUris)
        {
            descriptor.RedirectUris.Add(new Uri(uri, UriKind.Absolute));
        }

        foreach (var uri in issuer.PostLogoutRedirectUris)
        {
            descriptor.PostLogoutRedirectUris.Add(new Uri(uri, UriKind.Absolute));
        }

        return descriptor;
    }
}
