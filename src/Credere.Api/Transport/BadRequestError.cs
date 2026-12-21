using Credere.Core.Results;

namespace Credere.Api.Transport;

/// <summary>A malformed request: bad JSON, an unknown field, a bad header or a bad query parameter. It is always a 400.</summary>
internal sealed record BadRequestError : DomainError
{
    internal const string ErrorCode = "bad-request";

    internal BadRequestError(string message)
        : base(ErrorCode, message)
    {
    }
}
