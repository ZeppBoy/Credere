using Testcontainers.MsSql;
using Xunit;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>One migrated SQL Server instance and one API host for all workflow endpoint tests.</summary>
public sealed class WorkflowApiFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    internal WorkflowApiFactory Factory { get; private set; } = null!;

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _container.StartAsync().ConfigureAwait(false);
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_container.GetConnectionString())
        {
            InitialCatalog = "Credere_Workflow_Api_Tests",
        };
        Factory = new WorkflowApiFactory(connection.ConnectionString);
        await Factory.MigrateAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync().ConfigureAwait(false);
        }

        await _container.DisposeAsync().ConfigureAwait(false);
    }
}
