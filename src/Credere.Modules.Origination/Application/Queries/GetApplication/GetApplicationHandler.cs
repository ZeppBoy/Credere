using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.Infrastructure;

namespace Credere.Modules.Origination.Application.Queries.GetApplication;

/// <summary>Handles the query for one application, reading its current-state row.</summary>
internal sealed class GetApplicationHandler
{
    private readonly ApplicationReader _reader;

    /// <summary>Initializes a new instance of the <see cref="GetApplicationHandler"/> class.</summary>
    /// <param name="reader">The read side of the module.</param>
    public GetApplicationHandler(ApplicationReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
    }

    /// <summary>Gets one application.</summary>
    /// <param name="id">The application id.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The view, or <see langword="null"/> when no application has that id.</returns>
    public Task<ApplicationView?> HandleAsync(LoanApplicationId id, CancellationToken cancellationToken) =>
        _reader.GetAsync(id, cancellationToken);
}
