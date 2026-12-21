/**
 * The server-side token store behind web/lib/auth.ts (ADR-0014, D1/D4). It has no framework imports and takes its
 * clock and its token refresher as parameters, so expiry and the refresh races can be tested without a network,
 * a browser or wall-clock waits (session-store.test.mjs).
 *
 * It lives beside the auth route because that is the code the task owns. Nothing here may import next, next-auth or
 * "server-only".
 */

/** Seconds before expiry at which an access token is refreshed rather than served. */
export const REFRESH_MARGIN_SECONDS = 30;

export interface StoredSession {
  accessToken: string;
  refreshToken: string | null;
  /** Epoch seconds at which the access token stops being valid. */
  accessExpiresAt: number;
  /** Epoch seconds at which the whole session ends, whatever the state of its tokens. */
  sessionExpiresAt: number;
  userName: string | null;
  /** The refresh in flight, shared by every caller of this session (single flight). */
  refreshing: Promise<StoredSession | null> | null;
}

/** What a token endpoint returned for a refresh grant. */
export interface RefreshedTokens {
  accessToken: string;
  /** Absent when the provider does not rotate refresh tokens. */
  refreshToken?: string;
  expiresIn: number;
}

/**
 * Exchanges a refresh token. Returns null when the provider refuses it (`invalid_grant`: expired, already used or
 * the user is gone), which ends the session. A thrown error means the provider could not be reached, which does not.
 */
export type Refresher = (refreshToken: string) => Promise<RefreshedTokens | null>;

export type Clock = () => number;

const epochSeconds: Clock = () => Math.floor(Date.now() / 1000);

export class SessionStore {
  private readonly sessions = new Map<string, StoredSession>();
  private readonly now: Clock;

  constructor(now: Clock = epochSeconds) {
    this.now = now;
  }

  /** The number of sessions held, expired ones included until they are swept. */
  get size(): number {
    return this.sessions.size;
  }

  /** Stores a new session. Expired sessions are swept first, so abandoned ones cannot accumulate between sign-ins. */
  create(sid: string, session: Omit<StoredSession, "refreshing">): void {
    this.sweep();
    this.sessions.set(sid, { ...session, refreshing: null });
  }

  /** The live session, or undefined. A session past its expiry is removed on the way. */
  get(sid: string): StoredSession | undefined {
    const session = this.sessions.get(sid);
    if (session && session.sessionExpiresAt <= this.now()) {
      this.sessions.delete(sid);
      return undefined;
    }
    return session;
  }

  /** Ends a session (sign-out). */
  delete(sid: string): void {
    this.sessions.delete(sid);
  }

  /** Removes every expired session and returns how many went. */
  sweep(): number {
    const now = this.now();
    let removed = 0;
    for (const [sid, session] of this.sessions) {
      if (session.sessionExpiresAt <= now) {
        this.sessions.delete(sid);
        removed += 1;
      }
    }
    return removed;
  }

  /**
   * Returns a bearer token for the session, refreshing it when it is within the margin of expiry. Concurrent callers
   * share one refresh: a rotating refresh token can be used once, so a second request would otherwise end the
   * session. Returns null when the session is unknown, expired, signed out meanwhile, or can no longer be refreshed.
   */
  async accessToken(sid: string, refresher: Refresher): Promise<string | null> {
    const current = this.get(sid);
    if (!current) {
      return null;
    }
    if (current.accessExpiresAt - REFRESH_MARGIN_SECONDS > this.now()) {
      return current.accessToken;
    }

    current.refreshing ??= this.refresh(sid, current, refresher).finally(() => {
      current.refreshing = null;
    });
    return (await current.refreshing)?.accessToken ?? null;
  }

  private async refresh(sid: string, current: StoredSession, refresher: Refresher): Promise<StoredSession | null> {
    if (!current.refreshToken) {
      this.deleteIfCurrent(sid, current);
      return null;
    }

    const tokens = await refresher(current.refreshToken);
    if (!tokens) {
      this.deleteIfCurrent(sid, current);
      return null;
    }

    const next: StoredSession = {
      ...current,
      accessToken: tokens.accessToken,
      refreshToken: tokens.refreshToken ?? current.refreshToken,
      accessExpiresAt: this.now() + tokens.expiresIn,
      refreshing: null,
    };

    // The await above is a window in which the user may have signed out or the session may have expired. Writing
    // the result back unconditionally would bring a dead session back to life.
    const live = this.get(sid);
    if (live !== current) {
      return null;
    }
    this.sessions.set(sid, next);
    return next;
  }

  private deleteIfCurrent(sid: string, current: StoredSession): void {
    if (this.sessions.get(sid) === current) {
      this.sessions.delete(sid);
    }
  }
}
