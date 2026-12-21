/**
 * The API routes that the browser may reach through /api/proxy (ADR-0014, D4; docs/api.md, "Endpoints").
 * Anything not listed here is refused before a token is attached. Paths are relative to /api/v1.
 */

/** One path segment that carries an id: letters, digits, hyphen, underscore. No dots, so no `..` and no extensions. */
const ID = "[A-Za-z0-9_-]{1,64}";

const ROUTES: ReadonlyArray<readonly [method: string, pattern: RegExp]> = [
  ["GET", /^applications$/],
  ["POST", /^applications$/],
  ["GET", new RegExp(`^applications/${ID}$`)],
  ["POST", new RegExp(`^applications/${ID}/decision$`)],
  ["POST", new RegExp(`^applications/${ID}/acceptance$`)],
  ["GET", /^disbursement-intents$/],
  ["GET", new RegExp(`^disbursement-intents/${ID}$`)],
  ["POST", new RegExp(`^disbursement-intents/${ID}/disbursement$`)],
  ["GET", /^loans$/],
  ["GET", new RegExp(`^loans/${ID}$`)],
  ["GET", new RegExp(`^loans/${ID}/schedule$`)],
  ["GET", new RegExp(`^loans/${ID}/timeline$`)],
  ["POST", new RegExp(`^loans/${ID}/activation$`)],
  ["POST", new RegExp(`^loans/${ID}/payments$`)],
  ["GET", new RegExp(`^loans/${ID}/payoff-quote$`)],
  ["POST", new RegExp(`^loans/${ID}/payoff$`)],
  ["GET", new RegExp(`^loans/${ID}/documents$`)],
  ["POST", new RegExp(`^loans/${ID}/documents/schedule$`)],
  ["GET", new RegExp(`^documents/${ID}$`)],
  ["GET", new RegExp(`^documents/${ID}/content$`)],
];

/** The result of matching a request against the list. */
export type Match = { allowed: true; path: string } | { allowed: false; reason: "not-found" | "method-not-allowed" };

/**
 * Matches the segments of a catch-all route. Each segment is checked as the router decoded it, and none may be
 * empty or contain a slash, so an encoded `%2F` or `%2e%2e` cannot change the target path.
 */
export function matchRoute(method: string, segments: readonly string[]): Match {
  if (segments.length === 0 || segments.some((segment) => segment === "" || /[/\\.]/.test(segment))) {
    return { allowed: false, reason: "not-found" };
  }
  const path = segments.join("/");
  const upper = method.toUpperCase();
  const known = ROUTES.filter(([, pattern]) => pattern.test(path));
  if (known.length === 0) {
    return { allowed: false, reason: "not-found" };
  }
  return known.some(([allowedMethod]) => allowedMethod === upper)
    ? { allowed: true, path }
    : { allowed: false, reason: "method-not-allowed" };
}

/** Request headers that are forwarded. Cookies and the browser's own authorization are never among them. */
export const FORWARDED_REQUEST_HEADERS = ["accept", "content-type", "idempotency-key", "x-correlation-id", "if-none-match"] as const;

/** Response headers that are returned to the browser. */
export const RETURNED_RESPONSE_HEADERS = [
  "content-type",
  "content-length",
  "content-disposition",
  "etag",
  "retry-after",
  "x-content-type-options",
  "x-correlation-id",
] as const;
