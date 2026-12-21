using Credere.Api.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MsSql;
using Xunit;

namespace Credere.Integration.Tests.Auth;

/// <summary>
/// The API with the development issuer on, against a real SQL Server for the <c>identity</c> schema. The issuer is the
/// API's own address, and the bearer handler reaches its discovery document through the test server.
/// </summary>
public sealed class IssuerApiFactory : WebApplicationFactory<AuthenticationOptions>, IAsyncLifetime
{
    internal const string Issuer = "https://localhost/";
    internal const string ClientId = "credere-banker";
    internal const string ClientSecret = "test-client-secret";
    internal const string RedirectUri = "http://localhost:3000/api/auth/callback/credere";

    internal static readonly IReadOnlyDictionary<string, string> Passwords = new Dictionary<string, string>
    {
        [DemoIdentities.Banker] = "banker-test-password",
        [DemoIdentities.Treasury] = "treasury-test-password",
        [DemoIdentities.Viewer] = "viewer-test-password",
    };

    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    /// <inheritdoc />
    public Task InitializeAsync() => _container.StartAsync();

    /// <inheritdoc />
    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync().ConfigureAwait(false);
        await _container.DisposeAsync().ConfigureAwait(false);
    }

    internal HttpClient CreateBrowser() => CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        HandleCookies = true,
        BaseAddress = new Uri(Issuer),
    });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var connection = new SqlConnectionStringBuilder(_container.GetConnectionString()) { InitialCatalog = "Credere_Auth_Tests" };
        builder.UseSetting("ConnectionStrings:SqlServer", connection.ConnectionString);
        builder.UseSetting("Authentication:LocalIssuer:Enabled", "true");
        builder.UseSetting("Authentication:LocalIssuer:Issuer", Issuer);
        builder.UseSetting("Authentication:LocalIssuer:ClientId", ClientId);
        builder.UseSetting("Authentication:LocalIssuer:ClientSecret", ClientSecret);
        builder.UseSetting("Authentication:LocalIssuer:RedirectUris:0", RedirectUri);
        foreach (var (user, password) in Passwords)
        {
            builder.UseSetting($"Authentication:LocalIssuer:Users:{user}:Password", password);
        }

        builder.ConfigureServices(services =>
        {
            ScopeEndpoints.Add(services);

            // Discovery and key requests stay in memory. The HTTPS metadata requirement itself stays on.
            // Configure, not PostConfigure: the framework builds the metadata manager from this handler in its own post-configure step.
            services.Configure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme,
                options => options.BackchannelHttpHandler = new LateHandler(() => Server.CreateHandler()));
        });
    }

    private sealed class LateHandler(Func<HttpMessageHandler> create) : DelegatingHandler
    {
        private HttpMessageInvoker? _invoker;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _invoker ??= new HttpMessageInvoker(create());
            return _invoker.SendAsync(request, cancellationToken);
        }
    }
}
