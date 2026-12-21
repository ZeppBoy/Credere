using System.Net.Http.Headers;
using System.Security.Cryptography;
using Credere.Api.Auth;
using Credere.Integration.Tests.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>
/// The real API host with the real Origination and Servicing registrations, an external authority whose signing key the
/// test owns, and, when given, a migrated SQL Server database. A test service override replaces a registration.
/// </summary>
public sealed class WorkflowApiFactory : WebApplicationFactory<AuthenticationOptions>
{
    internal const string Product = "TERM-FIXED";

    private readonly RSA _rsa = RSA.Create(2048);
    private readonly string? _connectionString;
    private readonly Action<IServiceCollection>? _configure;
    private List<Type> _contextTypes = [];

    internal WorkflowApiFactory(string? connectionString, Action<IServiceCollection>? configure = null)
    {
        _connectionString = connectionString;
        _configure = configure;
    }

    private SigningCredentials Signing => new(new RsaSecurityKey(_rsa) { KeyId = "test-key" }, SecurityAlgorithms.RsaSha256);

    /// <summary>A client that presents a token holding exactly <paramref name="scopes"/>, or none when it is <see langword="null"/>.</summary>
    internal HttpClient CreateClient(IEnumerable<string>? scopes)
    {
        var client = CreateClient();
        if (scopes is not null)
        {
            var token = TestTokens.Create(Signing, string.Join(' ', scopes));
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client;
    }

    /// <summary>Applies the module migrations, the way the M2 fixture does with EF's public API.</summary>
    internal async Task MigrateAsync(CancellationToken cancellationToken)
    {
        _ = Services;
        await using var scope = Services.CreateAsyncScope();
        foreach (var contextType in _contextTypes)
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.UseSetting("Authentication:Authority", StaticKeyApiFactory.Authority);
        builder.UseSetting("Authentication:LocalIssuer:Enabled", "false");
        if (_connectionString is not null)
        {
            const string product = "Servicing:Products:" + Product;
            const string calendar = "Servicing:Calendars:weekdays";
            builder.UseSetting("ConnectionStrings:SqlServer", _connectionString);
            builder.UseSetting($"{product}:Repayment", "InterestOnlyBullet");
            builder.UseSetting($"{product}:Frequency", "Monthly");
            builder.UseSetting($"{product}:DayCountConvention", "30E/360");
            builder.UseSetting($"{product}:Calendar", "weekdays");
            builder.UseSetting($"{calendar}:NonBusinessWeekdays:0", "Saturday");
            builder.UseSetting($"{calendar}:NonBusinessWeekdays:1", "Sunday");
        }

        builder.ConfigureServices(services =>
        {
            _contextTypes = services.Select(descriptor => descriptor.ServiceType)
                .Where(type => type.IsSubclassOf(typeof(DbContext)))
                .Where(type => type.Assembly.GetName().Name is "Credere.Modules.Origination" or "Credere.Modules.Servicing")
                .Distinct()
                .ToList();
            _configure?.Invoke(services);
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                var configuration = new OpenIdConnectConfiguration { Issuer = StaticKeyApiFactory.Authority };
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
