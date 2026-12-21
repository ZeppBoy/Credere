using Credere.Api.Auth;
using Credere.Api.Composition;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Credere.Integration.Tests.Auth;

/// <summary>
/// A host with no usable authority must refuse to start; it must not start open or fall back to anything.
/// These tests start a generic host with the real <c>AddCredereAuthentication</c> registration, so the options are
/// validated by the same start-up check as in the API. They do not use <c>WebApplicationFactory</c>: when the
/// entry point fails during start, its deferred host is disposed while the factory is still reading from it, so
/// the test saw either the validation failure or an <see cref="ObjectDisposedException"/> depending on timing.
/// </summary>
public sealed class AuthenticationConfigurationTests
{
    [Fact]
    public async Task Start_NoAuthorityAndNoLocalIssuer_Fails()
    {
        var act = () => StartAsync(("Authentication:LocalIssuer:Enabled", "false"));

        (await act.Should().ThrowAsync<OptionsValidationException>()).WithMessage("*Authentication:Authority*");
    }

    [Fact]
    public async Task Start_PlainHttpAuthority_Fails()
    {
        var act = () => StartAsync(("Authentication:Authority", "http://idp.test/"), ("Authentication:LocalIssuer:Enabled", "false"));

        await act.Should().ThrowAsync<OptionsValidationException>();
    }

    [Fact]
    public async Task Start_LocalIssuerWithoutAClientSecret_Fails()
    {
        var act = () => StartAsync(
            ("Authentication:LocalIssuer:Enabled", "true"),
            ("Authentication:LocalIssuer:Issuer", "https://localhost:5001/"),
            ("Authentication:LocalIssuer:RedirectUris:0", "http://localhost:3000/cb"),
            // The identity store is registered lazily; the value is never connected to.
            ("ConnectionStrings:SqlServer", "Server=unused;Database=unused"));

        await act.Should().ThrowAsync<OptionsValidationException>();
    }

    [Theory]
    [InlineData("https://localhost:5001/", true)]
    [InlineData("http://localhost:5000/", false)]
    [InlineData("", false)]
    public void Valid_LocalIssuerIssuer_MustBeHttps(string issuer, bool expected)
    {
        var options = new AuthenticationOptions
        {
            LocalIssuer = new LocalIssuerOptions
            {
                Enabled = true,
                Issuer = issuer,
                ClientSecret = "secret",
                RedirectUris = ["http://localhost:3000/cb"],
            },
        };

        AuthenticationOptionsValidation.IsValid(options).Should().Be(expected);
    }

    [Theory]
    [InlineData(DemoIdentities.Banker, true, false)]
    [InlineData(DemoIdentities.Treasury, false, true)]
    [InlineData(DemoIdentities.Viewer, false, false)]
    public void DemoIdentities_SeparateTreasuryConfirmationFromTheRest(string user, bool canDecide, bool canDisburse)
    {
        var scopes = DemoIdentities.ScopesOf(user)!;

        scopes.Contains(CredereScopes.ApplicationsDecide).Should().Be(canDecide);
        scopes.Contains(CredereScopes.LoansDisburse).Should().Be(canDisburse);
        scopes.Should().Contain(CredereScopes.Reads);
    }

    [Fact]
    public void DemoIdentities_UnknownUser_HasNoScopes() =>
        DemoIdentities.ScopesOf("nobody").Should().BeNull();

    private static async Task StartAsync(params (string Key, string Value)[] settings)
    {
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
                settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value))))
            .ConfigureServices((context, services) =>
            {
                services.AddLogging();
                services.AddCredereAuthentication(context.Configuration);
            })
            .Build();

        await host.StartAsync().ConfigureAwait(false);
    }
}
