using Microsoft.AspNetCore.Authorization;

namespace Credere.Api.Auth;

/// <summary>Requires one scope in the access token's <c>scope</c> claim.</summary>
/// <param name="Scope">The required scope.</param>
public sealed record ScopeRequirement(string Scope) : IAuthorizationRequirement;
