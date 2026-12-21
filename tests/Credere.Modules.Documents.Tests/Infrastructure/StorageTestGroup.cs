using Xunit;

namespace Credere.Modules.Documents.Tests.Infrastructure;

[CollectionDefinition(nameof(StorageFixture))]
public sealed class StorageTestGroup : ICollectionFixture<StorageFixture>;
