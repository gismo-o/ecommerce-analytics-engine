import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { fileURLToPath } from "node:url";
import { build } from "esbuild";
import { chromium } from "playwright";

async function listen(server) {
  await new Promise((resolve, reject) => {
    server.once("error", reject);
    server.listen(0, "127.0.0.1", resolve);
  });
  return `http://127.0.0.1:${server.address().port}`;
}
async function close(server) {
  server.closeAllConnections();
  await new Promise((resolve) => server.close(resolve));
}

test(
  "Chromium varsayılan fetch ile anonim oturumu ve çerezli girişi işler",
  { timeout: 30_000 },
  async () => {
    const bundle = await build({
      entryPoints: [
        fileURLToPath(new URL("../../src/stores/client.ts", import.meta.url)),
      ],
      bundle: true,
      write: false,
      format: "iife",
      globalName: "StoreHttp",
      platform: "browser",
      target: "es2022",
    });
    let webOrigin = "";
    const calls = [];
    // Yerel sunucu yalnızca tarayıcı/CORS/çerez sözleşmesini taklit eder.
    // Gerçek Identity ve veritabanı .NET entegrasyon testlerinde doğrulanır.
    const api = http.createServer(async (req, res) => {
      const path = new URL(req.url, "http://fixture.test").pathname;
      calls.push({ method: req.method, path, origin: req.headers.origin });
      if (req.headers.origin === webOrigin) {
        res.setHeader("Access-Control-Allow-Origin", webOrigin);
        res.setHeader("Access-Control-Allow-Credentials", "true");
        res.setHeader("Vary", "Origin");
      }
      if (req.method === "OPTIONS") {
        res.setHeader("Access-Control-Allow-Methods", "GET, POST");
        res.setHeader(
          "Access-Control-Allow-Headers",
          "Content-Type, X-CSRF-TOKEN",
        );
        res.writeHead(204).end();
        return;
      }
      const cookie = req.headers.cookie ?? "";
      res.setHeader("Content-Type", "application/json");
      if (path === "/api/account/csrf") {
        res.setHeader(
          "Set-Cookie",
          "Fixture.Csrf=issued; Path=/; HttpOnly; SameSite=Strict",
        );
        res.end(JSON.stringify({ token: "fixture-csrf" }));
      } else if (path === "/api/account/login" && req.method === "POST") {
        for await (const _chunk of req) {
          /* Deneme parolası kaydedilmez. */
        }
        if (
          req.headers["x-csrf-token"] !== "fixture-csrf" ||
          !cookie.includes("Fixture.Csrf=issued")
        ) {
          res.writeHead(403).end("{}");
          return;
        }
        res.setHeader(
          "Set-Cookie",
          "Fixture.Session=confirmed; Path=/; HttpOnly; SameSite=Strict",
        );
        res.writeHead(200).end();
      } else if (path === "/api/account/me") {
        if (!cookie.includes("Fixture.Session=confirmed"))
          res.writeHead(401).end("{}");
        else
          res.end(
            JSON.stringify({
              id: "fixture-owner",
              email: "browser@example.test",
            }),
          );
      } else if (
        path === "/api/stores/" &&
        cookie.includes("Fixture.Session=confirmed")
      ) {
        res.end(JSON.stringify([{ id: "fixture-store" }]));
      } else res.writeHead(404).end("{}");
    });
    const web = http.createServer((req, res) => {
      if (req.url === "/client.js") {
        res.setHeader("Content-Type", "text/javascript");
        res.end(bundle.outputFiles[0].contents);
      } else {
        res.setHeader("Content-Type", "text/html");
        res.end(
          '<!doctype html><meta charset="utf-8"><title>Tarayıcı isteği testi</title><script src="/client.js"></script>',
        );
      }
    });
    let browser;
    try {
      const apiBase = await listen(api);
      webOrigin = await listen(web);
      browser = await chromium.launch();
      const page = await browser.newPage();
      await page.goto(webOrigin);
      const result = await page.evaluate(async (base) => {
        const directStatus = (
          await fetch(base + "/api/account/me", {
            credentials: "include",
            redirect: "error",
          })
        ).status;
        // Önceki çağrı biçiminin gerçek tarayıcıdaki hatasını da kaydeder.
        let legacyError = "";
        try {
          await { send: fetch }.send(base + "/api/account/me");
        } catch (error) {
          legacyError = error.message;
        }
        let vaultWrites = 0;
        const vault = {
          read: async () => null,
          write: async () => {
            vaultWrites++;
          },
          clear: async () => {},
        };
        const client = new globalThis.StoreHttp.StoreClient(base, true, vault);
        const restored = await client.restore();
        const user = await client.login(
          "browser@example.test",
          "a long browser fixture password",
        );
        const stores = await client.stores();
        const injected = new globalThis.StoreHttp.StoreClient(
          base,
          true,
          vault,
          fetch,
        );
        const injectedUser = await injected.restore();
        return {
          directStatus,
          legacyError,
          restored,
          userId: user.id,
          injectedUserId: injectedUser.id,
          storeCount: stores.length,
          vaultWrites,
        };
      }, apiBase);
      assert.equal(result.directStatus, 401);
      assert.match(result.legacyError, /Illegal invocation/i);
      assert.equal(result.restored, null);
      assert.equal(result.userId, "fixture-owner");
      assert.equal(result.injectedUserId, "fixture-owner");
      assert.equal(result.storeCount, 1);
      assert.equal(result.vaultWrites, 0);
      assert.ok(
        calls.some(
          (c) => c.method === "OPTIONS" && c.path === "/api/account/login",
        ),
      );
      assert.ok(
        calls
          .filter((c) => c.method !== "OPTIONS")
          .every((c) => c.origin === webOrigin),
      );
      console.log(
        JSON.stringify({
        legacyError: result.legacyError,
        anonymousStatus: result.directStatus,
        login: "başarılı",
        tokenPersisted: false,
        }),
      );
    } finally {
      await browser?.close();
      await Promise.all([close(web), close(api)]);
    }
  },
);
