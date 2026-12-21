using System.Globalization;
using Credere.Core.Results;
using Credere.Shared.Commands;

namespace Credere.Modules.Documents.Application.Ports;

/// <summary>
/// Renders a validated generation command into the caller's bounded stream.
/// The caller retains the stream and supplies the pinned layout and culture on every attempt.
/// </summary>
internal interface IPdfRenderer<in TCommand> where TCommand : ICommand
{
    Task<Result<Unit, DomainError>> RenderAsync(
        TCommand command, int schemaVersion, CultureInfo culture, Stream output, CancellationToken cancellationToken);
}
