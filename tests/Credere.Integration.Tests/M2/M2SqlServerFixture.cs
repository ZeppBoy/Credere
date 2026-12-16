using Credere.Modules.Origination;
using Credere.Modules.Origination.IntegrationEvents;
using Credere.Modules.Servicing;
using Credere.Shared.IntegrationEvents;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Testcontainers.MsSql;
using Xunit;

namespace Credere.Integration.Tests.M2;

/// <summary>Runs the two real module registrations against the same migrated SQL Server database.</summary>
public sealed class M2SqlServerFixture : IAsyncLifetime
{
    internal const string Product = "TERM-FIXED";
    internal static readonly Instant RecordedAt = Instant.FromUtc(2026, 11, 25, 9, 0);

    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
    private ServiceProvider? _provider;
    private Type? _readContextType;

    internal IServiceProvider Services => _provider ?? throw new InvalidOperationException("The fixture has not started.");

    /// <inheritdoc />
    public Task InitializeAsync() => StartAsync(CancellationToken.None);

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync().ConfigureAwait(false);
        }

        await _container.DisposeAsync().ConfigureAwait(false);
    }

    internal async Task<T[]> ReadAsync<T>(FormattableString sql, CancellationToken cancellationToken)
    {
        await using var scope = Services.CreateAsyncScope();
        var contextType = _readContextType ?? throw new InvalidOperationException("The fixture has not migrated.");
        var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);

        // All reads are assertions over committed rows. Application operations go through the public facades.
        return await context.Database.SqlQuery<T>(sql).ToArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task StartAsync(CancellationToken cancellationToken)
    {
        await _container.StartAsync(cancellationToken).ConfigureAwait(false);
        var connection = new SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            InitialCatalog = "Credere_M2_Tests",
        };
        const string calendar = "Servicing:Calendars:weekdays";
        const string product = "Servicing:Products:" + Product;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:SqlServer"] = connection.ConnectionString,
            [$"{product}:Repayment"] = "InterestOnlyBullet",
            [$"{product}:Frequency"] = "Monthly",
            [$"{product}:DayCountConvention"] = "30E/360",
            [$"{product}:Calendar"] = "weekdays",
            [$"{calendar}:NonBusinessWeekdays:0"] = "Saturday",
            [$"{calendar}:NonBusinessWeekdays:1"] = "Sunday",
        }).Build();

        var services = new ServiceCollection()
            .AddSingleton<IClock>(new FixtureClock())
            .AddOriginationModule(configuration)
            .AddServicingModule(configuration)
            .AddTransient<IIntegrationEventHandler<ApplicationAccepted>, AcceptedApplicationDelivery>();

        // For setup, discover the two registered EF contexts and use EF's public migration API.
        // The module registrations keep both concrete context types internal.
        var contexts = services.Select(descriptor => descriptor.ServiceType)
            .Where(type => type.IsSubclassOf(typeof(DbContext)))
            .Distinct()
            .ToDictionary(type => type.Assembly);
        var originationContext = contexts[typeof(IOriginationModule).Assembly];
        var servicingContext = contexts[typeof(IServicingModule).Assembly];

        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        await using var scope = _provider.CreateAsyncScope();
        foreach (var contextType in new[] { originationContext, servicingContext })
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
            await context.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }

        _readContextType = originationContext;
    }

    private sealed class FixtureClock : IClock
    {
        public Instant GetCurrentInstant() => RecordedAt;
    }
}
