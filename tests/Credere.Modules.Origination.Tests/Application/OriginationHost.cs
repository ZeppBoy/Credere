using Credere.Modules.Origination.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;

namespace Credere.Modules.Origination.Tests.Application;

/// <summary>
/// The module wired the way a host wires it, through <c>AddOriginationModule</c>, over the shared SQL Server container.
/// The only host-owned piece is the clock, which is a fake so no test reads the wall clock.
/// </summary>
internal sealed class OriginationHost : IAsyncDisposable
{
    private readonly ServiceProvider _provider;

    internal OriginationHost(SqlServerFixture fixture, FakeClock clock)
    {
        _provider = new ServiceCollection()
            .AddSingleton<IClock>(clock)
            .AddOriginationModule(new FakeConfiguration(fixture.ConnectionString))
            .BuildServiceProvider();
    }

    internal IOriginationModule Module => _provider.GetRequiredService<IOriginationModule>();

    public ValueTask DisposeAsync() => _provider.DisposeAsync();
}
