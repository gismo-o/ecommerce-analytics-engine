import test from "node:test";
import assert from "node:assert/strict";
import { parseAccountLink } from "../src/accounts/links";
import { StoreClient, type SessionVault } from "../src/stores/client";

const origin = "https://app.example.com";
const link = `${origin}/#account/reset?userId=user-1&code=encoded_token`;
test("account links carry only an action, user and secret from a trusted web origin", () => {
  assert.deepEqual(parseAccountLink(link, origin), {
    kind: "reset",
    userId: "user-1",
    code: "encoded_token",
  });
  for (const value of [
    link.replace("app.example.com", "evil.example.com"),
    link + "&api=https://evil.example",
    link + "&code=another",
    link.replace("encoded_token", ""),
    link.replace("/#", "/path#"),
  ])
    assert.throws(() => parseAccountLink(value, origin));
});
test("registration queues verification instead of acquiring a session", async () => {
  const calls: string[] = [];
  let writes = 0;
  const vault: SessionVault = {
    read: async () => null,
    write: async () => {
      writes++;
    },
    clear: async () => {},
  };
  const c = new StoreClient("https://api.example.com", false, vault, (async (
    url,
  ) => {
    calls.push(String(url));
    return Response.json({ message: "accepted" }, { status: 202 });
  }) as typeof fetch);
  await c.register("person@example.com", "a long new passphrase");
  assert.equal(writes, 0);
  assert.equal(calls.length, 1);
  assert.ok(calls[0].endsWith("/register"));
});
test("consuming a link posts to the configured API and does not restore or save bearer credentials", async () => {
  let saved = 0;
  const calls: { url: string; init?: RequestInit }[] = [];
  const vault: SessionVault = {
    read: async () => {
      throw new Error("must not restore");
    },
    write: async () => {
      saved++;
    },
    clear: async () => {},
  };
  const c = new StoreClient("https://api.example.com", false, vault, (async (
    url,
    init,
  ) => {
    calls.push({ url: String(url), init });
    return Response.json({ message: "done" });
  }) as typeof fetch);
  await c.consumeAccountLink(
    parseAccountLink(link, origin),
    "a long replacement passphrase",
  );
  assert.equal(
    calls[0].url,
    "https://api.example.com/api/account/reset-password",
  );
  assert.equal(new Headers(calls[0].init?.headers).get("Authorization"), null);
  assert.equal(
    JSON.parse(String(calls[0].init?.body)).newPassword,
    "a long replacement passphrase",
  );
  assert.equal(saved, 0);
});
