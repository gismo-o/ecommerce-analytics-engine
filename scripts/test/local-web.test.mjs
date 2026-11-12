import test from "node:test";
import assert from "node:assert/strict";
import { request } from "node:http";
import { mkdtemp, mkdir, rm, symlink, writeFile } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { createLocalWebServer } from "../lib/local-web.mjs";

function send(server, path = "/", method = "GET", headers = {}) {
  return new Promise((resolve, reject) => {
    const req = request({ hostname: "127.0.0.1", port: server.address().port, path, method, headers }, response => {
      const chunks = [];
      response.on("data", chunk => chunks.push(chunk));
      response.on("end", () => resolve({ status: response.statusCode, headers: response.headers, body: Buffer.concat(chunks).toString() }));
    });
    req.on("error", reject); req.end();
  });
}

async function fixture(t) {
  const temp = await mkdtemp(join(tmpdir(), "commerce-web-"));
  const root = join(temp, "dist");
  await mkdir(join(root, "assets"), { recursive: true });
  await writeFile(join(root, "index.html"), "<!doctype html><h1>Mağazam</h1>");
  await writeFile(join(root, "assets", "app.js"), "window.ready=true;");
  await writeFile(join(root, "assets", "font.woff2"), "font-data");
  await writeFile(join(root, "metadata.json"), '{"ready":true}');
  await writeFile(join(temp, "secret.txt"), "private-data");
  const server = createLocalWebServer(root);
  await new Promise(resolve => server.listen(0, "127.0.0.1", resolve));
  t.after(async () => {
    server.closeAllConnections();
    await new Promise(resolve => server.close(resolve));
    await rm(temp, { recursive: true, force: true });
  });
  return { server, root, temp };
}

test("Yerel web sunucusu HTML ve varlıkları doğru MIME ile sunar", async t => {
  const { server } = await fixture(t);
  const index = await send(server);
  assert.equal(index.status, 200); assert.match(index.body, /Mağazam/);
  assert.equal(index.headers["content-type"], "text/html; charset=utf-8");
  assert.equal(index.headers["cache-control"], "no-store");
  assert.equal(index.headers["x-content-type-options"], "nosniff");
  assert.equal(index.headers["x-frame-options"], "DENY");
  assert.equal(index.headers["referrer-policy"], "no-referrer");
  assert.match(index.headers["content-security-policy"], /connect-src 'self' http:\/\/localhost:5156 http:\/\/127\.0\.0\.1:5156/);
  assert.match(index.headers["content-security-policy"], /frame-ancestors 'none'/);
  assert.doesNotMatch(index.headers["content-security-policy"], /script-src[^;]*(unsafe-inline|unsafe-eval)/);
  const script = await send(server, "/assets/app.js?revision=1");
  assert.equal(script.status, 200); assert.equal(script.body, "window.ready=true;");
  assert.equal(script.headers["content-type"], "application/javascript; charset=utf-8");
  assert.equal((await send(server, "/assets/font.woff2")).headers["content-type"], "font/woff2");
  assert.equal((await send(server, "/metadata.json")).headers["content-type"], "application/json; charset=utf-8");
});

test("HEAD yalnızca başlık döndürür; klasör ve olmayan rota listelenmez", async t => {
  const { server } = await fixture(t);
  const get = await send(server, "/index.html"); const head = await send(server, "/index.html", "HEAD");
  assert.equal(head.status, 200); assert.equal(head.body, "");
  assert.equal(head.headers["content-length"], get.headers["content-length"]);
  assert.equal(head.headers["content-type"], get.headers["content-type"]);
  assert.equal((await send(server, "/assets/")).status, 404);
  assert.equal((await send(server, "/missing-route")).status, 404);
  assert.equal((await send(server, "/missing", "HEAD")).body, "");
});

test("Ham ve kodlanmış dizin aşımı ile Windows ayraçları reddedilir", async t => {
  const { server } = await fixture(t);
  for (const path of ["/../secret.txt", "/%2e%2e/secret.txt", "/..%2fsecret.txt", "/assets/../../secret.txt", "/%252e%252e/secret.txt", "/..\\secret.txt", "/%2e%2e%5csecret.txt", "/C:/secret.txt", "//secret.txt", "/%00", "/bad%zz", "/./index.html"]) {
    const response = await send(server, path);
    assert.equal(response.status, 400, path); assert.doesNotMatch(response.body, /private-data/);
  }
});

test("Dosya ve klasör sembolik bağlantıları statik kökün dışına erişemez", async t => {
  const { server, root, temp } = await fixture(t);
  try { await symlink(join(temp, "secret.txt"), join(root, "linked.txt")); }
  catch (error) {
    if (process.platform === "win32" && error.code === "EPERM") { t.skip("Windows dosya bağlantısı testi için Developer Mode gerekir."); return; }
    throw error;
  }
  await symlink(temp, join(root, "outside"), "dir");
  await symlink(join(root, "metadata.json"), join(root, "inside.json"));
  for (const path of ["/linked.txt", "/outside/secret.txt", "/inside.json"]) {
    const response = await send(server, path); assert.equal(response.status, 404, path); assert.doesNotMatch(response.body, /private-data/);
  }
});

test("Yalnızca GET ve HEAD kabul edilir; istek gövdesi alınmaz", async t => {
  const { server } = await fixture(t);
  for (const method of ["POST", "PUT", "DELETE", "OPTIONS", "PATCH"]) {
    const response = await send(server, "/", method);
    assert.equal(response.status, 405, method); assert.equal(response.headers.allow, "GET, HEAD");
  }
  assert.equal((await send(server, "/", "GET", { "Content-Length": "1" })).status, 400);
});


test("Yerel sunucu farklı alan adlarının Host başlığını reddeder", async t => {
  const { server } = await fixture(t);
  for (const host of ["attacker.example", "localhost.attacker.example", "user@localhost", "127.0.0.1.attacker.example"]) {
    assert.equal((await send(server, "/", "GET", { Host: host })).status, 400, host);
  }
  assert.equal((await send(server, "/", "GET", { Host: `localhost:${server.address().port}` })).status, 200);
});
