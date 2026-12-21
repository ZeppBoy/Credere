using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NodaTime;

namespace Credere.Modules.Documents.Infrastructure;

internal sealed class InstantConverter() : ValueConverter<Instant, DateTime>(
    instant => instant.ToDateTimeUtc(),
    stored => Instant.FromDateTimeUtc(DateTime.SpecifyKind(stored, DateTimeKind.Utc)));
