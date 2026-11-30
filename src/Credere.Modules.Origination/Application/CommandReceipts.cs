using System.Text.Json;
using Credere.Modules.Origination.Infrastructure.Serialization;

namespace Credere.Modules.Origination.Application;

/// <summary>
/// Turns the outcome of a successful command into the text a receipt row stores, and back (ADR-0007).
/// </summary>
/// <remarks>
/// Only a successful outcome is stored. A rejected command changes nothing, so it has no state change to commit a
/// receipt with, and a retry evaluates it again against the current state.
/// </remarks>
internal static class CommandReceipts
{
    /// <summary>The text stored for a command whose outcome carries no value.</summary>
    internal const string EmptyOutcome = "{}";

    /// <summary>Serializes an outcome value for a receipt row.</summary>
    /// <typeparam name="T">The outcome type of the handler.</typeparam>
    /// <param name="outcome">The outcome.</param>
    /// <returns>The JSON text.</returns>
    internal static string Serialize<T>(T outcome)
        where T : notnull =>
        JsonSerializer.Serialize(outcome, OriginationJson.Options);

    /// <summary>Rebuilds an outcome value from a receipt row.</summary>
    /// <typeparam name="T">The outcome type of the handler.</typeparam>
    /// <param name="outcomeJson">The stored text.</param>
    /// <returns>The outcome.</returns>
    /// <exception cref="InvalidOperationException">The stored text is not an outcome of this handler.</exception>
    internal static T Deserialize<T>(string outcomeJson)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(outcomeJson);

        return JsonSerializer.Deserialize<T>(outcomeJson, OriginationJson.Options)
            ?? throw new InvalidOperationException($"The stored receipt outcome is null, not a {typeof(T).Name}.");
    }
}
