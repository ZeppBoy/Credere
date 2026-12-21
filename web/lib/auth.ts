import "server-only";

import { randomUUID } from "node:crypto";

import type { NextAuthOptions } from "next-auth";
import { getToken } from "next-auth/jwt";
import type { NextRequest } from "next/server";

import { SessionStore, type RefreshedTokens } from "@/app/api/auth/session-store";

/**
 * Server-side authentication (ADR-0014, D1/D4). Next-auth's session cookie holds only a random session id and its
 * expiry. The access and refresh tokens live in this process, in a store the browser can never reach, so a
 * script injected into a page cannot read them and no token is ever serialised into a cookie, a page or an API
 * response. The cost is that a restart of the Next.js process ends every session, which suits a single-node demo.
 */

const SESSION_SECONDS = 8 * 60 * 60;
const SWEEP_INTERVAL_MS = 60_000;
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

const STORE_KEY = Symbol.for("credere.web.tokenStore");

/**
 * One store per process. It sits on globalThis because route bundles and hot reloads each get their own module copy.
 * A timer sweeps expired sessions, so an abandoned one is gone within a minute of its expiry even if nobody signs in.
 */
function store(): SessionStore {
  const holder = globalThis as unknown as Record<symbol, SessionStore | undefined>;
  if (!holder[STORE_KEY]) {
    const created = new SessionStore();
    setInterval(() => created.sweep(), SWEEP_INTERVAL_MS).unref();
    holder[STORE_KEY] = created;
  }
  return holder[STORE_KEY];
}

function setting(name: string, fallback?: string): string {
  const value = process.env[name] ?? fallback;
  if (!value) {
    throw new Error(`Environment variable ${name} is not set. See docs/frontend.md, "Required environment variables".`);
  }
  return value;
}

/** The issuer's base URL, without a trailing slash. */
export function issuerUrl(): string {
  return setting("OIDC_ISSUER", "https://localhost:5001").replace(/\/+$/, "");
}

/** The API's base URL, without a trailing slash. */
export function apiUrl(): string {
  return setting("API_BASE_URL", "https://localhost:5001").replace(/\/+$/, "");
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

/** Exchanges a refresh token at the issuer's token endpoint (ADR-0014). */
async function refreshAtIssuer(refreshToken: string): Promise<RefreshedTokens | null> {
  const response = await fetch(await tokenEndpoint(), {
    method: "POST",
    headers: { "content-type": "application/x-www-form-urlencoded", accept: "application/json" },
    body: new URLSearchParams({
      grant_type: "refresh_token",
      refresh_token: refreshToken,
      client_id: setting("OIDC_CLIENT_ID", "credere-banker"),
      client_secret: setting("OIDC_CLIENT_SECRET"),
    }),
    cache: "no-store",
  });

  if (!response.ok) {
    // invalid_grant: the refresh token expired, was already used, or the user is gone. The session ends.
    return null;
  }

  const body = (await response.json()) as { access_token: string; refresh_token?: string; expires_in: number };
  // The issuer rotates refresh tokens. If a provider does not, the store keeps the old one.
  return { accessToken: body.access_token, refreshToken: body.refresh_token, expiresIn: body.expires_in };
}

/**
 * Returns a bearer token for the session, refreshing it when it is within 30 seconds of expiry. Concurrent callers
 * share one refresh. Returns null when the session is unknown, expired, signed out, or can no longer be refreshed.
 */
export function accessTokenFor(sid: string): Promise<string | null> {
  return store().accessToken(sid, refreshAtIssuer);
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
      clientId: process.env.OIDC_CLIENT_ID ?? "credere-banker",
      clientSecret: process.env.OIDC_CLIENT_SECRET,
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
        const now = Math.floor(Date.now() / 1000);
        store().create(sid, {
          accessToken: account.access_token,
          refreshToken: account.refresh_token ?? null,
          accessExpiresAt: account.expires_at ?? now + 900,
          sessionExpiresAt: now + SESSION_SECONDS,
          userName: (profile as { name?: string } | undefined)?.name ?? null,
        });
        return { sid, exp: now + SESSION_SECONDS };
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
