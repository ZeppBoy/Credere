using Credere.Api.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Credere.Integration.Tests.Auth;

/// <summary>
/// Adds one anonymous-free test endpoint per scope, <c>GET /test/{scope}</c>, guarded by that scope's policy. The real
/// workflow endpoints arrive in M3-06; these prove the policies the API registers today.
/// </summary>
internal static class ScopeEndpoints
{
    internal static void Add(IServiceCollection services) => services.AddSingleton<IStartupFilter, Filter>();

    private sealed class Filter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints =>
            {
                foreach (var scope in CredereScopes.All)
                {
                    endpoints.MapGet("/test/" + scope, () => Results.Ok(new { scope })).RequireAuthorization(scope);
                }
            });
        };
    }
}
