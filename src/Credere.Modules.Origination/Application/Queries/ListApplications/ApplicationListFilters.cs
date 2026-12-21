using Credere.Modules.Origination.Contracts;
using NodaTime;

namespace Credere.Modules.Origination.Application.Queries.ListApplications;

/// <summary>Filters the applications returned by the module.</summary>
/// <param name="States">The states to include, or null for any state.</param>
/// <param name="Product">The product key.</param>
/// <param name="SubmittedAfter">The optional lower bound for the submission timestamp.</param>
/// <param name="SubmittedBefore">The optional upper bound for the submission timestamp.</param>
/// <param name="Limit">Maximum rows to return, from 1 to 101 including lookahead.</param>
/// <param name="Offset">Number of matching rows to skip, starting at zero.</param>
public sealed record ApplicationListFilters(
    IReadOnlyList<LoanApplicationState>? States,
    ProductCode? Product,
    Instant? SubmittedAfter,
    Instant? SubmittedBefore,
    int Limit,
    int Offset);
