import { NextRequest, NextResponse } from "next/server";

import { apiUrl, accessTokenFor, sessionIdFrom } from "@/lib/auth";

import { FORWARDED_REQUEST_HEADERS, matchRoute, RETURNED_RESPONSE_HEADERS } from "../allowlist";

/**
 * The same-origin gateway for client components (ADR-0014, D4). It checks the route against an allow-list, attaches
 * the session's bearer token on the server and forwards the call to the API. The browser never holds a token, and
 * because the call is same-origin the API needs no CORS policy.
 */

export const dynamic = "force-dynamic";

type Context = { params: Promise<{ path: string[] }> };

const STATE_CHANGING = new Set(["POST", "PUT", "PATCH", "DELETE"]);

function problem(status: number, title: string): NextResponse {
  return NextResponse.json({ title, status }, {
    status,
    headers: { "content-type": "application/problem+json", "cache-control": "private, no-store" },
  });
}

function sameOrigin(request: NextRequest): boolean {
  const origin = request.headers.get("origin");
  return origin !== null && origin === request.nextUrl.origin;
}

async function forward(request: NextRequest, context: Context): Promise<NextResponse> {
  const { path } = await context.params;
  const match = matchRoute(request.method, path);
  if (!match.allowed) {
    return match.reason === "not-found" ? problem(404, "Not found") : problem(405, "Method not allowed");
  }

  // A cross-site form post would carry the session cookie, so a state change must come from our own origin.
  if (STATE_CHANGING.has(request.method) && !sameOrigin(request)) {
    return problem(403, "Cross-origin request refused");
  }

  const sid = await sessionIdFrom(request);
  const token = sid ? await accessTokenFor(sid) : null;
  if (!token) {
    return problem(401, "Not signed in");
  }

  const headers = new Headers();
  for (const name of FORWARDED_REQUEST_HEADERS) {
    const value = request.headers.get(name);
    if (value !== null) {
      headers.set(name, value);
    }
  }
  headers.set("authorization", `Bearer ${token}`);

  const hasBody = STATE_CHANGING.has(request.method);
  const upstream = await fetch(`${apiUrl()}/api/v1/${match.path}${request.nextUrl.search}`, {
    method: request.method,
    headers,
    body: hasBody ? await request.arrayBuffer() : undefined,
    redirect: "manual",
    cache: "no-store",
  });

  const response = new NextResponse(upstream.status === 204 || upstream.status === 304 ? null : upstream.body, {
    status: upstream.status,
  });
  for (const name of RETURNED_RESPONSE_HEADERS) {
    const value = upstream.headers.get(name);
    if (value !== null) {
      response.headers.set(name, value);
    }
  }
  const location = upstream.headers.get("location");
  if (location !== null) {
    // The API's own address is not the browser's. Point a created resource back at the proxy.
    response.headers.set("location", location.replace(/^(https?:\/\/[^/]+)?\/api\/v1\//, "/api/proxy/"));
  }
  response.headers.set("cache-control", "private, no-store");
  return response;
}

export { forward as GET, forward as POST };
