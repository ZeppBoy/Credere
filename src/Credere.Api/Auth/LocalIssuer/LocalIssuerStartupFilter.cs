namespace Credere.Api.Auth.LocalIssuer;

/// <summary>
/// Puts the issuer's endpoints in front of the application's own pipeline. <c>Program.cs</c> calls
/// <c>AddCredereAuthentication</c> and nothing else for authentication, so the issuer maps itself here.
/// The authentication middleware must run before the endpoints because OpenIddict answers protocol requests from it.
/// </summary>
internal sealed class LocalIssuerStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        ArgumentNullException.ThrowIfNull(next);
        return app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(LocalIssuerEndpoints.Map);
            next(app);
        };
    }
}
