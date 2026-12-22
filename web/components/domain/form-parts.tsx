import { useRef, type ReactNode } from "react";

import { Button } from "@/components/ui/button";
import type { ActionState } from "./use-action";

const INPUT = "h-10 w-full rounded-md border border-border bg-background px-3 text-sm focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring";

export function Field({
  label,
  name,
  errors,
  hint,
  children,
}: {
  label: string;
  name: string;
  errors?: string[];
  hint?: string;
  children: ReactNode;
}) {
  return (
    <label className="block text-sm" htmlFor={name}>
      <span className="mb-1 block font-medium">{label}</span>
      {children}
      {hint ? <span className="mt-1 block text-xs text-muted-foreground">{hint}</span> : null}
      {errors?.map((message) => (
        <span key={message} className="mt-1 block text-xs text-red-700 dark:text-red-300" role="alert">
          {message}
        </span>
      ))}
    </label>
  );
}

export function TextInput(props: React.InputHTMLAttributes<HTMLInputElement> & { name: string }) {
  return <input id={props.name} className={INPUT} {...props} />;
}

export function FormShell({
  title,
  description,
  state,
  submitLabel,
  onSubmit,
  children,
}: {
  title: string;
  description?: string;
  state: ActionState;
  submitLabel: string;
  onSubmit: (form: FormData) => void;
  children: ReactNode;
}) {
  // The fields are locked while a request is in flight and while an earlier submission has an unknown outcome, and a
  // submit then repeats that submission, so what the banker sees is what the API receives.
  const last = useRef<FormData | null>(null);
  return (
    <form
      className="max-w-xl space-y-4 rounded-md border border-border p-4"
      onSubmit={(event) => {
        event.preventDefault();
        if (!state.retrying || last.current === null) {
          last.current = new FormData(event.currentTarget);
        }
        onSubmit(last.current);
      }}
    >
      <div>
        <h3 className="font-semibold">{title}</h3>
        {description ? <p className="mt-1 text-sm text-muted-foreground">{description}</p> : null}
      </div>
      <fieldset disabled={state.retrying || state.pending} className="space-y-4">{children}</fieldset>
      <div className="flex items-center gap-3">
        <Button type="submit" disabled={state.pending}>
          {state.pending ? "Working…" : state.retrying ? `Retry: ${submitLabel.toLowerCase()}` : submitLabel}
        </Button>
        {state.retrying && !state.pending ? (
          <Button type="button" variant="outline" onClick={state.discard}>
            Start over
          </Button>
        ) : null}
        {state.done ? <span className="text-sm text-emerald-800 dark:text-emerald-300" role="status">{state.done}</span> : null}
      </div>
      {state.error ? <p className="text-sm text-red-700 dark:text-red-300" role="alert">{state.error}</p> : null}
      {state.retrying ? (
        <p className="text-xs text-muted-foreground">
          The outcome of the last attempt is unknown. Retry sends it again unchanged and returns the first result if it went through. Start
          over only if you know it did not.
        </p>
      ) : null}
    </form>
  );
}
