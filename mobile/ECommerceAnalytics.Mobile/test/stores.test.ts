import test from "node:test";
import assert from "node:assert/strict";
import snapshots from "../src/data/snapshots.json";
import {
  StoreClient,
  privateApiUrl,
  type Session,
  type SessionVault,
} from "../src/stores/client";
import { validatePrivateReport } from "../src/stores/validation";

function vault(initial: Session | null = null) {
  let saved = initial;
  return {
    read: async () => saved,
    write: async (v: Session) => {
      saved = v;
    },
    clear: async () => {
      saved = null;
    },
  } satisfies SessionVault;
}
const tokens = {
  base: "https://store.example",
  accessToken: "old-access",
  refreshToken: "old-refresh",
};
const response = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { "Content-Type": "application/json" },
  });

test("otomatik güncelleme tercihi JSON, çerez ve CSRF ile yalnızca seçilen mağazaya gönderilir", async () => {
  const calls: { url: string; init?: RequestInit }[] = [];
  const client = new StoreClient("https://store.example", true, vault(), async (url, init) => {
    calls.push({ url: String(url), init });
    return String(url).endsWith("/csrf") ? response({ token: "csrf-test" }) : response({ enabled: true });
  });
  await client.setAutomaticRefresh({ id: "store-id" } as Parameters<StoreClient["setAutomaticRefresh"]>[0], true);
  assert.equal(calls.length, 2);
  const request = calls[1];
  assert.equal(request.url, "https://store.example/api/stores/store-id/connections/shopify/automatic-refresh");
  assert.equal(request.init?.method, "PUT"); assert.equal(request.init?.credentials, "include");
  const headers = new Headers(request.init?.headers);
  assert.equal(headers.get("Content-Type"), "application/json"); assert.equal(headers.get("X-CSRF-TOKEN"), "csrf-test");
  assert.deepEqual(JSON.parse(String(request.init?.body)), { enabled: true });
});

test("varsayılan fetch tarayıcının genel bağlamında çalışır ve anonim 401 ağ hatası sayılmaz", async (t) => {
  t.mock.method(globalThis, "fetch", async function (this: unknown) {
    if (this !== globalThis) throw new TypeError("Illegal invocation");
    return response({}, 401);
  });
  const client = new StoreClient("http://localhost:5156", true, vault());
  assert.equal(await client.restore(), null);
  const injected = new StoreClient(
    "http://localhost:5156",
    true,
    vault(),
    globalThis.fetch,
  );
  assert.equal(await injected.restore(), null);
});

