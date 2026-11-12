import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import net from "node:net";
import { once } from "node:events";
import { createHmac } from "node:crypto";
import { createShopifyRelayServer } from "../lib/shopify-relay.mjs";

const SALES = "/api/integrations/shopify/webhooks";
const PRIVACY = ["customers-data-request", "customers-redact", "shop-redact", "app-uninstalled"].map(name => `/api/integrations/shopify/privacy/${name}`);
const CALLBACK = "/api/integrations/shopify/callback";
const BODY = Buffer.from('{ "id": 123, "ürün": "Çay ☕" }\r\n', "utf8");
const HEADERS = {
  "Content-Type": "application/json; charset=utf-8",
  "X-Shopify-Hmac-Sha256": createHmac("sha256", "local-only-relay-fixture").update(BODY).digest("base64"),
  "X-Shopify-Shop-Domain": "fixture.myshopify.com",
  "X-Shopify-Topic": "orders/updated",
  "X-Shopify-Webhook-Id": "18f7bef5-c544-4836-8c21-169c5b0c5b52",
};

async function setup(t, handler = (_req, res) => { res.end(); }) {
  const upstream = http.createServer(handler);
  upstream.listen(0, "127.0.0.1"); await once(upstream, "listening");
  const relay = createShopifyRelayServer({ apiPort: upstream.address().port });
  relay.listen(0, "127.0.0.1"); await once(relay, "listening");
  t.after(async () => {
    for (const server of [relay, upstream]) {
      const closed = new Promise(resolve => server.close(resolve)); server.closeAllConnections(); await closed;
    }
  });
  return { port: relay.address().port, upstreamPort: upstream.address().port };
}
function request(port, { path = SALES, method = "POST", headers = HEADERS, body = BODY } = {}) {
  return new Promise((resolve, reject) => {
    const req = http.request({ hostname: "127.0.0.1", port, path, method, headers, agent: false }, res => {
      const chunks = [];
      res.on("data", part => chunks.push(part));
      res.on("end", () => resolve({ status: res.statusCode, headers: res.headers, body: Buffer.concat(chunks) }));
    });
    req.on("error", reject); req.end(body);
  });
}
async function raw(port, head, body = "") {
  const socket = net.createConnection({ host: "127.0.0.1", port });
  await once(socket, "connect");
  return new Promise((resolve, reject) => {
    const chunks = []; socket.on("data", part => chunks.push(part)); socket.on("error", reject);
    socket.on("end", () => resolve(Buffer.concat(chunks).toString("utf8"))); socket.write(head + "\r\n\r\n" + body);
  });
}

test("Geçit yalnızca beş bildirim yolunu kabul eder ve ham HMAC gövdesini korur", async t => {
  const seen = [];
  const { port } = await setup(t, async (req, res) => {
    const chunks = []; for await (const part of req) chunks.push(part);
    seen.push({ url: req.url, headers: req.headers, body: Buffer.concat(chunks) });
    res.setHeader("Set-Cookie", "private=secret"); res.setHeader("Location", "https://outside.example.test");
    res.end("API'nin özel hata veya yanıt gövdesi");
  });
  for (const path of [SALES, ...PRIVACY]) {
    const result = await request(port, { path, headers: { ...HEADERS, Cookie: "session=secret", Authorization: "Bearer private", "X-Forwarded-Host": "outside.example.test", "X-Forwarded-Proto": "https", Origin: "https://outside.example.test" } });
    assert.equal(result.status, 200); assert.equal(result.body.length, 0);
    assert.equal(result.headers["set-cookie"], undefined); assert.equal(result.headers.location, undefined);
    assert.equal(result.headers["cache-control"], "no-store");
  }
  assert.equal(seen.length, 5);
  for (const value of seen) {
    assert.deepEqual(value.body, BODY); assert.equal(value.headers["x-shopify-hmac-sha256"], HEADERS["X-Shopify-Hmac-Sha256"]);
    for (const key of ["authorization", "cookie", "x-forwarded-host", "x-forwarded-proto", "origin"])
      assert.equal(value.headers[key], undefined);
  }
});

