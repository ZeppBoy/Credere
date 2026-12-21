using Testcontainers.MongoDb;
using Testcontainers.MsSql;
using Xunit;

namespace Credere.Modules.Documents.Tests.Infrastructure;

public sealed class StorageFixture : IAsyncLifetime
{
    private readonly MsSqlContainer _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
    private readonly MongoDbContainer _mongo = new MongoDbBuilder("mongo:7").Build();

    internal string Sql => _sql.GetConnectionString();
    internal string Mongo => _mongo.GetConnectionString();

    public Task InitializeAsync() => Task.WhenAll(_sql.StartAsync(), _mongo.StartAsync());

    public async Task DisposeAsync()
    {
        await _mongo.DisposeAsync().ConfigureAwait(false);
        await _sql.DisposeAsync().ConfigureAwait(false);
    }
}
