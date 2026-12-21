using Credere.Api.Auth;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace Credere.Integration.Tests.Auth;

/// <summary>A host with no usable authority must refuse to start; it must not start open or fall back to anything.</summary>
public sealed class AuthenticationConfigurationTests
{
    [Fact]
    public void Start_NoAuthorityAndNoLocalIssuer_Fails()
    {
        using var factory = Configured(("Authentication:LocalIssuer:Enabled", "false"));

        var act = () => factory.CreateClient();

        act.Should().Throw<OptionsValidationException>().WithMessage("*Authentication:Authority*");
    }

    [Fact]
    public void Start_PlainHttpAuthority_Fails()
    {
        using var factory = Configured(("Authentication:Authority", "http://idp.test/"), ("Authentication:LocalIssuer:Enabled", "false"));

        var act = () => factory.CreateClient();

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Start_LocalIssuerWithoutAClientSecret_Fails()
    {
        using var factory = Configured(
            ("Authentication:LocalIssuer:Enabled", "true"),
            ("Authentication:LocalIssuer:Issuer", "https://localhost:5001/"),
            ("Authentication:LocalIssuer:RedirectUris:0", "http://localhost:3000/cb"));

        var act = () => factory.CreateClient();

        act.Should().Throw<OptionsValidationException>();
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

    private static WebApplicationFactory<AuthenticationOptions> Configured(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<AuthenticationOptions>().WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });
}
