namespace Credere.Api.Auth;

/// <summary>The configurable part of a demo user. Which scopes a user may hold is fixed in <see cref="DemoIdentities"/>.</summary>
public sealed class DemoUserOptions
{
    /// <summary>The password. A user without one cannot sign in.</summary>
    public string? Password { get; init; }
}
