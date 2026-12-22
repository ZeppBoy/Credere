"use client";

import { useRouter } from "next/navigation";
import { useState } from "react";

import { formatMoney, isAmountInput, type Money, type PaymentAllocation } from "@/lib/api";
import { Field, FormShell, TextInput } from "./form-parts";
import { useAction } from "./use-action";

/** Reads a named text field from a submitted form. */
function text(form: FormData, name: string): string {
  const value = form.get(name);
  return typeof value === "string" ? value.trim() : "";
}

/** A message for a field the browser's own checks cannot cover, shown the way the API's validation errors are. */
type Local = Record<string, string[]>;

const DATE_HINT = "yyyy-mm-dd";

export function DecisionForm({ applicationId, currency }: { applicationId: string; currency: string }) {
  const { run, state } = useAction<unknown>(`applications/${applicationId}/decision`, "Decision recorded.");
  const [outcome, setOutcome] = useState("Approve");
  const [local, setLocal] = useState<Local>({});

  async function submit(form: FormData) {
    const errors: Local = {};
    const body: Record<string, unknown> = { outcome, rationale: text(form, "rationale") };
    if (outcome === "Approve") {
      const amount = text(form, "finalPrincipal");
      const term = Number(text(form, "finalTermMonths"));
      if (!isAmountInput(amount)) errors["finalTerms.principal"] = ["Enter an amount with at most two decimals."];
      if (!Number.isInteger(term) || term < 1) errors["finalTerms.termMonths"] = ["Enter a whole number of months."];
      if (!/^\d{1,3}(\.\d{1,6})?$/.test(text(form, "finalRate"))) errors["finalTerms.nominalRatePercent"] = ["Enter the rate in percent, such as 5.25."];
      body.finalTerms = { principal: { amount, currency }, nominalRatePercent: text(form, "finalRate"), termMonths: term };
    }
    setLocal(errors);
    if (Object.keys(errors).length === 0) {
      await run(body);
    }
  }

  const errors = (name: string) => [...(local[name] ?? []), ...(state.fieldErrors[name] ?? [])];

  return (
    <FormShell
      title="Underwriting decision"
      description="Approve with the final terms, decline, or send to human review. The borrower's acceptance and the treasury's disbursement are separate steps."
      state={state}
      submitLabel="Record decision"
      onSubmit={submit}
    >
      <Field label="Outcome" name="outcome">
        <select
          id="outcome"
          value={outcome}
          onChange={(event) => setOutcome(event.target.value)}
          className="h-10 w-full rounded-md border border-border bg-background px-3 text-sm"
        >
          <option value="Approve">Approve</option>
          <option value="Decline">Decline</option>
          <option value="HumanReview">Human review</option>
        </select>
      </Field>
      <Field label="Rationale" name="rationale" errors={errors("rationale")} hint="A short reason. Do not include personal data.">
        <textarea
          id="rationale"
          name="rationale"
          required
          rows={3}
          className="w-full rounded-md border border-border bg-background px-3 py-2 text-sm"
        />
      </Field>
      {outcome === "Approve" ? (
        <>
          <Field label={`Principal (${currency})`} name="finalPrincipal" errors={errors("finalTerms.principal")}>
            <TextInput name="finalPrincipal" inputMode="decimal" required />
          </Field>
          <Field label="Nominal rate (% per year)" name="finalRate" errors={errors("finalTerms.nominalRatePercent")}>
            <TextInput name="finalRate" inputMode="decimal" required />
          </Field>
          <Field label="Term (months)" name="finalTermMonths" errors={errors("finalTerms.termMonths")}>
            <TextInput name="finalTermMonths" inputMode="numeric" required />
          </Field>
        </>
      ) : null}
      {state.fieldErrors["finalTerms"] ? <p className="text-sm text-red-700">{state.fieldErrors["finalTerms"].join(" ")}</p> : null}
    </FormShell>
  );
}

export function DisburseForm({ intentId }: { intentId: string }) {
  const router = useRouter();
  const { run, state } = useAction<{ loanId: string }>(`disbursement-intents/${intentId}/disbursement`, "Disbursement confirmed.");

  async function submit(form: FormData) {
    const result = await run({ disbursementDate: text(form, "disbursementDate"), firstPaymentDate: text(form, "firstPaymentDate") });
    if (result.ok && result.body?.loanId) {
      router.push(`/loans/${result.body.loanId}`);
    }
  }

  return (
    <FormShell
      title="Confirm disbursement"
      description="The treasury step. It creates the loan and its schedule from the accepted terms."
      state={state}
      submitLabel="Confirm disbursement"
      onSubmit={submit}
    >
      <Field label="Disbursement date" name="disbursementDate" errors={state.fieldErrors.disbursementDate} hint={DATE_HINT}>
        <TextInput name="disbursementDate" type="date" required />
      </Field>
      <Field label="First payment date" name="firstPaymentDate" errors={state.fieldErrors.firstPaymentDate} hint={DATE_HINT}>
        <TextInput name="firstPaymentDate" type="date" required />
      </Field>
    </FormShell>
  );
}

