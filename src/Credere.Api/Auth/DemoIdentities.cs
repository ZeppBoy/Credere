namespace Credere.Api.Auth;

/// <summary>
/// The three demo identities of the development issuer, which keep underwriting, acceptance and treasury
/// confirmation separate (owner decision 6 on #122): <c>banker</c> holds every scope except treasury
/// confirmation, <c>treasury</c> holds that scope and the reads, and <c>viewer</c> holds the reads.
/// </summary>
public static class DemoIdentities
{
    /// <summary>The user name that can do everything except confirm a disbursement.</summary>
    public const string Banker = "banker";

    /// <summary>The user name that confirms disbursements and reads.</summary>
    public const string Treasury = "treasury";

    /// <summary>The user name that only reads.</summary>
    public const string Viewer = "viewer";

    private static readonly Dictionary<string, IReadOnlyList<string>> ScopesByUser = new(StringComparer.Ordinal)
    {
        [Banker] = [.. CredereScopes.All.Where(scope => scope != CredereScopes.LoansDisburse)],
        [Treasury] = [CredereScopes.LoansDisburse, .. CredereScopes.Reads],
        [Viewer] = CredereScopes.Reads,
    };

    /// <summary>The demo user names.</summary>
    public static IReadOnlyCollection<string> Names => ScopesByUser.Keys;

    /// <summary>Gets the scopes a user may hold, or <see langword="null"/> for an unknown user.</summary>
    /// <param name="userName">The user name, compared exactly.</param>
    /// <returns>The scopes, or <see langword="null"/>.</returns>
    public static IReadOnlyList<string>? ScopesOf(string? userName) =>
        userName is not null && ScopesByUser.TryGetValue(userName, out var scopes) ? scopes : null;
}
