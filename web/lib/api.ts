import type { components } from "@/lib/generated/api";

/**
 * The part of the API client that both server and client components may import: wire types taken from the
 * generated contract, display formatting, and the call a form makes through the same-origin proxy
 * (docs/frontend.md, "API contract"). Server-side reads live in `components/domain/server-api.ts`, because they need
 * the session's token and so must never reach a browser bundle.
 */

type Schemas = components["schemas"];

export type Money = Schemas["Money"];
export type ApplicationSummary = Schemas["ApplicationSummary"];
export type Application = Schemas["Application"];
export type DisbursementIntent = Schemas["DisbursementIntent"];
export type LoanSummary = Schemas["LoanSummary"];
export type Loan = Schemas["Loan"];
export type Schedule = Schemas["Schedule"];
export type TimelineEntry = Schemas["TimelineEntry"];
export type PayoffQuote = Schemas["PayoffQuote"];
export type PaymentAllocation = Schemas["PaymentAllocation"];
export type Problem = Schemas["Problem"];
export type LoanApplicationState = Schemas["LoanApplicationState"];
export type LoanState = Schemas["LoanState"];

/** A page of a list endpoint. `nextOffset` is null on the last page. */
export interface Page<T> {
  items: T[];
  nextOffset: null | number | string;
}

export const PAGE_SIZE = 25;

/** The pretty names of the enum members that read badly as one word. */
export const APPLICATION_STATE_LABELS: Record<LoanApplicationState, string> = {
  Submitted: "Submitted",
  UnderReview: "Under review",
  Approved: "Approved",
  AcceptedByBorrower: "Accepted by borrower",
  Declined: "Declined",
  Withdrawn: "Withdrawn",
};

export const LOAN_STATE_LABELS: Record<LoanState, string> = {
  Disbursed: "Disbursed",
  Active: "Active",
  InGrace: "In grace",
  PastDue: "Past due",
  Defaulted: "Defaulted",
  WrittenOff: "Written off",
  Restructured: "Restructured",
  Recovered: "Recovered",
  PaidOff: "Paid off",
};

export const APPLICATION_STATES = Object.keys(APPLICATION_STATE_LABELS) as LoanApplicationState[];
export const LOAN_STATES = Object.keys(LOAN_STATE_LABELS) as LoanState[];

/**
 * Formats a money amount for display, working on the decimal string. The amount is never converted to a number,
 * so no digit can be lost to floating point (docs/api.md, "Money"). Thousands are grouped with a thin space.
 */
export function formatMoney(money: Money): string {
  return `${groupDigits(money.amount)} ${money.currency}`;
}

/** Groups the integer digits of a decimal string in threes. A string that is not a decimal is returned unchanged. */
export function groupDigits(amount: string): string {
  const match = /^(-?)(\d+)(\.\d+)?$/.exec(amount);
  if (!match) {
    return amount;
  }
  const [, sign, whole, fraction = ""] = match;
  return `${sign}${whole.replace(/\B(?=(\d{3})+(?!\d))/g, " ")}${fraction}`;
}

/** True for an amount a person may type: digits with an optional point and at most two decimals. */
export function isAmountInput(value: string): boolean {
  return /^\d{1,15}(\.\d{1,2})?$/.test(value);
}

/** A rate for display. The wire value is a decimal string in percent units. */
export function formatPercent(percent: string): string {
  return `${percent}%`;
}

/** `2026-11-25` for a date, kept as the API sent it: it is a business date, so no time zone applies. */
export function formatDate(date: string): string {
  return date;
}

/** An instant such as `2026-11-25T09:00:00Z` as `2026-11-25 09:00 UTC`. Other values are returned unchanged. */
export function formatInstant(instant: string): string {
  const match = /^(\d{4}-\d{2}-\d{2})T(\d{2}:\d{2})/.exec(instant);
  return match ? `${match[1]} ${match[2]} UTC` : instant;
}

/** The days past due as the API returns them, which the generated type allows to be a string. */
export function formatDaysPastDue(days: null | number | string): string {
  return days === null ? "—" : String(days);
}

/** The outcome of an action: success, or the problem the API (or the proxy) answered with. */
export type ActionResult<T> =
  | { ok: true; status: number; body: T | null }
  | { ok: false; status: number; problem: Partial<Problem> & { title: string }; fieldErrors: Record<string, string[]> };

/**
 * Posts one action through `/api/proxy`. The caller makes one `Idempotency-Key` per user action and reuses it for
 * a retry of that action, so a double click or a retry returns the first outcome (docs/frontend.md).
 */
export async function postAction<T>(path: string, body: unknown, idempotencyKey: string): Promise<ActionResult<T>> {
  let response: Response;
  try {
    response = await fetch(`/api/proxy/${path}`, {
      method: "POST",
      headers: {
        "content-type": "application/json",
        accept: "application/json",
        "idempotency-key": idempotencyKey,
      },
      body: JSON.stringify(body),
      cache: "no-store",
    });
  } catch {
    return failure(0, { title: "The server could not be reached. Try again." });
  }

  if (response.ok) {
    // The API may already have committed. A body that is cut off or is not JSON says nothing about that, so it is an
    // unknown outcome (status 0), exactly like a failed request: the caller keeps the key and retries the same call.
    try {
      const text = await response.text();
      return { ok: true, status: response.status, body: text ? (JSON.parse(text) as T) : null };
    } catch {
      return failure(0, { title: "The response was interrupted. Retry to find out whether it went through." });
    }
  }

  const problem = await readProblem(response);
  return failure(response.status, problem);
}

function failure(status: number, problem: Partial<Problem> & { title: string }): ActionResult<never> {
  return { ok: false, status, problem, fieldErrors: problem.errors ?? {} };
}

async function readProblem(response: Response): Promise<Partial<Problem> & { title: string }> {
  if (response.status === 401) {
    return { title: "Your session has ended. Sign in again.", status: 401 };
  }
  if (response.status === 403) {
    return { title: "You do not have permission to do this.", status: 403 };
  }
  try {
    const parsed = (await response.json()) as Partial<Problem>;
    if (typeof parsed.title === "string") {
      return { ...parsed, title: parsed.title };
    }
  } catch {
    // Not a problem body. Fall through to the generic message.
  }
  return { title: `The request failed (${response.status}).`, status: response.status };
}

/** One line for a failed action: the API's detail when it has one, otherwise its title. */
export function describeProblem(problem: Partial<Problem> & { title: string }): string {
  const fields = Object.entries(problem.errors ?? {}).map(([field, messages]) => `${field}: ${messages.join(" ")}`);
  const detail = [problem.detail, ...fields].filter((part): part is string => Boolean(part)).join("; ");
  const base = detail ? `${problem.title}: ${detail}` : problem.title;
  return problem.correlationId ? `${base} (reference ${problem.correlationId})` : base;
}
