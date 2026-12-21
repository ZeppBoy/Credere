using System.Security.Cryptography;
using Credere.Api.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Credere.Integration.Tests.Auth;

/// <summary>
/// The API with an external authority whose signing key the test owns, so tests can mint tokens that are valid,
/// expired, for another audience or signed by another key. No issuer and no database are involved.
/// </summary>
public sealed class StaticKeyApiFactory : WebApplicationFactory<AuthenticationOptions>
{
    internal const string Authority = "https://idp.test/";
    internal const string Audience = "credere-api";

    private readonly RSA _rsa = RSA.Create(2048);

    internal SigningCredentials Signing => new(new RsaSecurityKey(_rsa) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256);

    internal SigningCredentials OtherSigning { get; } = new(new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("Authentication:Authority", Authority);
        builder.UseSetting("Authentication:LocalIssuer:Enabled", "false");
        builder.ConfigureServices(services =>
        {
            ScopeEndpoints.Add(services);
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                var configuration = new OpenIdConnectConfiguration { Issuer = Authority };
                configuration.SigningKeys.Add(Signing.Key);
                options.Configuration = configuration;
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _rsa.Dispose();
        }

        base.Dispose(disposing);
    }
}
