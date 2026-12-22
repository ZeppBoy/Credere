// Tests for postAction's handling of a success response that cannot be read. Run with:
//   node --experimental-strip-types --test web/lib/api.test.mjs
// The browser's fetch is replaced by a fake, so nothing touches a network.
import assert from "node:assert/strict";
import { afterEach, test } from "node:test";

import { postAction } from "./api.ts";

const realFetch = globalThis.fetch;
afterEach(() => {
  globalThis.fetch = realFetch;
});

/** A 200 whose body stream fails after the headers, as a dropped connection does. */
function truncated() {
  const body = new ReadableStream({
    pull(controller) {
      controller.error(new TypeError("terminated"));
    },
  });
  return new Response(body, { status: 200, headers: { "content-type": "application/json" } });
}

test("a success response that is cut off is an unknown outcome, not a rejection", async () => {
  globalThis.fetch = async () => truncated();
  const result = await postAction("loans/1/payments", { amount: "1.00" }, "key-1");
  assert.equal(result.ok, false);
  assert.equal(result.status, 0, "status 0 is what the caller treats as unknown and retries under the same key");
});

test("a success response that is not JSON is an unknown outcome", async () => {
  globalThis.fetch = async () => new Response("<html>", { status: 200 });
  const result = await postAction("loans/1/payments", {}, "key-1");
  assert.equal(result.ok, false);
  assert.equal(result.status, 0);
});

test("a readable success response returns its body, and an empty one returns null", async () => {
  globalThis.fetch = async () => new Response(JSON.stringify({ paymentId: "p1" }), { status: 200 });
  assert.deepEqual(await postAction("x", {}, "k"), { ok: true, status: 200, body: { paymentId: "p1" } });
  globalThis.fetch = async () => new Response(null, { status: 204 });
  assert.deepEqual(await postAction("x", {}, "k"), { ok: true, status: 204, body: null });
});

test("the idempotency key travels with every call", async () => {
  let seen = null;
  globalThis.fetch = async (_url, init) => {
    seen = new Headers(init.headers).get("idempotency-key");
    return new Response(null, { status: 204 });
  };
  await postAction("x", {}, "key-42");
  assert.equal(seen, "key-42");
});
