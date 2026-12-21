using Credere.Core.Results;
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
    public async Task<Result<IReadOnlyList<ApplicationView>, DomainError>> HandleAsync(
        ApplicationListFilters filters,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filters);
        if (filters.Limit is < 1 or > 101)
        {
            return Result<IReadOnlyList<ApplicationView>, DomainError>.Failure(
                new ValidationError("limit", "Must be between 1 and 101."));
        }

        if (filters.Offset < 0)
        {
            return Result<IReadOnlyList<ApplicationView>, DomainError>.Failure(
                new ValidationError("offset", "Must be non-negative."));
        }

        var page = await _reader.ListAsync(filters, cancellationToken).ConfigureAwait(false);
        return Result<IReadOnlyList<ApplicationView>, DomainError>.Success(page);
    }
}
