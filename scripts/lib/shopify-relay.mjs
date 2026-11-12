import http from "node:http";

const CALLBACK = "/api/integrations/shopify/callback";
const POST_PATHS = new Set([
  "/api/integrations/shopify/webhooks",
  "/api/integrations/shopify/privacy/customers-data-request",
  "/api/integrations/shopify/privacy/customers-redact",
  "/api/integrations/shopify/privacy/shop-redact",
  "/api/integrations/shopify/privacy/app-uninstalled",
]);
const SHOPIFY_HEADERS = new Map([
  ["x-shopify-hmac-sha256", 256],
  ["x-shopify-shop-domain", 253],
  ["x-shopify-topic", 100],
  ["x-shopify-webhook-id", 64],
]);
const MAX_BYTES = 1024 * 1024;
const MAX_CONCURRENT = 8;
const READ_TIMEOUT_MS = 5000;
const UPSTREAM_TIMEOUT_MS = 5000;
const RESPONDED = new WeakSet();

class RelayError extends Error {
  constructor(status) { super("Bildirim aktarılamadı."); this.status = status; }
}

function reply(res, status, extra = {}) {
  if (res.destroyed || res.writableEnded) return;
  if (res.socket) RESPONDED.add(res.socket);
  res.writeHead(status, {
    "Cache-Control": "no-store",
    "X-Content-Type-Options": "nosniff",
    "Referrer-Policy": "no-referrer",
    "Content-Security-Policy": "default-src 'none'; frame-ancestors 'none'; base-uri 'none'",
    "Content-Length": "0",
    "Connection": "close",
    ...([429, 503].includes(status) ? { "Retry-After": "60" } : {}),
    ...extra,
  });
  res.end();
}

function headerValues(req, name) {
  const values = [];
  for (let index = 0; index < req.rawHeaders.length; index += 2)
    if (req.rawHeaders[index].toLowerCase() === name) values.push(req.rawHeaders[index + 1]);
  return values;
}

function checkedHeaders(req) {
  if (headerValues(req, "content-encoding").length) throw new RelayError(415);
  const types = headerValues(req, "content-type");
  if (types.length !== 1 || types[0].split(";", 1)[0].trim().toLowerCase() !== "application/json")
    throw new RelayError(415);
  const headers = { "Content-Type": "application/json", "Connection": "close" };
  for (const [name, maxLength] of SHOPIFY_HEADERS) {
    const values = headerValues(req, name);
    if (values.length !== 1 || !values[0] || values[0].length > maxLength) throw new RelayError(400);
    headers[name] = values[0];
  }
  const lengths = headerValues(req, "content-length");
  if (lengths.length && (!/^\d+$/.test(lengths[0]) || Number(lengths[0]) > MAX_BYTES))
    throw new RelayError(413);
  return headers;
}

function readBody(req, signal) {
  return new Promise((resolve, reject) => {
    const chunks = []; let bytes = 0; let settled = false;
    const timer = setTimeout(() => finish(new RelayError(408)), READ_TIMEOUT_MS);
    function finish(error, body) {
      if (settled) return;
      settled = true; clearTimeout(timer);
      req.off("data", onData); req.off("end", onEnd); req.off("aborted", onAbort); req.off("error", onAbort);
      signal.removeEventListener("abort", onAbort);
      if (error) reject(error); else resolve(body);
    }
    function onData(chunk) {
      bytes += chunk.length;
      if (bytes > MAX_BYTES) { finish(new RelayError(413)); return; }
      chunks.push(chunk);
    }
    function onEnd() { finish(null, Buffer.concat(chunks, bytes)); }
    function onAbort() { finish(new RelayError(400)); }
    if (signal.aborted) { onAbort(); return; }
    req.on("data", onData); req.once("end", onEnd); req.once("aborted", onAbort); req.once("error", onAbort);
    signal.addEventListener("abort", onAbort, { once: true });
  });
}

