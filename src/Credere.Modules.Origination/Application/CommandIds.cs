using Credere.Core.Results;

namespace Credere.Modules.Origination.Application;

/// <summary>Checks the idempotency identifier every command carries (ADR-0007).</summary>
internal static class CommandIds
{
    /// <summary>Checks that a command id can key a receipt.</summary>
    /// <param name="commandId">The command's <c>CommandId</c>.</param>
    /// <returns>
    /// A <see cref="ValidationError"/> for an empty id, or <see langword="null"/>. An empty id is the default value of
    /// a <see cref="Guid"/> a caller forgot to set, so it would key one receipt for every such command and return the
    /// first command's outcome to all the others.
    /// </returns>
    internal static ValidationError? Validate(Guid commandId) =>
        commandId == Guid.Empty ? new ValidationError("CommandId", "must not be empty") : null;
}
