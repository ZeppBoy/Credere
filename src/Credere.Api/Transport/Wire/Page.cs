using System.Text.Json.Serialization;
namespace Credere.Api.Transport.Wire;

/// <summary>One page of a bounded list (docs/api.md, Conventions).</summary>
/// <typeparam name="T">The item type.</typeparam>
/// <param name="Items">The items of this page, in the endpoint's fixed order.</param>
/// <param name="NextOffset">The offset of the next page, or <see langword="null"/> on the last page.</param>
[JsonNumberHandling(JsonNumberHandling.Strict)]
public sealed record Page<T>(IReadOnlyList<T> Items, [property: JsonNumberHandling(JsonNumberHandling.Strict)] int? NextOffset);
