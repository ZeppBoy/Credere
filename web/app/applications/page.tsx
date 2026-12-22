import Link from "next/link";

import { ApplicationStateBadge, EmptyState, MoneyText, PageHeader, Pagination, Table, Td, Th } from "@/components/domain/display";
import { listParams } from "@/components/domain/list-params";
import { apiGet } from "@/components/domain/server-api";
import { APPLICATION_STATES, APPLICATION_STATE_LABELS, PAGE_SIZE, formatInstant, type ApplicationSummary, type Page } from "@/lib/api";

export const dynamic = "force-dynamic";

export default async function ApplicationsPage({ searchParams }: { searchParams: Promise<Record<string, string | string[] | undefined>> }) {
  const { query, filters, echo, offset } = listParams(await searchParams, ["state", "product"]);
  const page = await apiGet<Page<ApplicationSummary>>("applications", query);
  const selected = new Set(filters.state ?? []);

  return (
    <>
      <PageHeader title="Applications" subtitle="Newest submissions first." />

      <form method="get" className="mb-6 flex flex-wrap items-end gap-4 text-sm">
        <fieldset>
          <legend className="mb-1 font-medium">State</legend>
          <div className="flex flex-wrap gap-3">
            {APPLICATION_STATES.map((state) => (
              <label key={state} className="flex items-center gap-1">
                <input type="checkbox" name="state" value={state} defaultChecked={selected.has(state)} />
                {APPLICATION_STATE_LABELS[state]}
              </label>
            ))}
          </div>
        </fieldset>
        <label className="block">
          <span className="mb-1 block font-medium">Product</span>
          <input name="product" defaultValue={filters.product?.[0] ?? ""} className="h-9 rounded-md border border-border bg-background px-2" />
        </label>
        <button type="submit" className="h-9 rounded-md border border-border px-3 hover:bg-muted">Filter</button>
        <Link href="/applications" className="pb-2 underline">Clear</Link>
      </form>

      {page.items.length === 0 ? (
        <EmptyState>No applications match.</EmptyState>
      ) : (
        <Table>
          <thead>
            <tr><Th>Applicant</Th><Th>Product</Th><Th>State</Th><Th align="right">Requested</Th><Th align="right">Term</Th><Th>Submitted</Th></tr>
          </thead>
          <tbody>
            {page.items.map((application) => (
              <tr key={application.id}>
                <Td><Link className="underline" href={`/applications/${application.id}`}>{application.applicantName}</Link></Td>
                <Td>{application.product}</Td>
                <Td><ApplicationStateBadge state={application.state} /></Td>
                <Td align="right"><MoneyText money={application.requestedPrincipal} /></Td>
                <Td align="right">{application.requestedTermMonths} months</Td>
                <Td className="whitespace-nowrap">{formatInstant(application.submittedAt)}</Td>
              </tr>
            ))}
          </tbody>
        </Table>
      )}
      <Pagination basePath="/applications" params={echo} offset={offset} limit={PAGE_SIZE} nextOffset={page.nextOffset} />
    </>
  );
}
