import Link from "next/link";

import { EmptyState, LoanStateBadge, MoneyText, PageHeader, Pagination, Table, Td, Th } from "@/components/domain/display";
import { listParams } from "@/components/domain/list-params";
import { apiGet } from "@/components/domain/server-api";
import { LOAN_STATES, LOAN_STATE_LABELS, PAGE_SIZE, formatDate, formatDaysPastDue, type LoanSummary, type Page } from "@/lib/api";

export const dynamic = "force-dynamic";

export default async function LoansPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { query, filters, echo, offset } = listParams(await searchParams, ["state", "product", "disbursedFrom", "disbursedTo"]);
  const page = await apiGet<Page<LoanSummary>>("loans", query);
  const selected = new Set(filters.state ?? []);

  return (
    <>
      <PageHeader title="Loans" subtitle="Most recent disbursements first." />

      <form method="get" className="mb-6 flex flex-wrap items-end gap-4 text-sm">
        <fieldset>
          <legend className="mb-1 font-medium">State</legend>
          <div className="flex flex-wrap gap-3">
            {LOAN_STATES.map((state) => (
              <label key={state} className="flex items-center gap-1">
                <input type="checkbox" name="state" value={state} defaultChecked={selected.has(state)} />
                {LOAN_STATE_LABELS[state]}
              </label>
            ))}
          </div>
        </fieldset>
        <label className="block">
          <span className="mb-1 block font-medium">Product</span>
          <input name="product" defaultValue={filters.product?.[0] ?? ""} className="h-9 rounded-md border border-border bg-background px-2" />
        </label>
        <label className="block">
          <span className="mb-1 block font-medium">Disbursed from</span>
          <input type="date" name="disbursedFrom" defaultValue={filters.disbursedFrom?.[0] ?? ""} className="h-9 rounded-md border border-border bg-background px-2" />
        </label>
        <label className="block">
          <span className="mb-1 block font-medium">Disbursed to</span>
          <input type="date" name="disbursedTo" defaultValue={filters.disbursedTo?.[0] ?? ""} className="h-9 rounded-md border border-border bg-background px-2" />
        </label>
        <button type="submit" className="h-9 rounded-md border border-border px-3 hover:bg-muted">Filter</button>
        <Link href="/loans" className="pb-2 underline">Clear</Link>
      </form>

      {page.items.length === 0 ? (
        <EmptyState>No loans match.</EmptyState>
      ) : (
        <Table>
          <thead>
            <tr><Th>Loan</Th><Th>Product</Th><Th>State</Th><Th>Disbursed</Th><Th align="right">Days past due</Th><Th align="right">Principal</Th><Th align="right">Remaining</Th></tr>
          </thead>
          <tbody>
            {page.items.map((loan) => (
              <tr key={loan.id}>
                <Td><Link className="underline" href={`/loans/${loan.id}`}>{loan.id.slice(0, 8)}</Link></Td>
                <Td>{loan.product}</Td>
                <Td><LoanStateBadge state={loan.state} /></Td>
                <Td className="whitespace-nowrap">{formatDate(loan.disbursementDate)}</Td>
                <Td align="right">{formatDaysPastDue(loan.daysPastDue)}</Td>
                <Td align="right"><MoneyText money={loan.principal} /></Td>
                <Td align="right"><MoneyText money={loan.remainingPrincipal} /></Td>
              </tr>
            ))}
          </tbody>
        </Table>
      )}
      <Pagination basePath="/loans" params={echo} offset={offset} limit={PAGE_SIZE} nextOffset={page.nextOffset} />
    </>
  );
}
