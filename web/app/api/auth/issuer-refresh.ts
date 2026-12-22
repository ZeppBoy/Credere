/**
 * The HTTP side of a refresh (ADR-0014): one request to the issuer's token endpoint, and the decision what its answer
 * means for the session. It has no framework imports and takes the endpoint, the client credentials and `fetch` as
 * parameters, so the decision can be tested against a fake token endpoint (issuer-refresh.test.mjs).
 *
 * The decision is the point of this file. Only a refused grant (`invalid_grant`) ends a session. Every other answer
 * (the issuer down, throttling, a gateway error, a misconfigured client, a body that is not a token response) says
 * nothing about the refresh token, so it throws and the session stays; `SessionStore` lets the next request retry.
 * An expired access token is never returned in place of a failed refresh: the caller gets the error, not a token.
 *
 * Nothing here may import next, next-auth or "server-only".
 */

import type { Refresher } from "./session-store.ts";

/** The issuer could not give a verdict on the refresh token. The session is kept. Carries no issuer response body. */
export class IssuerUnavailableError extends Error {
  readonly status: number | null;

  constructor(message: string, status: number | null = null) {
    super(message);
    this.name = "IssuerUnavailableError";
    this.status = status;
  }
}

export interface IssuerRefreshOptions {
  tokenEndpoint: () => Promise<string>;
  clientId: () => string;
  clientSecret: () => string;
  /** Defaults to the global `fetch`. */
  fetchImpl?: typeof fetch;
}

/** RFC 6749 §5.2: a refused grant is an HTTP 400 with `error: invalid_grant`. Some issuers answer 401 for the same. */
async function isRefusedGrant(response: Response): Promise<boolean> {
  if (response.status !== 400 && response.status !== 401) {
    return false;
  }
  try {
    const body = (await response.json()) as { error?: unknown };
    return body.error === "invalid_grant";
  } catch {
    return false;
  }
}

/**
 * Builds the refresher the session store calls. Returns the new tokens, `null` for a refused grant (the session
 * ends) and throws an {@link IssuerUnavailableError} for anything else (the session stays). A network failure from
 * `fetch` itself also throws, and is treated the same way by the store.
 */
export function issuerRefresher(options: IssuerRefreshOptions): Refresher {
  const send = options.fetchImpl ?? fetch;

  return async (refreshToken) => {
    const response = await send(await options.tokenEndpoint(), {
      method: "POST",
      headers: { "content-type": "application/x-www-form-urlencoded", accept: "application/json" },
      body: new URLSearchParams({
        grant_type: "refresh_token",
        refresh_token: refreshToken,
        client_id: options.clientId(),
        client_secret: options.clientSecret(),
      }),
      cache: "no-store",
    });

    if (!response.ok) {
      if (await isRefusedGrant(response)) {
        return null;
      }
      throw new IssuerUnavailableError(`The token endpoint answered ${response.status}.`, response.status);
    }

    const body = (await response.json().catch(() => null)) as {
      access_token?: unknown;
      refresh_token?: unknown;
      expires_in?: unknown;
    } | null;
    if (
      !body ||
      typeof body.access_token !== "string" ||
      body.access_token.trim() === "" ||
      typeof body.expires_in !== "number" ||
      !Number.isFinite(body.expires_in) ||
      body.expires_in <= 0
    ) {
      throw new IssuerUnavailableError("The token endpoint answered 200 without a usable token response.", response.status);
    }

    // The issuer rotates refresh tokens. If a provider does not, the store keeps the old one.
    return {
      accessToken: body.access_token,
      refreshToken: typeof body.refresh_token === "string" ? body.refresh_token : undefined,
      expiresIn: body.expires_in,
    };
  };
}
