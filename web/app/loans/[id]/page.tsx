import Link from "next/link";

import { ActivateForm, PaymentForm } from "@/components/domain/action-forms";
import { EmptyState, Fact, Facts, LoanStateBadge, MoneyText, PageHeader, Section, Table, Td, Th } from "@/components/domain/display";
import { apiGet } from "@/components/domain/server-api";
import { formatDate, formatDaysPastDue, formatInstant, formatPercent, type Loan, type Page, type Schedule, type TimelineEntry } from "@/lib/api";

export const dynamic = "force-dynamic";

export default async function LoanPage({ params }: { params: Promise<{ id: string }> }) {
  const { id } = await params;
  const [loan, schedule, timeline] = await Promise.all([
    apiGet<Loan>(`loans/${id}`),
    apiGet<Schedule>(`loans/${id}/schedule`),
    apiGet<Page<TimelineEntry>>(`loans/${id}/timeline`, { limit: "50" }),
  ]);
  const currency = loan.principal.currency;
  const closed = loan.state === "PaidOff" || loan.state === "WrittenOff" || loan.state === "Recovered";
  // The API returns the timeline newest first. A page reads better oldest first.
  const entries = [...timeline.items].reverse();

  return (
    <>
      <PageHeader
        title={`Loan ${loan.id.slice(0, 8)}`}
        subtitle={<>{loan.product} · application <Link className="underline" href={`/applications/${loan.sourceReference}`}>{loan.sourceReference.slice(0, 8)}</Link></>}
        actions={<LoanStateBadge state={loan.state} />}
      />

      <Section title="Balances" description="As Servicing computed them through the accrued date.">
        <Facts>
          <Fact label="Principal"><MoneyText money={loan.principal} /></Fact>
          <Fact label="Remaining principal"><MoneyText money={loan.remainingPrincipal} /></Fact>
          <Fact label="Current interest"><MoneyText money={loan.currentInterest} /></Fact>
          <Fact label="Past-due interest"><MoneyText money={loan.pastDueInterest} /></Fact>
          <Fact label="Fees outstanding"><MoneyText money={loan.feesOutstanding} /></Fact>
          <Fact label="Accrued through">{formatDate(loan.accruedThroughDate)}</Fact>
          <Fact label="Days past due">{formatDaysPastDue(loan.daysPastDue)}</Fact>
        </Facts>
      </Section>

      <Section title="Terms">
        <Facts>
          <Fact label="Nominal rate">{formatPercent(loan.nominalRatePercent)} per year</Fact>
          <Fact label="Day count">{loan.dayCountConvention}</Fact>
          <Fact label="Term">{loan.termMonths} months</Fact>
          <Fact label="Frequency">{loan.frequency}</Fact>
          <Fact label="Repayment">{loan.repayment}</Fact>
          <Fact label="Disbursed">{formatDate(loan.disbursementDate)}</Fact>
          <Fact label="First payment">{formatDate(loan.firstPaymentDate)}</Fact>
          <Fact label="Past-due after / default after">{loan.pastDueThreshold} / {loan.defaultThreshold} days</Fact>
        </Facts>
      </Section>

      <Section title="Actions">
        <div className="grid gap-6 lg:grid-cols-2">
          {loan.state === "Disbursed" ? <ActivateForm loanId={loan.id} /> : null}
          {loan.state !== "Disbursed" ? <PaymentForm loanId={loan.id} currency={currency} closed={closed} /> : null}
          {!closed ? (
            <div className="max-w-xl rounded-md border border-border p-4">
              <h3 className="font-semibold">Pay off the loan</h3>
              <p className="mt-1 text-sm text-muted-foreground">Request a quote for a date, then execute it for exactly that total.</p>
              <Link className="mt-3 inline-block text-sm underline" href={`/loans/${loan.id}/payoff`}>Open payoff</Link>
            </div>
          ) : null}
        </div>
        {closed ? <EmptyState>This loan is {loan.state === "PaidOff" ? "paid off" : "closed"}; no action is available.</EmptyState> : null}
        {loan.state === "Disbursed" ? <p className="mt-3 text-sm text-muted-foreground">Payments are accepted once the loan is activated.</p> : null}
      </Section>

      <Section title="Lifecycle timeline">
        {entries.length === 0 ? (
          <EmptyState>No events yet.</EmptyState>
        ) : (
          <Table>
            <thead><tr><Th>Event</Th><Th>Business date</Th><Th>Recorded</Th></tr></thead>
            <tbody>
              {entries.map((entry) => (
                <tr key={entry.version}>
                  <Td>{entry.eventType}</Td>
                  <Td>{formatDate(entry.occurredAt)}</Td>
                  <Td className="whitespace-nowrap">{formatInstant(entry.recordedAt)}</Td>
                </tr>
              ))}
            </tbody>
          </Table>
        )}
        {timeline.nextOffset !== null ? <p className="mt-2 text-sm text-muted-foreground">Showing the latest 50 events.</p> : null}
      </Section>

      <Section title="Repayment schedule" description="The original schedule, as generated at disbursement.">
        <Table>
          <thead>
            <tr>
              <Th align="right">#</Th><Th>Date</Th><Th align="right">Opening</Th><Th align="right">Interest</Th><Th align="right">Principal</Th>
              <Th align="right">Payment</Th><Th align="right">Closing</Th>
            </tr>
          </thead>
          <tbody>
            {schedule.rows.map((row) => (
              <tr key={String(row.index)}>
                <Td align="right">{String(row.index)}</Td>
                <Td className="whitespace-nowrap">{formatDate(row.paymentDate)}</Td>
                <Td align="right"><MoneyText money={row.openingBalance} /></Td>
                <Td align="right"><MoneyText money={row.interestDue} /></Td>
                <Td align="right"><MoneyText money={row.principalDue} /></Td>
                <Td align="right"><MoneyText money={row.totalPayment} /></Td>
                <Td align="right"><MoneyText money={row.closingBalance} /></Td>
              </tr>
            ))}
          </tbody>
        </Table>
      </Section>
    </>
  );
}
