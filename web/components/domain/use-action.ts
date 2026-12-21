"use client";

import { useRouter } from "next/navigation";
import { useRef, useState, useTransition } from "react";

import { describeProblem, postAction, type ActionResult } from "@/lib/api";

export interface ActionState {
  pending: boolean;
  /** A line describing a failure, or null. */
  error: string | null;
  /** Messages by camelCase field name from a 400 validation problem. */
  fieldErrors: Record<string, string[]>;
  /** A line describing a success, or null. */
  done: string | null;
}

/**
 * Runs one workbench action: posts through the proxy with one idempotency key per user action, then refreshes the
 * server components so the page shows the new state. The key is kept while the outcome is unknown (the network
 * failed, a 5xx or a 409 conflict), so a retry returns the first outcome, and replaced once the API has answered
 * definitively, because the next attempt may carry different input.
 */
export function useAction<T>(path: string, successMessage: string) {
  const router = useRouter();
  const [refreshing, startTransition] = useTransition();
  const key = useRef<string | null>(null);
  const [state, setState] = useState<Omit<ActionState, "pending">>({ error: null, fieldErrors: {}, done: null });
  const [posting, setPosting] = useState(false);

  async function run(body: unknown): Promise<ActionResult<T>> {
    key.current ??= crypto.randomUUID();
    setPosting(true);
    setState({ error: null, fieldErrors: {}, done: null });
    const result = await postAction<T>(path, body, key.current);
    setPosting(false);

    const outcomeUnknown = !result.ok && (result.status === 0 || result.status === 409 || result.status >= 500);
    if (!outcomeUnknown) {
      key.current = null;
    }

    if (result.ok) {
      setState({ error: null, fieldErrors: {}, done: successMessage });
      startTransition(() => router.refresh());
    } else {
      setState({ error: describeProblem(result.problem), fieldErrors: result.fieldErrors, done: null });
    }
    return result;
  }

  return { run, state: { ...state, pending: posting || refreshing } satisfies ActionState };
}
