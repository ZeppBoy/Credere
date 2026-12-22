"use client";

import { useRouter } from "next/navigation";
import { useEffect } from "react";

/** Waits before the next reload, in milliseconds. Bounded: the page stops asking after the last one. */
const BACKOFF_MS = [1000, 2000, 4000, 8000, 15000, 30000];

/**
 * Reloads the server components a few times with growing pauses while the disbursement intent for an accepted
 * application is still being handed over (docs/api.md, "Handoff"). It renders nothing and gives up after the last
 * pause; the empty state next to it tells the banker to reload by hand from then on.
 */
export function HandoffPoll() {
  const router = useRouter();

  useEffect(() => {
    let attempt = 0;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const next = () => {
      if (attempt >= BACKOFF_MS.length) return;
      timer = setTimeout(() => {
        attempt += 1;
        router.refresh();
        next();
      }, BACKOFF_MS[attempt]);
    };
    next();
    return () => clearTimeout(timer);
  }, [router]);

  return null;
}
