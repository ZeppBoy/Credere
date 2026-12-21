using Credere.Modules.Servicing.Contracts;

namespace Credere.Modules.Servicing.Application.Queries.ListDisbursementIntents;

/// <summary>Restricts an id-ordered intent page by state and originating application.</summary>
/// <param name="State">The desired state, or null for any state.</param>
/// <param name="SourceReference">The application id, or null for any application.</param>
/// <param name="Limit">Maximum rows to return, from 1 to 101 including lookahead.</param>
/// <param name="Offset">Number of matching rows to skip, starting at zero.</param>
public sealed record DisbursementIntentFilters(
    DisbursementIntentState? State, Guid? SourceReference, int Limit, int Offset);