test("Hesap, mağaza, sağlık, farklı metot ve kodlanmış yollar API'ye ulaşmaz", async t => {
  let forwarded = 0;
  const { port } = await setup(t, (_req, res) => { forwarded++; res.end(); });
  for (const path of ["/", "/health/live", "/api/account/login", "/api/stores/", SALES + "?extra=1", SALES + "/", "/api/integrations/shopify/%77ebhooks", "/api/integrations/shopify/privacy/unknown", "http://outside.example.test" + SALES])
    assert.equal((await request(port, { path })).status, 404);
  for (const method of ["GET", "PUT", "DELETE", "OPTIONS", "HEAD"])
    assert.equal((await request(port, { method })).status, 404);
  assert.equal(forwarded, 0);
});

test("Eksik, yinelenen ve sıkıştırılmış başlıklar reddedilir", async t => {
  let forwarded = 0;
  const { port } = await setup(t, (_req, res) => { forwarded++; res.end(); });
  for (const name of Object.keys(HEADERS).filter(name => name.startsWith("X-Shopify"))) {
    const headers = { ...HEADERS }; delete headers[name];
    assert.equal((await request(port, { headers })).status, 400);
    const duplicate = Object.entries(HEADERS).flatMap(([key, value]) => [key, value]);
    duplicate.push(name.toLowerCase(), HEADERS[name]);
    assert.equal((await request(port, { headers: duplicate })).status, 400);
  }
  assert.equal((await request(port, { headers: { ...HEADERS, "Content-Encoding": "gzip" } })).status, 415);
  assert.equal((await request(port, { headers: { ...HEADERS, "Content-Type": "text/plain" } })).status, 415);
  assert.equal(forwarded, 0);
});

test("Başlık ve parçalı gövde 1 MiB sınırını aşamaz", async t => {
  let forwarded = 0;
  const { port } = await setup(t, (_req, res) => { forwarded++; res.end(); });
  assert.equal((await request(port, { headers: { ...HEADERS, "Content-Length": String(1024 * 1024 + 1) } })).status, 413);
  assert.equal((await request(port, { body: Buffer.alloc(1024 * 1024 + 1), headers: { ...HEADERS, "Transfer-Encoding": "chunked" } })).status, 413);
  const tooMany = { ...HEADERS };
  for (let i = 0; i < 35; i++) tooMany[`X-Extra-${i}`] = "value";
  assert.equal((await request(port, { headers: tooMany })).status, 431);
  assert.equal(forwarded, 0);
});

test("OAuth ham sorguyla sabit localhost'a döner ve hiçbir çerez proxy edilmez", async t => {
  let forwarded = 0;
  const { port, upstreamPort } = await setup(t, (_req, res) => { forwarded++; res.end(); });
  const query = "?state=a%2fb%2BC%3d&code=hello%252F&shop=fixture.myshopify.com&hmac=ABC&timestamp=123";
  const result = await request(port, { method: "GET", path: CALLBACK + query, headers: { Cookie: "private=secret", Host: "outside.example.test", "X-Forwarded-Host": "attack.example.test" }, body: undefined });
  assert.equal(result.status, 303); assert.equal(result.headers.location, `http://localhost:${upstreamPort}${CALLBACK}${query}`);
  assert.equal(result.headers["set-cookie"], undefined); assert.equal(result.body.length, 0);
  assert.equal(result.headers["referrer-policy"], "no-referrer");
  assert.equal((await request(port, { method: "GET", path: CALLBACK + "?" + "x".repeat(8192), body: undefined })).status, 303);
  assert.equal((await request(port, { method: "GET", path: CALLBACK + "?" + "x".repeat(8193), body: undefined })).status, 414);
  assert.equal((await request(port, { method: "POST", path: CALLBACK })).status, 404);
  assert.equal((await request(port, { method: "GET", path: CALLBACK + "?a=1#fragment", body: undefined })).status, 404);
  assert.equal(forwarded, 0);
});

