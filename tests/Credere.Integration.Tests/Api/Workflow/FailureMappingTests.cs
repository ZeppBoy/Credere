using System.Net;
using Credere.Core.Results;
using Credere.Modules.Origination;
using Credere.Modules.Origination.Application.Commands.AcceptTerms;
using Credere.Modules.Origination.Application.Commands.DecideApplication;
using Credere.Modules.Origination.Application.Commands.SubmitApplication;
using Credere.Modules.Origination.Application.Commands.WithdrawApplication;
using Credere.Modules.Origination.Application.Queries.GetApplication;
using Credere.Modules.Origination.Application.Queries.ListApplications;
using Credere.Modules.Origination.Contracts;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>
/// Unexpected failures (docs/api.md, Errors): an exception, or a <see cref="DomainError"/> the mapping does not know,
/// is a 500 that shows only the correlation id. A hand-written fake of the Origination port stands in, with no database.
/// </summary>
public sealed class FailureMappingTests : IDisposable
{
    private readonly WorkflowApiFactory _factory = new(
        connectionString: null,
        services => services.AddSingleton<IOriginationModule>(new FaultingOrigination()));

    [Fact]
    public async Task Exception_InAFacade_Returns500WithOnlyTheCorrelationId()
    {
        var client = new WorkflowClient(_factory.CreateClient(WorkflowClient.Banker));
        var correlation = Guid.NewGuid();

        var response = await client.GetAsync($"/api/v1/applications/{Guid.NewGuid()}", correlation);

        var problem = await ApplicationEndpointTests.AssertProblemAsync(response, HttpStatusCode.InternalServerError, "internal-error");
        problem.GetProperty("correlationId").GetString().Should().Be(correlation.ToString("D"));
        problem.TryGetProperty("detail", out _).Should().BeFalse("the body must not describe the failure");
        (await response.Content.ReadAsStringAsync()).Should().NotContain("deliberate fault");
    }

    [Fact]
    public async Task UnmappedDomainError_Returns500WithOnlyTheCorrelationId()
    {
        var client = new WorkflowClient(_factory.CreateClient(WorkflowClient.Banker));

        var response = await client.GetAsync("/api/v1/applications");

        var problem = await ApplicationEndpointTests.AssertProblemAsync(response, HttpStatusCode.InternalServerError, "internal-error");
        problem.TryGetProperty("detail", out _).Should().BeFalse();
        (await response.Content.ReadAsStringAsync()).Should().NotContain("unmapped-test-error");
    }

    public static TheoryData<DomainError, HttpStatusCode, string> Mapped => new()
    {
        { new ValidationError("limit", "bad"), HttpStatusCode.BadRequest, "validation" },
        { new NotFound("Application", Guid.Empty), HttpStatusCode.NotFound, "not-found" },
        { new ConcurrencyConflict("Application", Guid.Empty), HttpStatusCode.Conflict, "concurrency-conflict" },
        { new InvalidStateTransition("Approved", "Decide", "no"), HttpStatusCode.UnprocessableEntity, "invalid-state-transition" },
        { new ConflictingTerms("different terms"), HttpStatusCode.UnprocessableEntity, "conflicting-terms" },
        { new StaleTermsVersion(2, 1), HttpStatusCode.UnprocessableEntity, "stale-terms-version" },
    };

    [Theory]
    [MemberData(nameof(Mapped))]
    public async Task DomainError_IsMappedToItsOneStatus(DomainError error, HttpStatusCode status, string code)
    {
        using var factory = new WorkflowApiFactory(
            connectionString: null, services => services.AddSingleton<IOriginationModule>(new FaultingOrigination(error)));
        var client = new WorkflowClient(factory.CreateClient(WorkflowClient.Banker));

        var response = await client.GetAsync("/api/v1/applications");

        var problem = await ApplicationEndpointTests.AssertProblemAsync(response, status, code);
        if (error is ValidationError)
        {
            problem.GetProperty("errors").GetProperty("limit")[0].GetString().Should().Be("bad");
        }

        if (error is StaleTermsVersion)
        {
            problem.GetProperty("expected").GetInt32().Should().Be(2);
            problem.GetProperty("actual").GetInt32().Should().Be(1);
        }
    }

    public void Dispose() => _factory.Dispose();

    private sealed record UnmappedError() : DomainError("unmapped-test-error", "not mapped to any status");

    private sealed class FaultingOrigination(DomainError? listError = null) : IOriginationModule
    {
        public Task<ApplicationView?> GetAsync(LoanApplicationId id, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("deliberate fault");

        public Task<Result<IReadOnlyList<ApplicationView>, DomainError>> ListAsync(
            ApplicationListFilters filters, CancellationToken cancellationToken) =>
            Task.FromResult(Result<IReadOnlyList<ApplicationView>, DomainError>.Failure(listError ?? new UnmappedError()));

        public Task<Result<LoanApplicationId, DomainError>> SubmitAsync(SubmitApplication command, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<DecisionView, DomainError>> DecideAsync(DecideApplication command, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Unit, DomainError>> AcceptTermsAsync(AcceptTerms command, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Result<Unit, DomainError>> WithdrawAsync(WithdrawApplication command, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
