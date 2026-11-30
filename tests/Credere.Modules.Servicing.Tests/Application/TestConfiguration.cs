using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;

namespace Credere.Modules.Servicing.Tests.Application;

/// <summary>An in-memory configuration source for the module registration tests.</summary>
internal sealed class TestConfiguration(IReadOnlyDictionary<string, string> values, string path = "") : IConfigurationSection
{
    public string Key => Path.Split(':')[^1];

    public string Path { get; } = path;

    public string? Value
    {
        get => values.GetValueOrDefault(Path);
        set => throw new NotSupportedException();
    }

    public string? this[string key]
    {
        get => GetSection(key).Value;
        set => throw new NotSupportedException();
    }

    public IConfigurationSection GetSection(string key) =>
        new TestConfiguration(values, Path.Length == 0 ? key : $"{Path}:{key}");

    public IEnumerable<IConfigurationSection> GetChildren()
    {
        var prefix = Path.Length == 0 ? "" : $"{Path}:";
        return values.Keys
            .Where(key => key.StartsWith(prefix, StringComparison.Ordinal) && key.Length > prefix.Length)
            .Select(key => key[prefix.Length..].Split(':')[0])
            .Distinct(StringComparer.Ordinal)
            .Select(GetSection);
    }

    public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);
}
