using Xunit;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>Shares the migrated database and host among the workflow endpoint tests.</summary>
[CollectionDefinition(Name)]
public sealed class WorkflowApiGroup : ICollectionFixture<WorkflowApiFixture>
{
    internal const string Name = "Workflow API";
}
