using System.Text.Json;
using Credere.Core.ValueObjects;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Origination.IntegrationEvents;
using FluentAssertions;
using NodaTime.Text;

namespace Credere.Integration.Tests.M2;

/// <summary>Reads the stored v1 handoff envelope in the M2 test host.</summary>
internal sealed record PersistedOutboxEvent(Guid Id, string EventType, int EventVersion, string PayloadJson)
{
    internal ApplicationAccepted ReadAcceptance()
    {
        EventType.Should().Be(nameof(ApplicationAccepted));
        EventVersion.Should().Be(1);

        using var document = JsonDocument.Parse(PayloadJson);
        var payload = document.RootElement;
        var eventId = payload.GetProperty("EventId").GetGuid();
        eventId.Should().Be(Id);
        var accepted = payload.GetProperty("AcceptedTerms");
        var principal = accepted.GetProperty("Principal");

        return new ApplicationAccepted(
            eventId,
            new LoanApplicationId(payload.GetProperty("ApplicationId").GetGuid()),
            ProductCode.Create(payload.GetProperty("Product").GetString() ?? string.Empty).Value,
            payload.GetProperty("TermsVersion").GetInt32(),
            new DecidedTerms(
                Money.Create(principal.GetProperty("Amount").GetDecimal(), principal.GetProperty("Currency").GetString() ?? string.Empty).Value,
                Percentage.Create(accepted.GetProperty("NominalRate").GetDecimal()).Value,
                LoanTerm.Create(accepted.GetProperty("Term").GetInt32()).Value),
            InstantPattern.ExtendedIso.Parse(payload.GetProperty("AcceptedAt").GetString() ?? string.Empty).Value,
            payload.GetProperty("CorrelationId").GetGuid());
    }
}
