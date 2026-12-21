using Microsoft.AspNetCore.Authorization;

namespace Credere.Api.Auth;

/// <summary>
/// Succeeds when the token carries the required scope. A provider may send <c>scope</c> as one space-separated
/// claim (RFC 9068) or as one claim per scope, so every <c>scope</c> claim is split on spaces.
/// </summary>
internal sealed class ScopeAuthorizationHandler : AuthorizationHandler<ScopeRequirement>
{
    internal const string ScopeClaim = "scope";

    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ScopeRequirement requirement)
    {
        var granted = context.User.FindAll(ScopeClaim)
            .SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (granted.Contains(requirement.Scope, StringComparer.Ordinal))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
