import Link from "next/link";

import { PayoffForm } from "@/components/domain/action-forms";
import { Fact, Facts, LoanStateBadge, MoneyText, PageHeader, Section } from "@/components/domain/display";
import { apiGet, apiTry } from "@/components/domain/server-api";
import { describeProblem, formatDate, type Loan, type PayoffQuote } from "@/lib/api";

export const dynamic = "force-dynamic";

/** Quote first, then execute for exactly the quoted total. The API refuses a stale quote (`payoff-quote-stale`). */
export default async function PayoffPage({
  params,
  searchParams,
}: {
  params: Promise<{ id: string }>;
  searchParams: Promise<Record<string, string | string[] | undefined>>;
}) {
  const { id } = await params;
  const raw = (await searchParams).payoffDate;
  const payoffDate = typeof raw === "string" ? raw : "";
  const loan = await apiGet<Loan>(`loans/${id}`);
  const quote = payoffDate ? await apiTry<PayoffQuote>(`loans/${id}/payoff-quote`, { payoffDate }) : null;

  return (
    <>
      <PageHeader
        title={`Payoff — loan ${loan.id.slice(0, 8)}`}
        subtitle={<Link className="underline" href={`/loans/${loan.id}`}>Back to the loan</Link>}
        actions={<LoanStateBadge state={loan.state} />}
      />

      <Section title="1. Request a quote">
        <form method="get" className="flex items-end gap-3 text-sm">
          <label className="block">
            <span className="mb-1 block font-medium">Payoff date</span>
            <input type="date" name="payoffDate" required defaultValue={payoffDate} className="h-10 rounded-md border border-border bg-background px-3" />
          </label>
          <button type="submit" className="h-10 rounded-md border border-border px-4 hover:bg-muted">Get quote</button>
        </form>
      </Section>

      {quote && !quote.ok ? (
        <p role="alert" className="mb-8 text-sm text-red-700 dark:text-red-300">{describeProblem(quote.problem)}</p>
      ) : null}

      {quote?.ok ? (
        <>
          <Section title="Quote" description={`For ${formatDate(quote.value.payoffDate)}. It is computed by Servicing; this page does not recalculate it.`}>
            <Facts>
              <Fact label="Principal"><MoneyText money={quote.value.principal} /></Fact>
              <Fact label="Past-due interest"><MoneyText money={quote.value.pastDueInterest} /></Fact>
              <Fact label="Current interest"><MoneyText money={quote.value.currentInterest} /></Fact>
              <Fact label="Fees"><MoneyText money={quote.value.fees} /></Fact>
              <Fact label="Total"><strong><MoneyText money={quote.value.total} /></strong></Fact>
            </Facts>
          </Section>
          <Section title="2. Execute">
            <PayoffForm loanId={loan.id} payoffDate={quote.value.payoffDate} quotedTotal={quote.value.total} />
          </Section>
        </>
      ) : null}
    </>
  );
}