export function ActivateForm({ loanId }: { loanId: string }) {
  const { run, state } = useAction<unknown>(`loans/${loanId}/activation`, "Loan activated.");
  return (
    <FormShell
      title="Activate loan"
      description="Allowed once, before the first payment."
      state={state}
      submitLabel="Activate"
      onSubmit={(form) => void run({ effectiveDate: text(form, "effectiveDate") })}
    >
      <Field label="Effective date" name="effectiveDate" errors={state.fieldErrors.effectiveDate} hint={DATE_HINT}>
        <TextInput name="effectiveDate" type="date" required />
      </Field>
    </FormShell>
  );
}

/**
 * The payment form, and the allocation of the last payment it recorded. The component stays mounted when that payment
 * pays the loan off, so `closed` hides the fields but not the result, and an overpayment is never lost to a refresh.
 */
export function PaymentForm({ loanId, currency, closed }: { loanId: string; currency: string; closed: boolean }) {
  const { run, state } = useAction<{ allocation: PaymentAllocation }>(`loans/${loanId}/payments`, "Payment recorded.");
  const [local, setLocal] = useState<Local>({});
  const [allocation, setAllocation] = useState<PaymentAllocation | null>(null);

  async function submit(form: FormData) {
    const amount = text(form, "amount");
    if (!isAmountInput(amount)) {
      setLocal({ amount: ["Enter an amount with at most two decimals."] });
      return;
    }
    setLocal({});
    const result = await run({ amount: { amount, currency }, effectiveDate: text(form, "effectiveDate") });
    if (result.ok && result.body) {
      setAllocation(result.body.allocation);
    }
  }

  const excess = allocation !== null && /[1-9]/.test(allocation.excess.amount) ? allocation.excess : null;

  return (
    <>
      {closed ? null : (
        <FormShell
          title="Record a payment"
          description="The API allocates it: fees, past-due interest, current interest, then principal."
          state={state}
          submitLabel="Record payment"
          onSubmit={submit}
        >
          <Field label={`Amount (${currency})`} name="amount" errors={[...(local.amount ?? []), ...(state.fieldErrors.amount ?? [])]}>
            <TextInput name="amount" inputMode="decimal" required />
          </Field>
          <Field label="Effective date" name="effectiveDate" errors={state.fieldErrors.effectiveDate} hint={DATE_HINT}>
            <TextInput name="effectiveDate" type="date" required />
          </Field>
        </FormShell>
      )}
      {allocation ? (
        <div className="mt-4 max-w-xl space-y-1 rounded-md border border-border p-4 text-sm" role="status">
          <h3 className="font-semibold">Last payment, as allocated</h3>
          <p>
            Fees {formatMoney(allocation.feesAllocated)} · past-due interest {formatMoney(allocation.pastDueInterestAllocated)} ·
            current interest {formatMoney(allocation.currentInterestAllocated)} · principal {formatMoney(allocation.principalAllocated)}
          </p>
          <p>Principal still owed: {formatMoney(allocation.newRemainingPrincipal)}</p>
          {excess ? (
            <p className="font-medium text-amber-800 dark:text-amber-300">
              Overpayment of {formatMoney(excess)} awaits return to the borrower. The loan is paid off.
            </p>
          ) : null}
        </div>
      ) : null}
    </>
  );
}

export function PayoffForm({ loanId, payoffDate, quotedTotal }: { loanId: string; payoffDate: string; quotedTotal: Money }) {
  const router = useRouter();
  const { run, state } = useAction<unknown>(`loans/${loanId}/payoff`, "Payoff executed.");

  async function submit() {
    const result = await run({ payoffDate, quotedTotal });
    if (result.ok) {
      router.push(`/loans/${loanId}`);
    }
  }

  return (
    <FormShell
      title="Execute payoff"
      description={`Settles the loan for exactly the quoted total, ${formatMoney(quotedTotal)}, on ${payoffDate}. If the balance has changed since the quote, the API refuses and the quote must be requested again.`}
      state={state}
      submitLabel="Execute payoff"
      onSubmit={() => void submit()}
    >
      {state.error ? <p className="text-xs text-muted-foreground">Request a new quote if the totals differ.</p> : null}
    </FormShell>
  );
}
