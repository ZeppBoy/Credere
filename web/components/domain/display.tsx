import Link from "next/link";
import type { ReactNode } from "react";

import { cn } from "@/lib/utils";
import {
  APPLICATION_STATE_LABELS,
  LOAN_STATE_LABELS,
  formatMoney,
  type LoanApplicationState,
  type LoanState,
  type Money,
} from "@/lib/api";

type Tone = "neutral" | "good" | "warn" | "bad";

const TONES: Record<Tone, string> = {
  neutral: "bg-muted text-foreground",
  good: "bg-emerald-100 text-emerald-900 dark:bg-emerald-950 dark:text-emerald-200",
  warn: "bg-amber-100 text-amber-900 dark:bg-amber-950 dark:text-amber-200",
  bad: "bg-red-100 text-red-900 dark:bg-red-950 dark:text-red-200",
};

const APPLICATION_TONE: Record<LoanApplicationState, Tone> = {
  Submitted: "neutral",
  UnderReview: "warn",
  Approved: "good",
  AcceptedByBorrower: "good",
  Declined: "bad",
  Withdrawn: "neutral",
};

const LOAN_TONE: Record<LoanState, Tone> = {
  Disbursed: "neutral",
  Active: "good",
  InGrace: "warn",
  PastDue: "bad",
  Defaulted: "bad",
  WrittenOff: "bad",
  Restructured: "warn",
  Recovered: "neutral",
  PaidOff: "good",
};

function Badge({ tone, children }: { tone: Tone; children: ReactNode }) {
  return <span className={cn("inline-block rounded-full px-2 py-0.5 text-xs font-medium", TONES[tone])}>{children}</span>;
}

export function ApplicationStateBadge({ state }: { state: LoanApplicationState }) {
  return <Badge tone={APPLICATION_TONE[state]}>{APPLICATION_STATE_LABELS[state]}</Badge>;
}

export function LoanStateBadge({ state }: { state: LoanState }) {
  return <Badge tone={LOAN_TONE[state]}>{LOAN_STATE_LABELS[state]}</Badge>;
}

/** An amount, right-aligned and in tabular figures so columns line up. */
export function MoneyText({ money, className }: { money: Money; className?: string }) {
  return <span className={cn("tabular-nums whitespace-nowrap", className)}>{formatMoney(money)}</span>;
}

export function PageHeader({ title, subtitle, actions }: { title: string; subtitle?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-3">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
        {subtitle ? <p className="mt-1 text-sm text-muted-foreground">{subtitle}</p> : null}
      </div>
      {actions}
    </div>
  );
}

export function Section({ title, children, description }: { title: string; children: ReactNode; description?: ReactNode }) {
  return (
    <section className="mb-8">
      <h2 className="text-lg font-semibold">{title}</h2>
      {description ? <p className="mt-1 text-sm text-muted-foreground">{description}</p> : null}
      <div className="mt-3">{children}</div>
    </section>
  );
}

/** A label and value pair for the detail pages. */
export function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt className="text-xs uppercase tracking-wide text-muted-foreground">{label}</dt>
      <dd className="mt-0.5 text-sm">{children}</dd>
    </div>
  );
}

export function Facts({ children }: { children: ReactNode }) {
  return <dl className="grid grid-cols-2 gap-x-6 gap-y-4 sm:grid-cols-3 lg:grid-cols-4">{children}</dl>;
}

export function Table({ children }: { children: ReactNode }) {
  return (
    <div className="overflow-x-auto rounded-md border border-border">
      <table className="w-full text-left text-sm">{children}</table>
    </div>
  );
}

export function Th({ children, align }: { children?: ReactNode; align?: "right" }) {
  return (
    <th scope="col" className={cn("border-b border-border bg-muted px-3 py-2 font-medium", align === "right" && "text-right")}>
      {children}
    </th>
  );
}

export function Td({ children, align, className }: { children?: ReactNode; align?: "right"; className?: string }) {
  return <td className={cn("border-b border-border px-3 py-2 last:border-b-0", align === "right" && "text-right", className)}>{children}</td>;
}

export function EmptyState({ children }: { children: ReactNode }) {
  return <p className="rounded-md border border-dashed border-border px-4 py-6 text-center text-sm text-muted-foreground">{children}</p>;
}

/** Previous and next links for a bounded list. The API's `nextOffset` decides whether there is a next page. */
export function Pagination({
  basePath,
  params,
  offset,
  limit,
  nextOffset,
}: {
  basePath: string;
  params: URLSearchParams;
  offset: number;
  limit: number;
  nextOffset: null | number | string;
}) {
  const link = (target: number) => {
    const next = new URLSearchParams(params);
    if (target > 0) {
      next.set("offset", String(target));
    } else {
      next.delete("offset");
    }
    const query = next.toString();
    return query ? `${basePath}?${query}` : basePath;
  };
  const hasPrevious = offset > 0;
  const hasNext = nextOffset !== null;
  if (!hasPrevious && !hasNext) {
    return null;
  }
  return (
    <nav aria-label="Pages" className="mt-4 flex items-center justify-between text-sm">
      {hasPrevious ? <Link href={link(Math.max(0, offset - limit))} className="underline">Previous</Link> : <span />}
      {hasNext ? <Link href={link(Number(nextOffset))} className="underline">Next</Link> : <span />}
    </nav>
  );
}
