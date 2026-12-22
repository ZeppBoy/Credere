import Link from "next/link";

import { DecisionForm, DisburseForm } from "@/components/domain/action-forms";
import { ApplicationStateBadge, EmptyState, Fact, Facts, MoneyText, PageHeader, Section } from "@/components/domain/display";
import { HandoffPoll } from "@/components/domain/handoff-poll";
import { apiGet } from "@/components/domain/server-api";
import { formatDate, formatInstant, formatPercent, type Application, type DisbursementIntent, type Page } from "@/lib/api";

export const dynamic = "force-dynamic";

/**
 * Three separate steps with their own permissions: the underwriting decision, the borrower's acceptance, and the
 * treasury's confirmation of disbursement. None of them triggers another.
 */
export default async function ApplicationPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const application = await apiGet<Application>(`applications/${id}`);
  const intents = await apiGet<Page<DisbursementIntent>>("disbursement-intents", { sourceReference: id, limit: "1" });
  const intent = intents.items[0] ?? null;
  const decidable = application.state === "Submitted" || application.state === "UnderReview";

  return (
    <>
      <PageHeader
        title={application.applicant.fullName}
        subtitle={<>Application {application.id} · {application.product} · submitted {formatInstant(application.submittedAt)}</>}
        actions={<ApplicationStateBadge state={application.state} />}
      />

      <Section title="Terms">
        <Facts>
          <Fact label="Requested principal"><MoneyText money={application.requestedTerms.principal} /></Fact>
          <Fact label="Requested term">{application.requestedTerms.termMonths} months</Fact>
          {application.decidedTerms ? (
            <>
              <Fact label="Decided principal"><MoneyText money={application.decidedTerms.principal} /></Fact>
              <Fact label="Decided rate">{formatPercent(application.decidedTerms.nominalRatePercent)} per year</Fact>
              <Fact label="Decided term">{application.decidedTerms.termMonths} months</Fact>
            </>
          ) : null}
          <Fact label="Terms version">{application.termsVersion}</Fact>
          {application.lastOutcome ? <Fact label="Last outcome">{application.lastOutcome}</Fact> : null}
        </Facts>
        {application.lastRationale ? <p className="mt-3 text-sm"><span className="text-muted-foreground">Rationale:</span> {application.lastRationale}</p> : null}
      </Section>

      <Section title="Applicant">
        <Facts>
          <Fact label="Applicant id">{application.applicant.applicantId}</Fact>
          <Fact label="Date of birth">{formatDate(application.applicant.dateOfBirth)}</Fact>
          <Fact label="Country">{application.applicant.countryCode}</Fact>
          <Fact label="Monthly income"><MoneyText money={application.applicant.monthlyIncome} /></Fact>
          <Fact label="Monthly debt payments"><MoneyText money={application.applicant.monthlyDebtPayments} /></Fact>
        </Facts>
      </Section>

      <Section title="1. Underwriting decision">
        {decidable ? (
          <DecisionForm applicationId={application.id} currency={application.requestedTerms.principal.currency} />
        ) : (
          <EmptyState>
            {application.lastOutcome ? `Decided: ${application.lastOutcome}.` : "No decision is needed in this state."}
          </EmptyState>
        )}
      </Section>

      <Section title="2. Borrower acceptance">
        {application.state === "Approved" ? (
          <EmptyState>
            Waiting for the borrower to accept terms version {application.termsVersion}. Recording the acceptance from this
            screen is not available yet.
          </EmptyState>
        ) : application.state === "AcceptedByBorrower" ? (
          <EmptyState>The borrower accepted the terms.</EmptyState>
        ) : (
          <EmptyState>Not applicable until the application is approved.</EmptyState>
        )}
      </Section>

      <Section title="3. Disbursement">
        {intent ? (
          intent.state === "Pending" ? (
            <div className="space-y-4">
              <Facts>
                <Fact label="Principal"><MoneyText money={intent.terms.principal} /></Fact>
                <Fact label="Rate">{formatPercent(intent.terms.nominalRatePercent)} per year</Fact>
                <Fact label="Term">{intent.terms.termMonths} months</Fact>
                <Fact label="Accepted terms version">{intent.acceptedTermsVersion}</Fact>
              </Facts>
              <DisburseForm intentId={intent.id} />
            </div>
          ) : (
            <p className="text-sm">
              Disbursed.{" "}
              {intent.loanId ? <Link className="underline" href={`/loans/${intent.loanId}`}>Open the loan</Link> : null}
            </p>
          )
        ) : application.state === "AcceptedByBorrower" ? (
          <>
            <HandoffPoll />
            <EmptyState>Awaiting handoff. The disbursement appears here a moment after the acceptance is delivered. This page checks again for a short while; reload it if nothing appears.</EmptyState>
          </>
        ) : (
          <EmptyState>Not applicable until the borrower has accepted the terms.</EmptyState>
        )}
      </Section>
    </>
  );
}
