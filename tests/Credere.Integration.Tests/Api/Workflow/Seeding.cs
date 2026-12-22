using System.Net;
using Credere.Core.ValueObjects;
using Credere.Modules.Origination;
using Credere.Modules.Origination.Application.Commands.AcceptTerms;
using Credere.Modules.Origination.Contracts;
using Credere.Modules.Servicing;
using Credere.Modules.Servicing.Application.Commands.RegisterDisbursementIntent;
using Credere.Modules.Servicing.Contracts;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>
/// Puts an application through the steps that have no endpoint here. Submission and approval use the API.
/// Acceptance and the handoff to Servicing go through the public facades, because the acceptance route waits for M3-F2
/// (#143) and the host's committed-event delivery is M3-04. When those land, this is the one place that changes.
/// </summary>
internal sealed class Seeding(WorkflowApiFactory factory, WorkflowClient banker)
{
    internal const string Principal = "10000.00";

    /// <summary>The loan's disbursement and first payment dates, from M2's approved lifecycle test.</summary>
    internal const string DisbursementDate = "2026-01-15";
    internal const string FirstPaymentDate = "2026-02-15";
    internal const string ActivationDate = "2026-01-16";

    internal IServicingModule Servicing => factory.Services.GetRequiredService<IServicingModule>();

    /// <summary>An approved, accepted application with a pending disbursement intent.</summary>
    internal async Task<(string ApplicationId, string IntentId)> PendingIntentAsync()
    {
        var submitted = await banker.PostAsync("/api/v1/applications", Samples.Submit(Principal));
        submitted.StatusCode.Should().Be(HttpStatusCode.Created);
        var applicationId = (await WorkflowClient.JsonAsync(submitted)).GetProperty("id").GetString()!;
        var decided = await banker.PostAsync($"/api/v1/applications/{applicationId}/decision", Samples.Approve(Principal));
        decided.StatusCode.Should().Be(HttpStatusCode.OK);
        var version = (await WorkflowClient.JsonAsync(decided)).GetProperty("termsVersion").GetInt32();

        var id = new LoanApplicationId(Guid.Parse(applicationId));
        var correlation = Guid.NewGuid();
        var origination = factory.Services.GetRequiredService<IOriginationModule>();
        var accepted = await origination.AcceptTermsAsync(new AcceptTerms(Guid.NewGuid(), id, version, correlation), CancellationToken.None);
        accepted.IsSuccess.Should().BeTrue();

        var terms = new AcceptedLoanTerms(
            Money.Create(10_000m, "EUR").Value, new Percentage(5m), LoanTerm.FromMonths(24));
        var registered = await Servicing.RegisterDisbursementIntentAsync(
            new RegisterDisbursementIntent(Guid.NewGuid(), id.Value, version, WorkflowApiFactory.Product, terms, correlation),
            CancellationToken.None);
        registered.IsSuccess.Should().BeTrue();
        return (applicationId, registered.Value.Id.Value.ToString("D"));
    }

    /// <summary>A loan in state <c>Disbursed</c>, created through the disbursement endpoint.</summary>
    internal async Task<string> DisbursedLoanAsync()
    {
        var (_, intentId) = await PendingIntentAsync();
        var response = await banker.PostAsync(
            $"/api/v1/disbursement-intents/{intentId}/disbursement",
            new { disbursementDate = DisbursementDate, firstPaymentDate = FirstPaymentDate });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await WorkflowClient.JsonAsync(response)).GetProperty("loanId").GetString()!;
    }

    /// <summary>A loan in state <c>Active</c>.</summary>
    internal async Task<string> ActiveLoanAsync()
    {
        var loanId = await DisbursedLoanAsync();
        var response = await banker.PostAsync($"/api/v1/loans/{loanId}/activation", new { effectiveDate = ActivationDate });
        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        return loanId;
    }
}
