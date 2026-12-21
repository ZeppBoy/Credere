using Credere.Api.Auth.LocalIssuer;
using Credere.Api.Auth.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Credere.Api.Auth;

/// <summary>The services behind <c>AddCredereAuthentication</c> (ADR-0014).</summary>
internal static class AuthenticationRegistration
{
    internal static IServiceCollection Add(IServiceCollection services, IConfiguration configuration)
    {
        var optionsBuilder = services.AddOptions<AuthenticationOptions>()
            .Bind(configuration.GetSection(AuthenticationOptions.SectionName))
            .Validate(AuthenticationOptionsValidation.IsValid, "Set Authentication:Authority to an HTTPS provider, or enable Authentication:LocalIssuer " +
                "with an HTTPS issuer, a client secret and at least one redirect URI.");
        if (!IsContractGeneration)
        {
            // A host without a working authority fails at start. The OpenAPI generator builds the host to read
            // its endpoints and is configured with nothing, so it skips the check; it never validates a token.
            optionsBuilder.ValidateOnStart();
        }

        AddBearerValidation(services);
        AddScopePolicies(services);

        var localIssuer = configuration.GetSection(AuthenticationOptions.SectionName).Get<AuthenticationOptions>()?.LocalIssuer;
        if (localIssuer?.Enabled == true)
        {
            AddLocalIssuer(services, configuration, localIssuer);
        }

        return services;
    }

    private static bool IsContractGeneration =>
        string.Equals(System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name, "GetDocument.Insider", StringComparison.Ordinal);

    private static void AddBearerValidation(IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<AuthenticationOptions>>((bearer, authentication) =>
            {
                var options = authentication.Value;
                bearer.Authority = options.EffectiveAuthority;
                bearer.Audience = options.Audience;
                bearer.RequireHttpsMetadata = true;
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters.NameClaimType = Claims.Name;
                bearer.TokenValidationParameters.ValidateIssuer = true;
                bearer.TokenValidationParameters.ValidateAudience = true;
                bearer.TokenValidationParameters.ValidateLifetime = true;
                bearer.TokenValidationParameters.ClockSkew = TimeSpan.FromSeconds(30);
            });
    }

    private static void AddScopePolicies(IServiceCollection services)
    {
        services.AddSingleton<IAuthorizationHandler, ScopeAuthorizationHandler>();
        services.AddAuthorizationBuilder().AddPolicies(CredereScopes.All);
    }

    private static AuthorizationBuilder AddPolicies(this AuthorizationBuilder builder, IEnumerable<string> scopes)
    {
        foreach (var scope in scopes)
        {
            builder.AddPolicy(scope, policy => policy.RequireAuthenticatedUser().AddRequirements(new ScopeRequirement(scope)));
        }

        return builder;
    }

    private static void AddLocalIssuer(IServiceCollection services, IConfiguration configuration, LocalIssuerOptions issuer)
    {
        services.AddDbContext<IdentityDbContext>((_, options) =>
            IdentityStore.Configure(options, configuration.GetConnectionString("SqlServer")
                ?? throw new InvalidOperationException("The configuration has no connection string named 'SqlServer' for the identity store.")));

        services.AddAuthentication().AddCookie(LocalIssuerCookie.Scheme, cookie =>
        {
            cookie.Cookie.Name = "credere.issuer";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Lax;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            cookie.LoginPath = LocalIssuerCookie.LoginPath;
            cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
            cookie.SlidingExpiration = false;
        });
        services.AddAntiforgery();

        services.AddOpenIddict()
            .AddCore(core => core.UseEntityFrameworkCore().UseDbContext<IdentityDbContext>())
            .AddServer(server =>
            {
                // Validated before start. A missing or malformed issuer fails there with a clear message.
                if (Uri.TryCreate(issuer.Issuer, UriKind.Absolute, out var issuerUri))
                {
                    server.SetIssuer(issuerUri);
                }

                server.SetAuthorizationEndpointUris("connect/authorize")
                    .SetTokenEndpointUris("connect/token")
                    .SetEndSessionEndpointUris("connect/logout");
                server.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow();
                server.RequireProofKeyForCodeExchange();

                // Only S256. The plain method sends the verifier as the challenge and protects nothing.
                server.Configure(options => options.CodeChallengeMethods.Remove(OpenIddictConstants.CodeChallengeMethods.Plain));
                server.RegisterScopes([.. LocalIssuerSeeder.PlatformScopes, .. CredereScopes.All]);
                server.SetAccessTokenLifetime(TimeSpan.FromMinutes(15)).SetRefreshTokenLifetime(TimeSpan.FromHours(8));

                // Development keys, generated on each start and never committed. A restart invalidates every token.
                server.AddEphemeralEncryptionKey().AddEphemeralSigningKey();

                // The API validates a plain signed JWT through discovery, so the access token is not encrypted.
                server.DisableAccessTokenEncryption();

                server.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
            });

        services.AddSingleton<IStartupFilter, LocalIssuerStartupFilter>();
        services.AddHostedService<LocalIssuerSeeder>();
    }
}
