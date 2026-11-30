using Credere.Modules.Origination.Application.Commands.AcceptTerms;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Application.Commands.SubmitApplication;
using Credere.Modules.Origination.Application.Commands.WithdrawApplication;
using Credere.Modules.Origination.Application.Queries.GetApplication;
using Credere.Modules.Origination.Application.Queries.ListApplications;
using Credere.Modules.Origination.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Xunit;

namespace Credere.Modules.Origination.Tests.Application;

public sealed class OriginationModuleRegistrationTests
{
    private const string AnyConnectionString = "Server=localhost;Database=Credere;User Id=sa;Password=not-used;TrustServerCertificate=true";

    [Fact]
    public void AddOriginationModule_WithAConnectionString_RegistersTheFacadeAsOneInstance()
    {
        using var provider = Build(new FakeConfiguration(AnyConnectionString));

        var first = provider.GetRequiredService<IOriginationModule>();
        var second = provider.GetRequiredService<IOriginationModule>();

        first.Should().BeSameAs(second);
    }

    [Fact]
    public void AddOriginationModule_EveryHandlerAndThePersistenceResolveInAScope()
    {
        using var provider = Build(new FakeConfiguration(AnyConnectionString));
        using var scope = provider.CreateScope();
        var services = scope.ServiceProvider;

        services.GetRequiredService<SubmitApplicationHandler>().Should().NotBeNull();
        services.GetRequiredService<DecideApplicationHandler>().Should().NotBeNull();
        services.GetRequiredService<AcceptTermsHandler>().Should().NotBeNull();
        services.GetRequiredService<WithdrawApplicationHandler>().Should().NotBeNull();
        services.GetRequiredService<GetApplicationHandler>().Should().NotBeNull();
        services.GetRequiredService<ListApplicationsHandler>().Should().NotBeNull();
        services.GetRequiredService<LoanApplicationRepository>().Should().NotBeNull();
        services.GetRequiredService<ApplicationReader>().Should().NotBeNull();
    }

    [Fact]
    public void AddOriginationModule_EachScopeGetsItsOwnUnitOfWork()
    {
        using var provider = Build(new FakeConfiguration(AnyConnectionString));
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        var inFirst = first.ServiceProvider.GetRequiredService<LoanApplicationRepository>();
        var inSecond = second.ServiceProvider.GetRequiredService<LoanApplicationRepository>();

        inFirst.Should().NotBeSameAs(inSecond);
        first.ServiceProvider.GetRequiredService<LoanApplicationRepository>().Should().BeSameAs(inFirst);
    }

    [Fact]
    public void AddOriginationModule_NoConnectionString_Throws()
    {
        var act = () => new ServiceCollection().AddOriginationModule(new FakeConfiguration(null));

        act.Should().Throw<InvalidOperationException>().WithMessage("*'SqlServer'*");
    }

    private static ServiceProvider Build(FakeConfiguration configuration) =>
        new ServiceCollection()
            .AddSingleton<IClock>(new Infrastructure.FakeClock(Instant.FromUtc(2026, 11, 30, 9, 0)))
            .AddOriginationModule(configuration)
            .BuildServiceProvider();
}