test("private credentials require HTTPS on a phone; browser localhost is the sole HTTP exception", () => {
  assert.equal(
    privateApiUrl("https://api.example/", false),
    "https://api.example",
  );
  assert.equal(
    privateApiUrl("http://localhost:5156", true),
    "http://localhost:5156",
  );
  for (const [url, web] of [
    ["http://192.168.1.10:5156", false],
    ["http://localhost:5156", false],
    ["https://a:b@example.com", true],
    ["https://example.com/path", true],
  ] as const)
    assert.throws(() => privateApiUrl(url, web));
});
test("a private report must match the account-selected store, currency and period", () => {
  const store = { id: "store-a", currency: "TRY" };
  const report = {
    ...snapshots.reports.all,
    storeId: store.id,
    currency: "TRY",
    rulesVersion: "store-csv-v1",
    periods: ["all"],
    cohorts: snapshots.reports.all.cohorts.slice(-6),
    countries: [],
  };
  const ranked = { ...report.customers[0], id: "C101", segment: "at_risk" };
  const withGroup = (customers: unknown[]) => ({
    ...report, segments: [{ key: "at_risk", count: 1, customers }],
  });
  assert.equal(validatePrivateReport(withGroup([ranked]), store, "all").segments[0].customers?.[0].id, "C101");
  assert.throws(() => validatePrivateReport(withGroup([{ ...ranked, segment: "new" }]), store, "all"));
  assert.throws(() => validatePrivateReport(withGroup([]), store, "all"));
  const withAnonymous = (orderCount: number, netSales: number) => ({
    ...report, summary: { ...report.summary, anonymousSaleLines: 2, anonymousSales: { orderCount, netSales } },
  });
  assert.equal(validatePrivateReport(withAnonymous(1, 180), store, "all").summary.anonymousSales?.netSales, 180);
  assert.throws(() => validatePrivateReport(withAnonymous(3, 180), store, "all"));
  assert.throws(() => validatePrivateReport(withAnonymous(1, -1), store, "all"));
  assert.equal(validatePrivateReport(report, store, "all").currency, "TRY");
  assert.throws(() =>
    validatePrivateReport({ ...report, storeId: "other-store" }, store, "all"),
  );
  assert.throws(() =>
    validatePrivateReport(snapshots.reports.all, store, "all"),
  );
  assert.throws(() =>
    validatePrivateReport(
      { ...report, summary: { netSales: NaN } },
      store,
      "all",
    ),
  );
});
test("a stored native session is not sent to another backend origin", async () => {
  const v = vault(tokens);
  let calls = 0;
  const c = new StoreClient("https://another.example", false, v, (async () => {
    calls++;
    return response({});
  }) as typeof fetch);
  assert.equal(await c.restore(), null);
  assert.equal(await v.read(), null);
  assert.equal(calls, 0);
});
test("concurrent native failures share one refresh and persist the rotated pair", async () => {
  const v = vault(tokens);
  let refreshes = 0;
  const send: typeof fetch = async (url, init) => {
    if (String(url).endsWith("/refresh")) {
      refreshes++;
      await new Promise((r) => setTimeout(r, 10));
      return response({
        accessToken: "new-access",
        refreshToken: "new-refresh",
      });
    }
    const auth = new Headers(init?.headers).get("Authorization");
    if (String(url).endsWith("/me"))
      return response({ id: "user-a", email: "a@example.test" });
    return auth === "Bearer old-access" ? response({}, 401) : response([]);
  };
  const c = new StoreClient(tokens.base, false, v, send);
  await c.restore();
  await Promise.all([c.stores(), c.stores()]);
  assert.equal(refreshes, 1);
  assert.equal((await v.read())?.refreshToken, "new-refresh");
});
test("browser login uses cookies and identity-bound CSRF without persisting bearer credentials", async () => {
  const v = vault();
  const calls: { path: string; init?: RequestInit }[] = [];
  let csrf = 0;
  const send: typeof fetch = async (url, init) => {
    const path = String(url);
    calls.push({ path, init });
    if (path.endsWith("/csrf")) return response({ token: `csrf-${++csrf}` });
    if (path.includes("/login")) return new Response(null, { status: 200 });
    if (path.endsWith("/me"))
      return response({ id: "a", email: "a@example.test" });
    return response({ id: "store" });
  };
  const c = new StoreClient("http://localhost:5156", true, v, send);
  await c.login("a@example.test", "long test passphrase");
  await c.create("Ada", "TRY", "UTC");
  assert.equal(
    new Headers(
      calls.find((x) => x.path.includes("/login"))?.init?.headers,
    ).get("X-CSRF-TOKEN"),
    "csrf-1",
  );
  assert.equal(
    new Headers(calls.at(-1)?.init?.headers).get("X-CSRF-TOKEN"),
    "csrf-2",
  );
  assert.ok(calls.every((x) => x.init?.credentials === "include"));
  assert.ok(
    calls.every((x) => !new Headers(x.init?.headers).has("Authorization")),
  );
  assert.equal(await v.read(), null);
});
test("logout clears native credentials even when the network is unavailable", async () => {
  const v = vault(tokens);
  const c = new StoreClient(tokens.base, false, v, (async (url) => {
    if (String(url).endsWith("/me")) return response({ id: "a" });
    throw new TypeError("offline");
  }) as typeof fetch);
  await c.restore();
  await assert.rejects(c.logout());
  assert.equal(await v.read(), null);
});

