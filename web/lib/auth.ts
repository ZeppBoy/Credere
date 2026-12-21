import "server-only";

import { randomUUID } from "node:crypto";

import type { NextAuthOptions } from "next-auth";
import { getToken } from "next-auth/jwt";
import type { NextRequest } from "next/server";

/**
 * Server-side authentication (ADR-0014, D1/D4). Next-auth's session cookie holds only a random session id and its
 * expiry. The access and refresh tokens live in this process, in a store the browser can never reach, so a
 * script injected into a page cannot read them and no token is ever serialised into a cookie, a page or an API
 * response. The cost is that a restart of the Next.js process ends every session, which suits a single-node demo.
 */

const SESSION_SECONDS = 8 * 60 * 60;
const REFRESH_MARGIN_SECONDS = 30;
const SCOPES = [
  "openid",
  "profile",
  "offline_access",
  "credere.applications.read",
  "credere.applications.submit",
  "credere.applications.decide",
  "credere.applications.accept",
  "credere.loans.read",
  "credere.loans.disburse",
  "credere.loans.activate",
  "credere.loans.payments",
  "credere.loans.payoff",
  "credere.documents.read",
  "credere.documents.generate",
].join(" ");

interface StoredSession {
  accessToken: string;
  refreshToken: string | null;
  /** Epoch seconds at which the access token stops being valid. */
  accessExpiresAt: number;
  userName: string | null;
  /** The refresh in flight, shared by every caller of this session (single flight). */
  refreshing: Promise<StoredSession | null> | null;
}

const STORE_KEY = Symbol.for("credere.web.tokenStore");

/** One map per process. It sits on globalThis because route bundles and hot reloads each get their own module copy. */
function store(): Map<string, StoredSession> {
  const holder = globalThis as unknown as Record<symbol, Map<string, StoredSession> | undefined>;
  return (holder[STORE_KEY] ??= new Map<string, StoredSession>());
}

function setting(name: string, fallback?: string): string {
  const value = process.env[name] ?? fallback;
  if (!value) {
    throw new Error(`Environment variable ${name} is not set. See web/README.md, "Local sign-in".`);
  }
  return value;
}

/** The issuer's base URL, without a trailing slash. */
export function issuerUrl(): string {
  return setting("CREDERE_AUTH_ISSUER", "https://localhost:5001").replace(/\/+$/, "");
}

/** The API's base URL, without a trailing slash. */
export function apiUrl(): string {
  return setting("CREDERE_API_URL", "https://localhost:5001").replace(/\/+$/, "");
}

interface Discovery {
  token_endpoint: string;
}

let discovery: Promise<Discovery> | null = null;

function tokenEndpoint(): Promise<string> {
  discovery ??= fetch(`${issuerUrl()}/.well-known/openid-configuration`, { cache: "no-store" })
    .then((response) => {
      if (!response.ok) {
        throw new Error(`The issuer's discovery document returned ${response.status}.`);
      }
      return response.json() as Promise<Discovery>;
    })
    .catch((error: unknown) => {
      discovery = null;
      throw error;
    });
  return discovery.then((document) => document.token_endpoint);
}

async function refresh(sid: string, current: StoredSession): Promise<StoredSession | null> {
  if (!current.refreshToken) {
    store().delete(sid);
    return null;
  }

  const response = await fetch(await tokenEndpoint(), {
    method: "POST",
    headers: { "content-type": "application/x-www-form-urlencoded", accept: "application/json" },
    body: new URLSearchParams({
      grant_type: "refresh_token",
      refresh_token: current.refreshToken,
      client_id: setting("CREDERE_AUTH_CLIENT_ID", "credere-banker"),
      client_secret: setting("CREDERE_AUTH_CLIENT_SECRET"),
    }),
    cache: "no-store",
  });

  if (!response.ok) {
    // invalid_grant: the refresh token expired, was already used, or the user is gone. The session ends.
    store().delete(sid);
    return null;
  }

  const body = (await response.json()) as { access_token: string; refresh_token?: string; expires_in: number };
  const next: StoredSession = {
    ...current,
    accessToken: body.access_token,
    // The issuer rotates refresh tokens. If a provider does not, the old one stays valid.
    refreshToken: body.refresh_token ?? current.refreshToken,
    accessExpiresAt: Math.floor(Date.now() / 1000) + body.expires_in,
    refreshing: null,
  };
  store().set(sid, next);
  return next;
}

