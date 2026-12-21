// Deterministic tests for the server-side token store (ADR-0014). Run with:
//   node --test web/app/api/auth/session-store.test.mjs
// The clock and the refresher are fakes, so nothing waits and nothing touches a network.
import assert from "node:assert/strict";
import { test } from "node:test";

import { REFRESH_MARGIN_SECONDS, SessionStore } from "./session-store.ts";

const START = 1_800_000_000;
const SESSION_SECONDS = 8 * 60 * 60;

function harness() {
  const clock = { now: START };
  const store = new SessionStore(() => clock.now);
  const add = (sid, overrides = {}) =>
    store.create(sid, {
      accessToken: `access-${sid}`,
      refreshToken: `refresh-${sid}`,
      accessExpiresAt: clock.now + 900,
      sessionExpiresAt: clock.now + SESSION_SECONDS,
      userName: sid,
      ...overrides,
    });
  return { clock, store, add };
}

/** A refresher whose promise the test settles by hand, so the window between request and response is observable. */
function deferredRefresher() {
  const calls = [];
  const refresher = (refreshToken) =>
    new Promise((resolve, reject) => {
      calls.push({ refreshToken, resolve, reject });
    });
  return { refresher, calls };
}

const rotated = { accessToken: "access-2", refreshToken: "refresh-2", expiresIn: 900 };

test("a fresh access token is served without a refresh", async () => {
  const { store, add } = harness();
  add("a");
  const { refresher, calls } = deferredRefresher();

  assert.equal(await store.accessToken("a", refresher), "access-a");
  assert.equal(calls.length, 0);
});

test("an unknown session yields no token", async () => {
  const { store } = harness();
  const { refresher } = deferredRefresher();

  assert.equal(await store.accessToken("missing", refresher), null);
});

test("a token inside the refresh margin is refreshed, and the rotated refresh token is kept", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now + REFRESH_MARGIN_SECONDS });
  const { refresher, calls } = deferredRefresher();

  const pending = store.accessToken("a", refresher);
  assert.equal(calls[0].refreshToken, "refresh-a");
  calls[0].resolve(rotated);

  assert.equal(await pending, "access-2");
  assert.equal(store.get("a").refreshToken, "refresh-2");
  assert.equal(store.get("a").accessExpiresAt, clock.now + 900);
  assert.equal(store.get("a").sessionExpiresAt, START + SESSION_SECONDS, "a refresh does not extend the session");
});

test("a provider that does not rotate keeps the old refresh token", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now });
  const { refresher, calls } = deferredRefresher();

  const pending = store.accessToken("a", refresher);
  calls[0].resolve({ accessToken: "access-2", expiresIn: 900 });

  assert.equal(await pending, "access-2");
  assert.equal(store.get("a").refreshToken, "refresh-a");
});

test("concurrent callers share one refresh", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now });
  const { refresher, calls } = deferredRefresher();

  const first = store.accessToken("a", refresher);
  const second = store.accessToken("a", refresher);
  assert.equal(calls.length, 1);
  calls[0].resolve(rotated);

  assert.deepEqual(await Promise.all([first, second]), ["access-2", "access-2"]);
});

test("a refused refresh token ends the session", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now });
  const { refresher, calls } = deferredRefresher();

  const pending = store.accessToken("a", refresher);
  calls[0].resolve(null);

  assert.equal(await pending, null);
  assert.equal(store.get("a"), undefined);
});

test("a session without a refresh token ends when its access token expires", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now, refreshToken: null });
  const { refresher, calls } = deferredRefresher();

  assert.equal(await store.accessToken("a", refresher), null);
  assert.equal(calls.length, 0);
  assert.equal(store.get("a"), undefined);
});

test("an unreachable provider keeps the session and the next call retries", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now });
  const { refresher, calls } = deferredRefresher();

  const failing = store.accessToken("a", refresher);
  calls[0].reject(new Error("connect ECONNREFUSED"));
  await assert.rejects(failing, /ECONNREFUSED/);
  assert.ok(store.get("a"), "the session survives a transient failure");

  const retry = store.accessToken("a", refresher);
  assert.equal(calls.length, 2);
  calls[1].resolve(rotated);
  assert.equal(await retry, "access-2");
});

test("signing out while a refresh is in flight does not bring the session back", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now });
  const { refresher, calls } = deferredRefresher();

  const pending = store.accessToken("a", refresher);
  store.delete("a");
  calls[0].resolve(rotated);

  assert.equal(await pending, null);
  assert.equal(store.get("a"), undefined);
  assert.equal(store.size, 0);
});

test("a session that expires while a refresh is in flight is not restored", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now });
  const { refresher, calls } = deferredRefresher();

  const pending = store.accessToken("a", refresher);
  clock.now += SESSION_SECONDS;
  calls[0].resolve(rotated);

  assert.equal(await pending, null);
  assert.equal(store.get("a"), undefined);
});

test("a refused refresh does not end a session that was replaced meanwhile", async () => {
  const { clock, store, add } = harness();
  add("a", { accessExpiresAt: clock.now });
  const { refresher, calls } = deferredRefresher();

  const pending = store.accessToken("a", refresher);
  store.delete("a");
  add("a", { userName: "signed in again" });
  calls[0].resolve(null);

  assert.equal(await pending, null);
  assert.equal(store.get("a").userName, "signed in again");
});

test("get removes an expired session", () => {
  const { clock, store, add } = harness();
  add("a");

  clock.now += SESSION_SECONDS - 1;
  assert.ok(store.get("a"));
  clock.now += 1;
  assert.equal(store.get("a"), undefined);
  assert.equal(store.size, 0);
});

test("sweep removes only the expired sessions", () => {
  const { clock, store, add } = harness();
  add("old");
  clock.now += 60;
  add("young");

  clock.now = START + SESSION_SECONDS;
  assert.equal(store.sweep(), 1);
  assert.equal(store.get("old"), undefined);
  assert.ok(store.get("young"));
});

test("an abandoned session is gone by the next sign-in", () => {
  const { clock, store, add } = harness();
  add("abandoned");

  clock.now += SESSION_SECONDS + 1;
  add("new");

  assert.equal(store.size, 1);
  assert.ok(store.get("new"));
});
