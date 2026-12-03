using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace Credere.Modules.Origination.Tests.Application;

/// <summary>
/// A hand-written <see cref="IConfiguration"/> that holds only the <c>SqlServer</c> connection string, which is all the
/// module reads. It stands in for the host's configuration, so the tests need no configuration package.
/// </summary>
internal sealed class FakeConfiguration : IConfiguration
{
    private readonly string? _connectionString;

    internal FakeConfiguration(string? connectionString)
    {
        _connectionString = connectionString;
    }

    public string? this[string key]
    {
        get => null;
        set => throw new NotSupportedException();
    }

    public IEnumerable<IConfigurationSection> GetChildren() => [];

    public IChangeToken GetReloadToken() => throw new NotSupportedException();

    public IConfigurationSection GetSection(string key) => new Section(key, key == "ConnectionStrings" ? _connectionString : null);

    private sealed class Section(string path, string? connectionString) : IConfigurationSection
    {
        public string Key => path;

        public string Path => path;

        public string? Value
        {
            get => null;
            set => throw new NotSupportedException();
        }

        public string? this[string key]
        {
            get => key == OriginationModuleExtensions.ConnectionStringName ? connectionString : null;
            set => throw new NotSupportedException();
        }

        public IEnumerable<IConfigurationSection> GetChildren() => [];

        public IChangeToken GetReloadToken() => throw new NotSupportedException();

        public IConfigurationSection GetSection(string key) => new Section($"{path}:{key}", null);
    }
}
