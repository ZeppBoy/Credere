using Xunit;

namespace Credere.Integration.Tests.M2;

/// <summary>Shares the migrated SQL Server instance among the M2 integration tests.</summary>
[CollectionDefinition(Name)]
public sealed class M2SqlServerTestGroup : ICollectionFixture<M2SqlServerFixture>
{
    internal const string Name = "M2 SQL Server";
}
