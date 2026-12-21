import Link from "next/link";

import { EmptyState, LoanStateBadge, MoneyText, PageHeader, Section, Table, Td, Th } from "@/components/domain/display";
import { apiGet } from "@/components/domain/server-api";
import { formatDaysPastDue, type ApplicationSummary, type DisbursementIntent, type LoanSummary, type Page } from "@/lib/api";

export const dynamic = "force-dynamic";

/** The dashboard is built from the list queries only. Portfolio totals arrive with Reporting in M4. */
export default async function Dashboard() {
  const [approved, intents, loans] = await Promise.all([
    apiGet<Page<ApplicationSummary>>("applications", { state: "Approved", limit: "10" }),
    apiGet<Page<DisbursementIntent>>("disbursement-intents", { state: "Pending", limit: "10" }),
    apiGet<Page<LoanSummary>>("loans", { state: ["PastDue", "InGrace"], limit: "10" }),
  ]);

  return (
    <>
      <PageHeader title="Dashboard" subtitle="What needs an operator next." />

      <Section title="Loans past due or in grace" description="Newest disbursements first. Open a loan to see its balances and record a payment.">
        {loans.items.length === 0 ? (
          <EmptyState>No loans are past due or in grace.</EmptyState>
        ) : (
          <Table>
            <thead>
              <tr><Th>Loan</Th><Th>Product</Th><Th>State</Th><Th align="right">Days past due</Th><Th align="right">Remaining principal</Th></tr>
            </thead>
            <tbody>
              {loans.items.map((loan) => (
                <tr key={loan.id}>
                  <Td><Link className="underline" href={`/loans/${loan.id}`}>{loan.id.slice(0, 8)}</Link></Td>
                  <Td>{loan.product}</Td>
                  <Td><LoanStateBadge state={loan.state} /></Td>
                  <Td align="right">{formatDaysPastDue(loan.daysPastDue)}</Td>
                  <Td align="right"><MoneyText money={loan.remainingPrincipal} /></Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
        {loans.nextOffset !== null ? <p className="mt-2 text-sm"><Link className="underline" href="/loans?state=PastDue&state=InGrace">See all</Link></p> : null}
      </Section>

      <Section title="Disbursements awaiting confirmation" description="Accepted applications whose loan has not been created yet.">
        {intents.items.length === 0 ? (
          <EmptyState>No disbursements are waiting.</EmptyState>
        ) : (
          <Table>
            <thead>
              <tr><Th>Application</Th><Th>Product</Th><Th align="right">Principal</Th><Th align="right">Term</Th></tr>
            </thead>
            <tbody>
              {intents.items.map((intent) => (
                <tr key={intent.id}>
                  <Td><Link className="underline" href={`/applications/${intent.sourceReference}`}>{intent.sourceReference.slice(0, 8)}</Link></Td>
                  <Td>{intent.product}</Td>
                  <Td align="right"><MoneyText money={intent.terms.principal} /></Td>
                  <Td align="right">{intent.terms.termMonths} months</Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Section>

      <Section title="Approved applications awaiting acceptance" description="Underwriting is done; the borrower has not accepted the terms yet.">
        {approved.items.length === 0 ? (
          <EmptyState>No approved application is waiting for acceptance.</EmptyState>
        ) : (
          <Table>
            <thead>
              <tr><Th>Applicant</Th><Th>Product</Th><Th align="right">Requested</Th><Th align="right">Term</Th></tr>
            </thead>
            <tbody>
              {approved.items.map((application) => (
                <tr key={application.id}>
                  <Td><Link className="underline" href={`/applications/${application.id}`}>{application.applicantName}</Link></Td>
                  <Td>{application.product}</Td>
                  <Td align="right"><MoneyText money={application.requestedPrincipal} /></Td>
                  <Td align="right">{application.requestedTermMonths} months</Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
      </Section>
    </>
  );
}
