using Credere.Core.Results;

namespace Credere.Api.Transport;

/// <summary>Collects the validation problems of one request so the caller sees all of them in one 400.</summary>
internal sealed class FieldErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    internal bool Any => _errors.Count > 0;

    internal void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var messages))
        {
            messages = [];
            _errors[field] = messages;
        }

        messages.Add(message);
    }

    /// <summary>Records a failed value-object result under <paramref name="field"/>, the request field it was built from.</summary>
    internal void Add(string field, DomainError error)
    {
        ArgumentNullException.ThrowIfNull(error);
        Add(field, error is ValidationError validation ? validation.Reason : error.Message);
    }

    internal RequestValidationError ToError() =>
        new(_errors.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal));

    /// <summary>Joins a parent path and a child name into a camelCase dotted path.</summary>
    internal static string Join(string parent, string child)
    {
        var name = CamelCase(child);
        return parent.Length == 0 ? name : parent + "." + name;
    }

    internal static string CamelCase(string name) =>
        name.Length == 0 || char.IsLower(name[0]) ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
