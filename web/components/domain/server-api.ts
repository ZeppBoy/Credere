import "server-only";

import { getToken } from "next-auth/jwt";
import { cookies } from "next/headers";
import { notFound, redirect } from "next/navigation";
import type { NextRequest } from "next/server";

import { accessTokenFor, apiUrl } from "@/lib/auth";
import type { Problem } from "@/lib/api";

/**
 * Reads from `Credere.Api` on behalf of a server component. The session cookie holds only an opaque id; the
 * bearer token is looked up here on the server and attached to the call, so it never appears in a page, a prop
 * or a browser bundle (ADR-0014).
 */

/** A GET against `/api/v1`. A missing session sends the user to sign in; an unknown record is the 404 page. */
export async function apiGet<T>(path: string, query?: Record<string, string | readonly string[] | undefined>): Promise<T> {
  const token = await bearerToken();
  if (!token) {
    redirect("/api/auth/signin");
  }

  const response = await fetch(buildUrl(path, query), {
    headers: { authorization: `Bearer ${token}`, accept: "application/json" },
    cache: "no-store",
  });

  if (response.status === 401) {
    redirect("/api/auth/signin");
  }
  if (response.status === 404) {
    notFound();
  }
  if (!response.ok) {
    // The status and the correlation id are enough to find the cause in the API's logs. The body may not be shown.
    const correlation = response.headers.get("x-correlation-id") ?? "none";
    throw new Error(`The API answered ${response.status} for GET /${path} (correlation ${correlation}).`);
  }
  return (await response.json()) as T;
}

/**
 * A GET whose business failures the page shows itself, such as a payoff quote the API refuses: a 4xx other than
 * 401 comes back as a problem instead of an error page.
 */
export async function apiTry<T>(
  path: string,
  query?: Record<string, string | readonly string[] | undefined>,
): Promise<{ ok: true; value: T } | { ok: false; status: number; problem: Partial<Problem> & { title: string } }> {
  const token = await bearerToken();
  if (!token) {
    redirect("/api/auth/signin");
  }
  const response = await fetch(buildUrl(path, query), {
    headers: { authorization: `Bearer ${token}`, accept: "application/json" },
    cache: "no-store",
  });
  if (response.status === 401) {
    redirect("/api/auth/signin");
  }
  if (response.status === 404) {
    notFound();
  }
  if (response.ok) {
    return { ok: true, value: (await response.json()) as T };
  }
  if (response.status >= 500) {
    throw new Error(`The API answered ${response.status} for GET /${path} (correlation ${response.headers.get("x-correlation-id") ?? "none"}).`);
  }
  const problem = (await response.json().catch(() => null)) as Partial<Problem> | null;
  return { ok: false, status: response.status, problem: { ...problem, title: problem?.title ?? "The request was refused." } };
}

function buildUrl(path: string, query?: Record<string, string | readonly string[] | undefined>): URL {
  const url = new URL(`${apiUrl()}/api/v1/${path}`);
  for (const [name, value] of Object.entries(query ?? {})) {
    for (const item of typeof value === "string" ? [value] : (value ?? [])) {
      if (item !== "") {
        url.searchParams.append(name, item);
      }
    }
  }
  return url;
}

async function bearerToken(): Promise<string | null> {
  const store = await cookies();
  // next-auth reads the session cookie from `cookies` and `headers` of whatever request-like object it is given.
  const request = { cookies: store, headers: new Headers() } as unknown as NextRequest;
  const token = await getToken({ req: request, secret: process.env.NEXTAUTH_SECRET });
  const sid = typeof token?.sid === "string" ? token.sid : null;
  return sid ? accessTokenFor(sid) : null;
}
