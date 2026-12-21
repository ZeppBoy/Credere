using Microsoft.Extensions.Logging;

namespace Credere.Api.Transport;

/// <summary>Log messages of the transport layer. They carry ids and codes, never request bodies (AGENTS.md section 10).</summary>
internal static partial class ApiLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Unhandled exception for {Method} {Path} (correlation {CorrelationId}).")]
    internal static partial void Unhandled(ILogger logger, Exception exception, string method, string path, Guid correlationId);

    [LoggerMessage(EventId = 2, Level = LogLevel.Error, Message = "No HTTP mapping for domain error {Code} on {Method} {Path} (correlation {CorrelationId}).")]
    internal static partial void Unmapped(ILogger logger, string code, string method, string path, Guid correlationId);
}
