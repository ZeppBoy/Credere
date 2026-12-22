using Credere.Core.Results;
using Microsoft.AspNetCore.Http;
using NodaTime;
using NodaTime.Text;

namespace Credere.Api.Transport;

/// <summary>
/// Reads the filters of a list request. The first value that does not parse becomes <see cref="Error"/>, a 400
/// <c>bad-request</c> (docs/api.md, Errors), and the readers return <see langword="null"/> from then on.
/// </summary>
internal sealed class QueryReader(IQueryCollection query)
{
    /// <summary>The first parse failure, or <see langword="null"/>.</summary>
    internal DomainError? Error { get; private set; }

    /// <summary>A repeatable enum filter, by member name. <see langword="null"/> when the parameter is absent.</summary>
    internal IReadOnlyList<T>? EnumList<T>(string name)
        where T : struct, Enum
    {
        if (!query.TryGetValue(name, out var values))
        {
            return null;
        }

        var parsed = new List<T>();
        foreach (var text in values)
        {
            var value = ParseEnum<T>(name, text);
            if (value is null)
            {
                return null;
            }

            parsed.Add(value.Value);
        }

        return parsed;
    }

    internal T? EnumValue<T>(string name)
        where T : struct, Enum =>
        Single(name) is { } text ? ParseEnum<T>(name, text) : null;

    internal string? Text(string name) => Single(name);

    internal Guid? Id(string name)
    {
        var text = Single(name);
        if (text is null)
        {
            return null;
        }

        if (ApiCall.TryRouteId(text, out var id))
        {
            return id;
        }

        Fail($"{name} must be a GUID.");
        return null;
    }

    internal LocalDate? Date(string name)
    {
        var text = Single(name);
        if (text is null)
        {
            return null;
        }

        var parsed = LocalDatePattern.Iso.Parse(text);
        if (parsed.Success)
        {
            return parsed.Value;
        }

        Fail($"{name} must be a date in the form yyyy-MM-dd.");
        return null;
    }

    internal Instant? Instant(string name)
    {
        var text = Single(name);
        if (text is null)
        {
            return null;
        }

        var parsed = InstantPattern.General.Parse(text);
        if (parsed.Success)
        {
            return parsed.Value;
        }

        Fail($"{name} must be an ISO 8601 UTC instant such as 2026-11-25T09:00:00Z.");
        return null;
    }

    private T? ParseEnum<T>(string name, string? text)
        where T : struct, Enum
    {
        foreach (var member in Enum.GetNames<T>())
        {
            if (string.Equals(member, text, StringComparison.Ordinal))
            {
                return Enum.Parse<T>(member);
            }
        }

        Fail($"{name} must be one of {string.Join(", ", Enum.GetNames<T>())}.");
        return null;
    }

    private string? Single(string name)
    {
        if (Error is not null || !query.TryGetValue(name, out var values))
        {
            return null;
        }

        if (values.Count == 1 && !string.IsNullOrEmpty(values[0]))
        {
            return values[0];
        }

        Fail($"{name} must be given once, with a value.");
        return null;
    }

    private void Fail(string message) => Error ??= new BadRequestError(message);
}