function forward(apiPort, path, headers, body, signal) {
  return new Promise((resolve, reject) => {
    let settled = false;
    let upstream;
    const timer = setTimeout(() => fail(), UPSTREAM_TIMEOUT_MS);
    function finish(error, status) {
      if (settled) return;
      settled = true; clearTimeout(timer); signal.removeEventListener("abort", fail);
      if (error) reject(error); else resolve(status);
    }
    function fail() { finish(new RelayError(503)); upstream?.destroy(); }
    if (signal.aborted) { fail(); return; }
    signal.addEventListener("abort", fail, { once: true });
    upstream = http.request({
      hostname: "127.0.0.1", port: apiPort, method: "POST", path, agent: false,
      headers: { ...headers, "Content-Length": String(body.length) },
    }, response => {
      const status = response.statusCode ?? 503;
      // API'nin gövdesi, çerezleri ve hata ayrıntıları dışarıya taşınmaz.
      response.destroy();
      finish(null, status >= 200 && status < 300 ? 200 : [400, 401, 404, 413, 415, 429].includes(status) ? status : 503);
    });
    upstream.on("error", fail);
    upstream.end(body);
  });
}

export function createShopifyRelayServer({ apiPort = 5156 } = {}) {
  if (!Number.isInteger(apiPort) || apiPort < 1 || apiPort > 65535) throw new TypeError("API portu geçersiz.");
  let active = 0;
  const server = http.createServer({ maxHeaderSize: 16384, connectionsCheckingInterval: 1000 }, (req, res) => {
    // Hatalı veya fazla büyük isteklerin gövdesi bağlantıyı açık tutamaz.
    req.on("error", () => {});
    res.once("finish", () => { if (!req.complete) req.destroy(); });
    void handle(req, res).catch(() => reply(res, 503));
  });
  server.headersTimeout = 10000;
  server.requestTimeout = 10000;
  server.keepAliveTimeout = 1000;
  server.maxRequestsPerSocket = 20;
  server.maxConnections = 32;
  server.maxHeadersCount = 0;
  server.on("clientError", (error, socket) => {
    if (RESPONDED.has(socket)) { socket.end(); return; }
    RESPONDED.add(socket);
    if (socket.writable && !socket.writableEnded) {
      const status = error.code === "HPE_HEADER_OVERFLOW" ? "431 Request Header Fields Too Large" : "400 Bad Request";
      socket.end(`HTTP/1.1 ${status}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n`);
    } else socket.destroy();
  });
  async function handle(req, res) {
    if (req.rawHeaders.length > 64) { reply(res, 431); return; }
    const target = req.url ?? "";
    const queryAt = target.indexOf("?");
    const path = queryAt < 0 ? target : target.slice(0, queryAt);
    if (req.method === "GET" && path === CALLBACK && !target.includes("#")) {
      const query = queryAt < 0 ? "" : target.slice(queryAt);
      if (Buffer.byteLength(query.slice(1), "utf8") > 8192) { reply(res, 414); return; }
      // Tarayıcı bağlama çerezi localhost'ta kalır; OAuth isteği API'ye proxy edilmez.
      reply(res, 303, { "Location": `http://localhost:${apiPort}${CALLBACK}${query}` });
      return;
    }
    if (req.method !== "POST" || !POST_PATHS.has(target)) { reply(res, 404); return; }
    if (active >= MAX_CONCURRENT) { reply(res, 503); return; }
    active += 1;
    const controller = new AbortController();
    const disconnect = () => { if (!res.writableEnded) controller.abort(); };
    res.once("close", disconnect);
    try {
      const headers = checkedHeaders(req);
      const body = await readBody(req, controller.signal);
      const status = await forward(apiPort, target, headers, body, controller.signal);
      reply(res, status);
    } catch (error) { reply(res, error instanceof RelayError ? error.status : 503); }
    finally { res.off("close", disconnect); active -= 1; }
  }
  return server;
}