/**
 * Returns a bearer token for the session, refreshing it when it is within 30 seconds of expiry. Concurrent callers
 * share one refresh: a rotating refresh token can be used once, so a second request would otherwise end the session.
 * Returns null when the session is unknown or can no longer be refreshed.
 */
export async function accessTokenFor(sid: string): Promise<string | null> {
  const current = store().get(sid);
  if (!current) {
    return null;
  }
  if (current.accessExpiresAt - REFRESH_MARGIN_SECONDS > Math.floor(Date.now() / 1000)) {
    return current.accessToken;
  }

  current.refreshing ??= refresh(sid, current).finally(() => {
    const latest = store().get(sid);
    if (latest) {
      latest.refreshing = null;
    }
  });
  return (await current.refreshing)?.accessToken ?? null;
}

/** Reads the session id from the session cookie of a route-handler request. */
export async function sessionIdFrom(request: NextRequest): Promise<string | null> {
  const token = await getToken({ req: request, secret: process.env.NEXTAUTH_SECRET });
  return typeof token?.sid === "string" ? token.sid : null;
}

/** Ends the server-side session (sign-out). */
export function forgetSession(sid: string): void {
  store().delete(sid);
}

export const authOptions: NextAuthOptions = {
  session: { strategy: "jwt", maxAge: SESSION_SECONDS },
  providers: [
    {
      id: "credere",
      name: "Credere",
      type: "oauth",
      wellKnown: `${issuerUrl()}/.well-known/openid-configuration`,
      issuer: `${issuerUrl()}/`,
      clientId: process.env.CREDERE_AUTH_CLIENT_ID ?? "credere-banker",
      clientSecret: process.env.CREDERE_AUTH_CLIENT_SECRET,
      authorization: { params: { scope: SCOPES } },
      idToken: true,
      // PKCE and state are mandatory. The issuer refuses a code request without a challenge.
      checks: ["pkce", "state"],
      client: { token_endpoint_auth_method: "client_secret_post" },
      profile: (profile: { sub: string; name?: string }) => ({ id: profile.sub, name: profile.name ?? profile.sub }),
    },
  ],
  callbacks: {
    async jwt({ token, account, profile }) {
      if (account?.access_token) {
        // Sign-in. Keep the tokens here and put only an opaque id in the cookie.
        const sid = randomUUID();
        store().set(sid, {
          accessToken: account.access_token,
          refreshToken: account.refresh_token ?? null,
          accessExpiresAt: account.expires_at ?? Math.floor(Date.now() / 1000) + 900,
          userName: (profile as { name?: string } | undefined)?.name ?? null,
          refreshing: null,
        });
        return { sid, exp: Math.floor(Date.now() / 1000) + SESSION_SECONDS };
      }
      // Later requests: carry the id and the expiry, nothing else (no name, email or picture).
      return { sid: token.sid, exp: token.exp };
    },
    async session({ session, token }) {
      const stored = typeof token.sid === "string" ? store().get(token.sid) : undefined;
      // The session exposes the display name and a flag. It never exposes a token or the session id.
      return {
        expires: session.expires,
        user: { name: stored?.userName ?? null },
        ...(stored ? {} : { error: "SessionExpired" as const }),
      };
    },
  },
  events: {
    async signOut({ token }) {
      if (typeof token?.sid === "string") {
        forgetSession(token.sid);
      }
    },
  },
};
