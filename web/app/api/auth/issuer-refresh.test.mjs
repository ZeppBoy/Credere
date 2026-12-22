// Tests for the refresh adapter (ADR-0014) against a fake token endpoint on a local port. Run with:
//   node --experimental-strip-types --test web/app/api/auth/issuer-refresh.test.mjs
// What the adapter decides is whether an answer ends the session (null) or leaves it in place (a throw), so each
// case below is one answer the issuer can give. The last two cases drive the real SessionStore through the adapter.
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { test } from "node:test";

import { IssuerUnavailableError, issuerRefresher } from "./issuer-refresh.ts";
import { SessionStore } from "./session-store.ts";

/** A token endpoint that answers every request with `reply`, and records the form bodies it received. */
async function fakeEndpoint(reply) {
  const received = [];
  const server = createServer((request, response) => {
    let body = "";
    request.on("data", (chunk) => (body += chunk));
    request.on("end", () => {
      received.push(new URLSearchParams(body));
      const { status, json, raw } = reply(received.length);
      response.writeHead(status, { "content-type": "application/json" });
      response.end(raw ?? JSON.stringify(json));
    });
  });
  await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
  const url = `http://127.0.0.1:${server.address().port}/connect/token`;
  return { url, received, close: () => new Promise((resolve) => server.close(resolve)) };
}

const refresher = (url) =>
  issuerRefresher({ tokenEndpoint: async () => url, clientId: () => "credere-banker", clientSecret: () => "s3cret" });

test("a successful grant returns the rotated tokens and posts the refresh grant", async () => {
  const endpoint = await fakeEndpoint(() => ({
    status: 200,
    json: { access_token: "access-2", refresh_token: "refresh-2", expires_in: 900 },
  }));
  try {
    const tokens = await refresher(endpoint.url)("refresh-1");
    assert.deepEqual(tokens, { accessToken: "access-2", refreshToken: "refresh-2", expiresIn: 900 });
    assert.equal(endpoint.received[0].get("grant_type"), "refresh_token");
    assert.equal(endpoint.received[0].get("refresh_token"), "refresh-1");
    assert.equal(endpoint.received[0].get("client_id"), "credere-banker");
  } finally {
    await endpoint.close();
  }
});

test("a provider that does not rotate yields no new refresh token", async () => {
  const endpoint = await fakeEndpoint(() => ({ status: 200, json: { access_token: "access-2", expires_in: 900 } }));
  try {
    const tokens = await refresher(endpoint.url)("refresh-1");
    assert.equal(tokens.refreshToken, undefined);
  } finally {
    await endpoint.close();
  }
});

for (const status of [400, 401]) {
  test(`HTTP ${status} invalid_grant is a refused grant: the adapter returns null`, async () => {
    const endpoint = await fakeEndpoint(() => ({ status, json: { error: "invalid_grant" } }));
    try {
      assert.equal(await refresher(endpoint.url)("refresh-1"), null);
    } finally {
      await endpoint.close();
    }
  });
}

for (const [status, json] of [
  [503, { error: "temporarily_unavailable" }],
  [500, {}],
  [502, {}],
  [429, { error: "too_many_requests" }],
  [400, { error: "invalid_client" }],
  [401, { error: "invalid_client" }],
  [400, { error: "invalid_request" }],
]) {
  test(`HTTP ${status} ${JSON.stringify(json)} is not a verdict on the refresh token: it throws`, async () => {
    const endpoint = await fakeEndpoint(() => ({ status, json }));
    try {
      await assert.rejects(refresher(endpoint.url)("refresh-1"), (error) => {
        assert.ok(error instanceof IssuerUnavailableError);
        assert.equal(error.status, status);
        // Nothing the issuer sent, and none of the credentials, may reach the message.
        assert.doesNotMatch(error.message, /invalid_client|temporarily|s3cret|refresh-1/);
        return true;
      });
    } finally {
      await endpoint.close();
    }
  });
}

test("a 400 whose body is not JSON is not a refused grant: it throws", async () => {
  const endpoint = await fakeEndpoint(() => ({ status: 400, raw: "<html>bad gateway</html>" }));
  try {
    await assert.rejects(refresher(endpoint.url)("refresh-1"), IssuerUnavailableError);
  } finally {
    await endpoint.close();
  }
});

for (const [name, reply] of [
  ["a 200 that is not JSON", { status: 200, raw: "not json" }],
  ["a 200 without an access token", { status: 200, json: { expires_in: 900 } }],
  ["a 200 without a lifetime", { status: 200, json: { access_token: "a" } }],
  ["a 200 with an empty access token", { status: 200, json: { access_token: "", expires_in: 900 } }],
  ["a 200 with a blank access token", { status: 200, json: { access_token: "  ", expires_in: 900 } }],
  ["a 200 with a lifetime of zero", { status: 200, json: { access_token: "a", expires_in: 0 } }],
  ["a 200 with a negative lifetime", { status: 200, json: { access_token: "a", expires_in: -5 } }],
  ["a 200 with a lifetime that is a string", { status: 200, json: { access_token: "a", expires_in: "900" } }],
]) {
  test(`${name} throws instead of storing an unusable session`, async () => {
    const endpoint = await fakeEndpoint(() => reply);
    try {
      await assert.rejects(refresher(endpoint.url)("refresh-1"), IssuerUnavailableError);
    } finally {
      await endpoint.close();
    }
  });
}

test("a network failure rejects", async () => {
  const endpoint = await fakeEndpoint(() => ({ status: 200, json: {} }));
  const url = endpoint.url;
  await endpoint.close(); // nothing listens on the port any more
  await assert.rejects(refresher(url)("refresh-1"));
});

const START = 1_800_000_000;
const expiring = (clock) => ({
  accessToken: "access-1",
  refreshToken: "refresh-1",
  accessExpiresAt: clock.now + 10, // inside the refresh margin
  sessionExpiresAt: clock.now + 8 * 3600,
  userName: "banker",
});

test("through the store: a 503 keeps the session, hands out no token, and the next request retries", async () => {
  const clock = { now: START };
  const store = new SessionStore(() => clock.now);
  store.create("s1", expiring(clock));
  const endpoint = await fakeEndpoint((call) =>
    call === 1
      ? { status: 503, json: {} }
      : { status: 200, json: { access_token: "access-2", refresh_token: "refresh-2", expires_in: 900 } },
  );
  try {
    const refresh = refresher(endpoint.url);
    await assert.rejects(store.accessToken("s1", refresh), IssuerUnavailableError);
    assert.ok(store.get("s1"), "the session is still there");
    assert.equal(store.get("s1").accessToken, "access-1", "and nothing was replaced");

    assert.equal(await store.accessToken("s1", refresh), "access-2");
    assert.equal(endpoint.received.length, 2);
    assert.equal(endpoint.received[1].get("refresh_token"), "refresh-1", "the retry used the unchanged refresh token");
  } finally {
    await endpoint.close();
  }
});

test("through the store: an invalid_grant ends the session", async () => {
  const clock = { now: START };
  const store = new SessionStore(() => clock.now);
  store.create("s1", expiring(clock));
  const endpoint = await fakeEndpoint(() => ({ status: 400, json: { error: "invalid_grant" } }));
  try {
    assert.equal(await store.accessToken("s1", refresher(endpoint.url)), null);
    assert.equal(store.get("s1"), undefined);
  } finally {
    await endpoint.close();
  }
});
