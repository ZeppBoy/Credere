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
  /**
   * True while an earlier submission has an unknown outcome. The next submit sends that submission again, unchanged,
   * under its idempotency key, whatever the form now holds.
   */
  retrying: boolean;
  /** Drops the unknown submission so the next submit is a new one. Only for when the earlier one is known not to have gone through. */
  discard: () => void;
}

/**
 * Runs one workbench action: posts through the proxy with one idempotency key per user action, then refreshes the
 * server components so the page shows the new state. While the outcome is unknown (the network failed, a 5xx or a
 * 409 conflict) the key is kept together with the body it was first sent with, and a retry sends that same body again,
 * so an edit made in between cannot be replayed against the first outcome and reported as the edited request. The
 * pair is dropped once the API has answered definitively, because the next attempt may carry different input.
 */
export function useAction<T>(path: string, successMessage: string) {
  const router = useRouter();
  const [refreshing, startTransition] = useTransition();
  const unknown = useRef<{ key: string; body: unknown } | null>(null);
  const [retrying, setRetrying] = useState(false);
  const [state, setState] = useState<Pick<ActionState, "error" | "fieldErrors" | "done">>({ error: null, fieldErrors: {}, done: null });
  const [posting, setPosting] = useState(false);

  async function run(body: unknown): Promise<ActionResult<T>> {
    const submission = unknown.current ?? { key: crypto.randomUUID(), body };
    setPosting(true);
    setState({ error: null, fieldErrors: {}, done: null });
    const result = await postAction<T>(path, submission.body, submission.key);
    setPosting(false);

    const outcomeUnknown = !result.ok && (result.status === 0 || result.status === 409 || result.status >= 500);
    unknown.current = outcomeUnknown ? submission : null;
    setRetrying(outcomeUnknown);

    if (result.ok) {
      setState({ error: null, fieldErrors: {}, done: successMessage });
      startTransition(() => router.refresh());
    } else {
      setState({ error: describeProblem(result.problem), fieldErrors: result.fieldErrors, done: null });
    }
    return result;
  }

  function discard() {
    unknown.current = null;
    setRetrying(false);
    setState({ error: null, fieldErrors: {}, done: null });
  }

  return { run, state: { ...state, retrying, discard, pending: posting || refreshing } satisfies ActionState };
}
