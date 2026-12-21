using Credere.Modules.Documents.Contracts;

namespace Credere.Modules.Documents.Application.Ports;

/// <summary>One command receipt per generation handler, identified by its document type.</summary>
internal readonly record struct GenerationKey(DocumentType Type, Guid CommandId);
