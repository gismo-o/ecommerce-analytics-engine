import { createServer } from "node:http";
import { constants, lstatSync, realpathSync } from "node:fs";
import { lstat, open, realpath, stat } from "node:fs/promises";
import { extname, isAbsolute, relative, resolve, sep } from "node:path";
import { pipeline } from "node:stream/promises";

const types = new Map([
  [".html", "text/html; charset=utf-8"], [".htm", "text/html; charset=utf-8"],
  [".js", "application/javascript; charset=utf-8"], [".mjs", "application/javascript; charset=utf-8"],
  [".css", "text/css; charset=utf-8"], [".json", "application/json; charset=utf-8"],
  [".map", "application/json; charset=utf-8"], [".txt", "text/plain; charset=utf-8"],
  [".svg", "image/svg+xml"], [".png", "image/png"], [".jpg", "image/jpeg"],
  [".jpeg", "image/jpeg"], [".gif", "image/gif"], [".webp", "image/webp"],
  [".avif", "image/avif"], [".ico", "image/x-icon"], [".woff", "font/woff"],
  [".woff2", "font/woff2"], [".ttf", "font/ttf"], [".otf", "font/otf"],
  [".wasm", "application/wasm"], [".webmanifest", "application/manifest+json"],
]);

const policy = [
  "default-src 'none'", "script-src 'self'", "style-src 'self' 'unsafe-inline'",
  "connect-src 'self' http://localhost:5156 http://127.0.0.1:5156",
  "img-src 'self' data: blob:", "font-src 'self' data:", "object-src 'none'",
  "base-uri 'none'", "frame-ancestors 'none'", "form-action 'self'",
].join("; ");

function inside(root, file) {
  const path = relative(root, file);
  return path === "" || (!isAbsolute(path) && path !== ".." && !path.startsWith(`..${sep}`));
}

function resourcePath(target) {
  const raw = target.split("?", 1)[0];
  if (!raw.startsWith("/") || raw.startsWith("//")) return null;
  let decoded;
  try { decoded = decodeURIComponent(raw); } catch { return null; }
  // Kodlanmış ayraçlar ve ikinci kez çözülebilen yollar dosya kökünü aşamaz.
  if (/[\\%:#?\u0000-\u001f\u007f]/u.test(decoded)) return null;
  const parts = decoded.split("/").filter(Boolean);
  if (parts.some(part => part === "." || part === "..")) return null;
  return parts.length === 0 ? ["index.html"] : parts;
}

function fail(response, code, head) {
  const text = code === 404 ? "Dosya bulunamadı.\n" : code === 405 ? "Bu yöntem desteklenmiyor.\n" : "İstek tamamlanamadı.\n";
  response.statusCode = code;
  response.setHeader("Content-Type", "text/plain; charset=utf-8");
  response.setHeader("Content-Length", Buffer.byteLength(text));
  if (code === 405) response.setHeader("Allow", "GET, HEAD");
  response.end(head ? undefined : text);
}

export function createLocalWebServer(root) {
  const requestedRoot = resolve(root);
  const directory = lstatSync(requestedRoot);
  if (!directory.isDirectory() || directory.isSymbolicLink()) throw new Error("Web çıktısı gerçek bir klasör olmalı.");
  const base = realpathSync(requestedRoot);
  return createServer({ requestTimeout: 10_000, headersTimeout: 10_000, maxHeaderSize: 8192 }, async (request, response) => {
    response.setHeader("X-Content-Type-Options", "nosniff");
    response.setHeader("X-Frame-Options", "DENY");
    response.setHeader("Referrer-Policy", "no-referrer");
    response.setHeader("Content-Security-Policy", policy);
    response.setHeader("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
    response.setHeader("Cross-Origin-Opener-Policy", "same-origin");
    response.setHeader("Cross-Origin-Resource-Policy", "same-origin");
    response.setHeader("Cache-Control", "no-store");
    const head = request.method === "HEAD";
    if (!/^(localhost|127\.0\.0\.1|\[::1\])(?::[0-9]{1,5})?$/iu.test(request.headers.host ?? "")) {
      response.setHeader("Connection", "close"); fail(response, 400, head); return;
    }
    if (!head && request.method !== "GET") { response.setHeader("Connection", "close"); fail(response, 405, head); return; }
    if (request.headers["transfer-encoding"] || Number(request.headers["content-length"] ?? "0") > 0) {
      response.setHeader("Connection", "close"); fail(response, 400, head); return;
    }
    const parts = resourcePath(request.url ?? "");
    if (!parts) { fail(response, 400, head); return; }
    const file = resolve(base, ...parts);
    if (!inside(base, file)) { fail(response, 400, head); return; }
    let handle;
    try {
      let current = base;
      let entry;
      for (const part of parts) {
        current = resolve(current, part);
        entry = await lstat(current);
        if (entry.isSymbolicLink()) { fail(response, 404, head); return; }
      }
      if (!entry.isFile()) { fail(response, 404, head); return; }
      handle = await open(file, constants.O_RDONLY | (constants.O_NOFOLLOW ?? 0));
      const info = await handle.stat();
      if (!info.isFile()) { fail(response, 404, head); return; }
      const canonical = await realpath(file);
      if (!inside(base, canonical)) { fail(response, 404, head); return; }
      const checked = await stat(canonical);
      if (checked.dev !== info.dev || checked.ino !== info.ino) { fail(response, 404, head); return; }
      response.statusCode = 200;
      response.setHeader("Content-Type", types.get(extname(file).toLowerCase()) ?? "application/octet-stream");
      response.setHeader("Content-Length", info.size);
      if (head) { response.end(); return; }
      await pipeline(handle.createReadStream({ autoClose: false }), response);
    } catch (error) {
      if (response.destroyed) return;
      if (response.headersSent) { response.destroy(); return; }
      fail(response, ["ENOENT", "ENOTDIR", "ELOOP", "EACCES", "EPERM", "EISDIR"].includes(error.code) ? 404 : 500, head);
    } finally { await handle?.close().catch(() => {}); }
  });
}
