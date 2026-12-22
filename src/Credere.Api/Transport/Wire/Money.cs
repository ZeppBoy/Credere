namespace Credere.Api.Transport.Wire;

/// <summary>An amount on the wire: a decimal string with a <c>.</c> separator, so JavaScript never rounds it.</summary>
/// <param name="Amount">The amount, such as <c>"10000.00"</c>.</param>
/// <param name="Currency">The three-letter ISO 4217 code.</param>
public sealed record Money(string Amount, string Currency);
