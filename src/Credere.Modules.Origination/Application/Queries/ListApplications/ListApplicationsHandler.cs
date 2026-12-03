using Credere.Modules.Origination.Application.Queries.GetApplication;
using Credere.Modules.Origination.Infrastructure;

namespace Credere.Modules.Origination.Application.Queries.ListApplications;

/// <summary>Handles the query that lists applications, reading the current-state rows.</summary>
internal sealed class ListApplicationsHandler
{
    private readonly ApplicationReader _reader;

    /// <summary>Initializes a new instance of the <see cref="ListApplicationsHandler"/> class.</summary>
    /// <param name="reader">The read side of the module.</param>
    public ListApplicationsHandler(ApplicationReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
    }

    /// <summary>Lists the applications that match the filters.</summary>
    /// <param name="filters">The filters. See <see cref="ApplicationReader.ListAsync"/> for their semantics.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching views, newest submission first.</returns>
    public Task<IReadOnlyList<ApplicationView>> HandleAsync(
        ApplicationListFilters filters,
        CancellationToken cancellationToken) =>
        _reader.ListAsync(filters, cancellationToken);
}