test("API hata, yönlendirme ve yeniden deneme ayrıntıları dışarı çıkmaz", async t => {
  const { port } = await setup(t, (req, res) => {
    res.statusCode = Number(req.headers["x-shopify-topic"]);
    res.setHeader("Retry-After", "private-detail"); res.setHeader("Set-Cookie", "private=secret");
    res.setHeader("Location", "https://outside.example.test"); res.end("private database error");
  });
  for (const [apiStatus, status] of [[204, 200], [400, 400], [401, 401], [429, 429], [503, 503], [500, 503], [302, 503], [403, 503]]) {
    const result = await request(port, { headers: { ...HEADERS, "X-Shopify-Topic": String(apiStatus) } });
    assert.equal(result.status, status); assert.equal(result.body.length, 0);
    assert.equal(result.headers["set-cookie"], undefined); assert.equal(result.headers.location, undefined);
    assert.equal(result.headers["retry-after"], [429, 503].includes(status) ? "60" : undefined);
  }
});

test("Yavaş API zaman aşımında yeniden denenebilir yanıt üretir", { timeout: 10000 }, async t => {
  const { port } = await setup(t, () => {});
  const started = Date.now(); const result = await request(port);
  assert.equal(result.status, 503); assert.equal(result.headers["retry-after"], "60");
  assert.ok(Date.now() - started < 8000);
});

test("İstemci kopması API isteğini kapatır ve geçit çalışmayı sürdürür", { timeout: 5000 }, async t => {
  let resolveEntered; const entered = new Promise(resolve => { resolveEntered = resolve; });
  let resolveClosed; const closed = new Promise(resolve => { resolveClosed = resolve; });
  const { port } = await setup(t, (req, res) => {
    if (req.headers["x-shopify-topic"] === "finish") { res.end(); return; }
    req.on("close", resolveClosed); res.on("close", resolveClosed); resolveEntered();
  });
  const req = http.request({ hostname: "127.0.0.1", port, method: "POST", path: SALES, headers: HEADERS, agent: false });
  req.on("error", () => {}); req.end(BODY); await entered; req.destroy(); await closed;
  assert.equal((await request(port, { headers: { ...HEADERS, "X-Shopify-Topic": "finish" } })).status, 200);
});

test("Sekiz aktarım sınırı dolunca ek bildirim bekletilmez", { timeout: 5000 }, async t => {
  const pending = []; let resolveEntered;
  const entered = new Promise(resolve => { resolveEntered = resolve; });
  const { port } = await setup(t, (_req, res) => { pending.push(res); if (pending.length === 8) resolveEntered(); });
  const calls = Array.from({ length: 8 }, () => request(port)); await entered;
  const full = await request(port); assert.equal(full.status, 503); assert.equal(full.headers["retry-after"], "60");
  for (const res of pending) res.end();
  assert.ok((await Promise.all(calls)).every(result => result.status === 200));
});

test("Geçersiz hedef portları reddedilir", () => {
  for (const apiPort of [0, -1, 65536, "5156", NaN, 1.5]) assert.throws(() => createShopifyRelayServer({ apiPort }), TypeError);
});


test("Tam 1 MiB gövde kabul edilir", async t => {
  let received = 0;
  const { port } = await setup(t, async (req, res) => { for await (const part of req) received += part.length; res.end(); });
  const result = await request(port, { body: Buffer.alloc(1024 * 1024) });
  assert.equal(result.status, 200); assert.equal(received, 1024 * 1024);
});

test("Tamamlanmayan istek gövdesi zaman aşımında API'ye aktarılmaz", { timeout: 10000 }, async t => {
  let forwarded = 0;
  const { port } = await setup(t, (_req, res) => { forwarded++; res.end(); });
  const headerLines = Object.entries(HEADERS).map(([name, value]) => `${name}: ${value}`).join("\r\n");
  const response = await raw(port, `POST ${SALES} HTTP/1.1\r\nHost: localhost\r\n${headerLines}\r\nContent-Length: 100`);
  assert.match(response, /^HTTP\/1\.1 408 /); assert.equal(forwarded, 0);
});
