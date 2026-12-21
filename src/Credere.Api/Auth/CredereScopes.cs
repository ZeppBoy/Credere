namespace Credere.Api.Auth;

/// <summary>
/// The permissions of <c>docs/api.md</c> (Authorization). Each is an OAuth scope in the access token's
/// <c>scope</c> claim and also the name of the authorization policy that requires it.
/// </summary>
public static class CredereScopes
{
    /// <summary>List and read applications.</summary>
    public const string ApplicationsRead = "credere.applications.read";

    /// <summary>Submit an application.</summary>
    public const string ApplicationsSubmit = "credere.applications.submit";

    /// <summary>Record the underwriting decision.</summary>
    public const string ApplicationsDecide = "credere.applications.decide";

    /// <summary>Record the borrower's acceptance of the terms.</summary>
    public const string ApplicationsAccept = "credere.applications.accept";

    /// <summary>List and read loans, schedules, timelines, disbursement intents and payoff quotes.</summary>
    public const string LoansRead = "credere.loans.read";

    /// <summary>Confirm a disbursement (the treasury step).</summary>
    public const string LoansDisburse = "credere.loans.disburse";

    /// <summary>Activate a loan.</summary>
    public const string LoansActivate = "credere.loans.activate";

    /// <summary>Record a payment.</summary>
    public const string LoansPayments = "credere.loans.payments";

    /// <summary>Execute a payoff.</summary>
    public const string LoansPayoff = "credere.loans.payoff";

    /// <summary>List documents and read their metadata and bytes.</summary>
    public const string DocumentsRead = "credere.documents.read";

    /// <summary>Request the amortization schedule PDF.</summary>
    public const string DocumentsGenerate = "credere.documents.generate";

    /// <summary>The three read scopes.</summary>
    public static IReadOnlyList<string> Reads { get; } = [ApplicationsRead, LoansRead, DocumentsRead];

    /// <summary>All eleven scopes.</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        ApplicationsRead, ApplicationsSubmit, ApplicationsDecide, ApplicationsAccept,
        LoansRead, LoansDisburse, LoansActivate, LoansPayments, LoansPayoff,
        DocumentsRead, DocumentsGenerate,
    ];
}