test("Shopify dönemi doğrulanır ve eksik geçmiş yeni müşteri gibi sunulamaz", () => {
  const store = { id: "store-a", currency: "TRY" };
  const source = { kind: "shopify", shopDomain: "demo.myshopify.com", windowStart: "2026-10-01T10:00:00Z", windowEnd: "2026-10-31T10:00:00Z", fetchedAt: "2026-10-31T10:01:00Z" };
  const report = { ...snapshots.reports.all, storeId: store.id, currency: "TRY", rulesVersion: "store-csv-v1", periods: ["all"], cohorts: [], countries: [], source, customers: snapshots.reports.all.customers.map(c => ({ ...c, segment: "active" })) };
  assert.equal(validatePrivateReport(report, store, "all").source?.kind, "shopify");
  assert.equal(validatePrivateReport({ ...report, source: { ...source, historyStart: "2026-09-01T10:00:00Z" } }, store, "all").source?.historyStart, "2026-09-01T10:00:00Z");
  for (const invalid of [
    { ...source, windowEnd: "2026-12-05T10:00:00Z" },
    { ...source, windowEnd: source.windowStart },
    { ...source, historyStart: "geçersiz" },
    { ...source, historyStart: "2026-10-02T10:00:00Z" },
    { ...source, fetchedAt: null },
    { ...source, shopDomain: "demo.myshopify.com.evil.test" },
  ]) assert.throws(() => validatePrivateReport({ ...report, source: invalid }, store, "all"));
  assert.throws(() => validatePrivateReport({ ...report, customers: [{ ...report.customers[0], segment: "new" }] }, store, "all"));
  assert.throws(() => validatePrivateReport({ ...report, cohorts: snapshots.reports.all.cohorts.slice(-1) }, store, "all"));
});

test("ürün vergisi satışı değiştirmez ve tutarsız vergi özeti reddedilir", () => {
  const store = { id: "store-a", currency: "TRY" };
  const report = { ...snapshots.reports.all, storeId: store.id, currency: "TRY", rulesVersion: "store-csv-v1", periods: ["all"], cohorts: [], countries: [], summary: { ...snapshots.reports.all.summary, taxes: { salesTax: 36, refundedTax: 18, netTax: 18 } } };
  assert.equal(validatePrivateReport(report, store, "all").summary.netSales, snapshots.reports.all.summary.netSales);
  for (const taxes of [{ salesTax: 36, refundedTax: 37, netTax: -1 }, { salesTax: 36, refundedTax: 18, netTax: 36 }, { salesTax: NaN, refundedTax: 0, netTax: 0 }, { salesTax: 36.001, refundedTax: 0, netTax: 36.001 }])
    assert.throws(() => validatePrivateReport({ ...report, summary: { ...report.summary, taxes } }, store, "all"));
  assert.equal(validatePrivateReport({ ...report, summary: { ...report.summary, taxes: { salesTax: 0.30, refundedTax: 0.10, netTax: 0.20 } } }, store, "all").summary.taxes?.netTax, 0.2);
});



test("hızlı güncelleme seçimi sahip mağazaya çerez ve CSRF ile gider", async () => {
  const calls: { url: string; init?: RequestInit }[] = [];
  const client = new StoreClient("https://store.example", true, vault(), async (url, init) => {
    calls.push({ url: String(url), init });
    return String(url).endsWith("/csrf") ? response({ token: "csrf-live" }) : response({ enabled: true });
  });
  await client.setLiveUpdates({ id: "store-id" } as Parameters<StoreClient["setLiveUpdates"]>[0], true);
  assert.equal(calls[1].url, "https://store.example/api/stores/store-id/connections/shopify/live-updates");
  assert.equal(calls[1].init?.method, "PUT");
  assert.equal(new Headers(calls[1].init?.headers).get("X-CSRF-TOKEN"), "csrf-live");
  assert.deepEqual(JSON.parse(String(calls[1].init?.body)), { enabled: true });
});
