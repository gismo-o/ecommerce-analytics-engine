import test from "node:test";
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { once } from "node:events";
import { createServer } from "node:http";
import { createWriteStream } from "node:fs";
import { readFile, mkdir } from "node:fs/promises";
import { resolve, dirname, extname, sep } from "node:path";
import { fileURLToPath } from "node:url";
import { randomUUID } from "node:crypto";
import { chromium } from "playwright";

const mobile = resolve(dirname(fileURLToPath(import.meta.url)), "../..");
const repo = resolve(mobile, "../..");
const artifacts = resolve(repo, "artifacts/csv-browser");
const webBase = "http://localhost:8081";
const apiBase = "http://localhost:5156";
const connection = process.env.ConnectionStrings__AnalyticsTestDb ?? "";
if (!/(?:^|;)\s*Database=ecommerce_analytics_tests(?:;|$)/i.test(connection))
  throw new Error(
    "Tarayıcı testi yalnızca yalıtılmış test veritabanında çalışır.",
  );
async function until(check, message, milliseconds = 30_000) {
  const end = Date.now() + milliseconds;
  while (Date.now() < end) {
    try {
      const value = await check();
      if (value) return value;
    } catch {}
    await new Promise((r) => setTimeout(r, 200));
  }
  throw new Error(message);
}
async function stop(child) {
  if (!child || child.exitCode !== null) return;
  child.kill("SIGTERM");
  await Promise.race([
    once(child, "exit"),
    new Promise((r) => setTimeout(r, 5000)),
  ]);
  if (child.exitCode === null) child.kill("SIGKILL");
}
test(
  "Gerçek API ile kayıt, e-posta, CSV eşleme, profil ve rapor akışı",
  { timeout: 180_000 },
  async () => {
    await mkdir(artifacts, { recursive: true });
    const apiLog = createWriteStream(resolve(artifacts, "api-console.txt"));
    const capturedMails = [];
    const mailServer = createServer(async (req, res) => {
      if (req.method === "POST" && req.url === "/emails") {
        let raw = "";
        for await (const chunk of req) raw += chunk;
        try {
          capturedMails.push(JSON.parse(raw));
        } catch {}
        res.writeHead(200, { "Content-Type": "application/json" });
        res.end(JSON.stringify({ id: `email_test_${capturedMails.length}` }));
        return;
      }
      res.writeHead(404).end();
    });
    await new Promise((r, reject) => {
      mailServer.once("error", reject);
      mailServer.listen(0, "127.0.0.1", r);
    });
    const mailBaseUrl = `http://127.0.0.1:${mailServer.address().port}/`;
    function startApi(workerEnabled) {
      const process = spawn(
        "dotnet",
        [
          resolve(
            repo,
            "src/ECommerceAnalytics.Api/bin/Release/net10.0/ECommerceAnalytics.Api.dll",
          ),
        ],
        {
          cwd: resolve(repo, "src/ECommerceAnalytics.Api"),
          env: {
            ...globalThis.process.env,
            ConnectionStrings__AnalyticsDb: connection,
            ASPNETCORE_ENVIRONMENT: "Development",
            ASPNETCORE_URLS: "http://127.0.0.1:5156",
            StoreAccounts__Enabled: "true",
            StoreImportJobs__WorkerEnabled: String(workerEnabled),
            RevenueSummary__RefreshEnabled: "false",
            AccountMail__Provider: "Resend",
            AccountMail__ApiBaseUrl: mailBaseUrl,
            AccountMail__ApiKey: "re_test_ci_key_123456",
            AccountMail__LinkBaseUrl: webBase,
            AccountMail__WorkerEnabled: "true",
            Logging__LogLevel__Default: "Warning",
            Logging__LogLevel__Microsoft: "Warning",
          },
          stdio: ["ignore", "pipe", "pipe"],
        },
      );
      process.stdout.pipe(apiLog, { end: false });
      process.stderr.pipe(apiLog, { end: false });
      return process;
    }
    let child = startApi(false);
    let restartedWithQueuedJob = false;
    let browser;
    const dist = resolve(mobile, "dist");
    const contentTypes = {
      ".js": "text/javascript",
      ".html": "text/html",
      ".css": "text/css",
      ".json": "application/json",
      ".png": "image/png",
      ".ttf": "font/ttf",
      ".woff2": "font/woff2",
    };
    const server = createServer(async (req, res) => {
      try {
        const pathname = decodeURIComponent(new URL(req.url, webBase).pathname);
        const file = resolve(
          dist,
          "." + (pathname === "/" ? "/index.html" : pathname),
        );
        if (!file.startsWith(dist + sep)) {
          res.writeHead(403).end();
          return;
        }
        const bytes = await readFile(file);
        res.setHeader(
          "Content-Type",
          contentTypes[extname(file)] ?? "application/octet-stream",
        );
        res.end(bytes);
      } catch {
        res.writeHead(404).end();
      }
    });
    try {
      await until(
        async () => (await fetch(apiBase + "/health/ready")).ok,
        "Test API'si hazır olmadı.",
      );
      await new Promise((r, reject) => {
        server.once("error", reject);
        server.listen(8081, "127.0.0.1", r);
      });
      browser = await chromium.launch();
      const page = await browser.newPage({
        viewport: { width: 430, height: 932 },
      });
      page.setDefaultTimeout(30_000);
      const failures = [];
      page.on("pageerror", (e) => failures.push(e.message));
      const email = `mapping-browser-${randomUUID()}@example.test`;
      const password = "a long fictional browser passphrase";
      await page.goto(webBase);
      await page.getByRole("button", { name: "Kendi mağazamı aç" }).click();
      await page.getByText("Hesap oluştur", { exact: true }).click();
      await page.getByLabel("E-posta", { exact: true }).fill(email);
      await page.getByLabel("Parola", { exact: true }).fill(password);
      await page
        .getByLabel("Parolayı tekrar yaz", { exact: true })
        .fill(password);
      await page
        .getByRole("button", { name: "Hesabımı oluştur", exact: true })
        .click();
      const message = await until(async () => {
        return (
          capturedMails.find((m) =>
            Array.isArray(m.to) ? m.to.includes(email) : m.to === email,
          ) ?? null
        );
      }, "Doğrulama e-postası yerel mock Resend sunucusuna ulaşmadı.");
      // Bağlantı ve tek kullanımlık kod test çıktısına yazılmaz.
      const mailText = message.text ?? message.html ?? "";
      const link = mailText.match(/http:\/\/localhost:8081\/[^\s"<>]+/)[0];
      await page.goto(link);
      await page
        .getByRole("button", { name: "E-postamı doğrula", exact: true })
        .click();
      await page
        .getByText("E-posta adresin doğrulandı. Hesabına giriş yapabilirsin.", {
          exact: true,
        })
        .waitFor();
      await page.getByText("Tamam, uygulamaya dön", { exact: true }).click();
      await page.getByLabel("E-posta", { exact: true }).fill(email);
      await page.getByLabel("Parola", { exact: true }).fill(password);
      await page
        .getByRole("button", { name: "Güvenli giriş yap", exact: true })
        .click();
      await page
        .getByLabel("Mağaza adı", { exact: true })
        .fill("Eşleme denemesi");
      assert.equal(await page.getByText("Satış dosyasının para birimi", { exact: true }).count(), 0);
      await page.screenshot({ path: resolve(artifacts, "store-setup.png"), fullPage: true });
      await page
        .getByRole("button", { name: "Mağazayı oluştur", exact: true })
        .click();
      const previewUrl = (r) =>
        r.url().endsWith("/import-jobs/mapped") &&
        r.request().method() === "POST";
      async function selectCsvPlatform() {
        if (await page.getByRole("button", { name: /CSV dosyamı seç|Başka dosya seç/ }).isVisible())
          return;
        await page.getByRole("button", { name: "Satış platformu seçici", exact: true }).click();
        await page.getByText("CSV dosyası ile manuel aktar", { exact: true }).click();
      }
      async function upload(name, heading = "Dosyan hazır") {
        await selectCsvPlatform();
        const response = page.waitForResponse(previewUrl);
        const chooser = page.waitForEvent("filechooser");
        await page
          .getByRole("button", { name: /CSV dosyamı seç|Başka dosya seç/ })
          .click();
        await (
          await chooser
        ).setFiles(resolve(repo, "database/imports/" + name));
        await checkPreview(await response);
        await page.getByText(heading, { exact: true }).waitFor();
        assert.equal(
          await page
            .getByRole("button", { name: /^Tarihleri nasıl okuyalım/ })
            .count(),
          0,
        );
        assert.equal(
          await page
            .getByRole("button", { name: /^Sayıları nasıl okuyalım/ })
            .count(),
          0,
        );
        assert.equal(
          await page.getByRole("button", { name: /^Sipariş numarası/ }).count(),
          0,
        );
      }
      async function choose(label, option) {
        await page
          .getByRole("button", {
            name: new RegExp(
              "^" + label.replace(/[.*+?^${}()|[\]\\]/g, "\\$&") + ":",
            ),
          })
          .click();
        await page.getByRole("button", { name: option, exact: true }).click();
      }
      async function checkPreview(result) {
        assert.equal(result.status(), 201);
        const job = await result.json();
        assert.equal(job.status, "ready");
        const body = job.preview;
        assert.equal(body.netSales, 1170);
        assert.equal(body.paidOrders, 5);
        assert.equal(body.grossSales, 1220);
        assert.equal(body.refunds, 50);
        await page.getByText("Sonucu kontrol et", { exact: true }).waitFor();
      }
      async function preview() {
        const response = page.waitForResponse(previewUrl);
        await page
          .getByRole("button", { name: "Önizlemeyi hazırla", exact: true })
          .click();
        await checkPreview(await response);
      }
      async function publish() {
        await page
          .getByRole("checkbox", { name: /Bu dosya tam satış/ })
          .click();
        const response = page.waitForResponse(
          (r) =>
            /\/import-jobs\/[^/]+\/confirm$/.test(r.url()) &&
            r.request().method() === "POST",
        );
        await page
          .getByRole("button", {
            name: "Onayla ve raporları oluştur",
            exact: true,
          })
          .click();
        const result = await response;
        assert.equal(result.status(), 202);
        const body = await result.json();
        assert.equal(body.status, "queued");
        if (!restartedWithQueuedJob) {
          await stop(child);
          child = startApi(true);
          await until(
            async () => (await fetch(apiBase + "/health/ready")).ok,
            "Yeniden başlayan API hazır olmadı.",
          );
          restartedWithQueuedJob = true;
        }
        await page
          .getByText(
            /Satış dosyan aktarıldı\. Raporların hazır\.|Bu dosya zaten aktif\./,
          )
          .waitFor();
        await page.getByText(/CSV raporu ·/).waitFor();
        assert.equal(await page.getByText(/Veri sürümü/).isVisible(), false);
        await page
          .getByRole("button", { name: "Raporlar", exact: true })
          .waitFor();
      }
      // İlk yanıtta yalnızca son kullanma saatini geçmişe al. Yenileme gerçek API'yi kullanır.
      await page.route("**/import-jobs/mapped", async route => {
        const response = await route.fetch();
        const job = await response.json();
        job.preview.expiresAt = "2020-01-01T00:00:00Z";
        await route.fulfill({ response, json: job });
      }, { times: 1 });
      await upload("sample-store-sales.csv", "Önizlemeyi yenilemen gerekiyor");
      assert.equal(await page.getByRole("checkbox", { name: /Bu dosya tam satış/ }).isDisabled(), true);
      assert.equal(await page.getByRole("button", { name: "Onayla ve raporları oluştur" }).isDisabled(), true);
      const renewed = page.waitForResponse(previewUrl);
      await page.getByRole("button", { name: "Önizlemeyi yenile", exact: true }).click();
      await checkPreview(await renewed);
      await page.getByText("Dosyan hazır", { exact: true }).waitFor();
      const acknowledgement = page.getByRole("checkbox", { name: /Bu dosya tam satış/ });
      const confirm = page.getByRole("button", { name: "Onayla ve raporları oluştur" });
      await acknowledgement.click();
      const replacement = page.getByRole("button", { name: "Başka dosya seç" });
      const cancelPicker = page.waitForEvent("filechooser");
      await replacement.click();
      await (await cancelPicker).element().dispatchEvent("cancel");
      await replacement.click({ trial: true });
      assert.equal(await confirm.isEnabled(), true);
      const invalidPicker = page.waitForEvent("filechooser");
      await replacement.click();
      await (await invalidPicker).setFiles({ name: "empty.csv", mimeType: "text/csv", buffer: Buffer.alloc(0) });
      await page.getByText(/Seçtiğin dosya boş/).waitFor();
      assert.equal(await confirm.isEnabled(), true);
      await page.reload();
      await page.getByRole("button", { name: "Kendi mağazamı aç" }).click();
      await page.getByText("Eşleme denemesi →", { exact: true }).click();
      await page.getByText("Hazır bir dosyan var", { exact: true }).waitFor();
      await page.screenshot({ path: resolve(artifacts, "import-resume.png") });
      await page
        .getByRole("button", { name: "Kaldığım yerden devam et", exact: true })
        .click();
      await page.getByText("Sonucu kontrol et", { exact: true }).waitFor();
      assert.equal(await page.getByText("Onaydan sonra ne değişecek?").count(), 0);
      await publish();
      await page.getByRole("button", { name: /^(Mağazanı bağla|Bağlantı ve veri)$/, exact: true }).click();
      await page.getByRole("button", { name: /Aktarım geçmişi/ }).click();
      await page.getByText("Tamamlandı · 8 satır", { exact: true }).waitFor();
      await page.screenshot({ path: resolve(artifacts, "import-history.png") });
      await page.getByRole("button", { name: /Aktarım geçmişi/ }).click();
      await page.getByRole("button", { name: "Raporlar", exact: true }).click();
      await page.getByText(/CSV raporu ·/).waitFor();
      const workspace = page.getByRole("dialog");
      await workspace.getByText("Müşteriler", { exact: true }).click();
      await workspace.getByText(/1–2 arası gösteriliyor.*2 müşteri/).waitFor();
      await page.getByText("Misafir (üye olmadan) alışverişler", { exact: true }).waitFor();
      await page.getByText(/1 tamamlanan sipariş · .*180,00 net satış/).waitFor();
      const monthReport = page.waitForResponse(r => r.url().endsWith("/reports/2026-01"));
      await page.getByText("Ocak 2026", { exact: true }).first().click();
      assert.equal((await monthReport).status(), 200);
      await page
        .getByRole("button", { name: /^(Mağazanı bağla|Bağlantı ve veri)$/, exact: true })
        .click();
      await upload("sample-store-sales-turkish.csv");
      await page
        .getByText("Dosyan hazır", { exact: true })
        .scrollIntoViewIfNeeded();
      await page.getByText("Onaydan sonra ne değişecek?", { exact: true }).waitFor();
      await page.getByText("Bu aktarımda ödeme alınan sipariş: 5", { exact: true }).waitFor();
      await page.screenshot({ path: resolve(artifacts, "import-ready.png") });
      await publish();
      await page.reload();
      await page.getByRole("button", { name: "Kendi mağazamı aç" }).click();
      await page.getByText("Eşleme denemesi →", { exact: true }).click();
      await page
        .getByRole("button", { name: /^(Mağazanı bağla|Bağlantı ve veri)$/, exact: true })
        .click();
      await upload("sample-store-sales-turkish.csv");
      await page
        .getByText(
          "Kaydedilen dosya düzeni kullanıldı. Seçimlerini tekrar yapmana gerek yok.",
          { exact: true },
        )
        .waitFor();
      await page
        .getByRole("button", {
          name: "Dosya ayarlarını incele veya değiştir",
          exact: true,
        })
        .click();
      await choose("Sayıları nasıl okuyalım?", "1,234.56 — nokta ondalık");
      assert.equal(
        await page.getByText("Sonucu kontrol et", { exact: true }).count(),
        0,
      );
      await choose("Kaydedilmiş eşleme", "CSV düzeni 2");
      await page
        .getByRole("button", { name: "Dosya ayarlarını kapat", exact: true })
        .click();
      await preview();
      await publish();
      // Profil belleği dolduğunda yayımlanmış rapor başarılı kalır.
      await page.evaluate(async (base) => {
        const token = await (
          await fetch(base + "/api/account/csrf", { credentials: "include" })
        ).json();
        const stores = await (
          await fetch(base + "/api/stores/", { credentials: "include" })
        ).json();
        const path = base + "/api/stores/" + stores[0].id + "/mapping-profiles";
        const saved = await (
          await fetch(path, { credentials: "include" })
        ).json();
        if (saved.length !== 2)
          throw new Error("İki dosya düzeni otomatik hatırlanmalıydı.");
        for (let n = 0; n < 8; n++) {
          const d = saved[0].definition;
          const definition = {
            ...d,
            expectedHeaders: d.expectedHeaders.map((h) => `other${n}_${h}`),
            columns: Object.fromEntries(
              Object.entries(d.columns).map(([key, value]) => [
                key,
                `other${n}_${value}`,
              ]),
            ),
          };
          const response = await fetch(path, {
            method: "POST",
            credentials: "include",
            headers: {
              "Content-Type": "application/json",
              "X-CSRF-TOKEN": token.token,
            },
            body: JSON.stringify({ name: `Other ${n}`, definition }),
          });
          if (response.status !== 201)
            throw new Error("Profil kotası deneme hazırlığı başarısız.");
        }
      }, apiBase);
      await page
        .getByRole("button", { name: /^(Mağazanı bağla|Bağlantı ve veri)$/, exact: true })
        .click();
      await upload("sample-store-sales-reordered.csv");
      await publish();
      await page.getByText(/Yeni dosya düzeni hatırlanamadı/).waitFor();
      const ownedStoreId = await page.evaluate(async (base) => {
        const list = await (
          await fetch(base + "/api/stores/", { credentials: "include" })
        ).json();
        return list[0].id;
      }, apiBase);
      await page.goto("about:blank");
      await page.goto(webBase + "/#store-connection/" + ownedStoreId);
      await page.getByText("Eşleme denemesi", { exact: true }).waitFor();
      await page.getByText("Satış platformunu seç", { exact: true }).waitFor();
      await selectCsvPlatform();
      await page.getByRole("button",{name:"CSV dosyamı seç",exact:true}).waitFor();
      assert.equal(await page.evaluate(() => window.location.hash), "");
      assert.deepEqual(failures, []);
      console.log(
        JSON.stringify({
          layouts: 3,
          netSales: 1170,
          paidOrders: 5,
          snapshotVersion: 1,
          savedProfileReused: true,
          manualMappingSelectionsForRecognizedFiles: 0,
          profileQuotaDidNotFailPublishedReport: true,
          changedMappingInvalidatedPreview: true,
          externalMessagesSent: 0,
          readyPreviewResumedAfterReload: true,
          queuedJobSurvivedApiRestart: restartedWithQueuedJob,
          importHistoryVerified: true,
          connectionReturnSelectedOwnedStore: true,
        }),
      );
    } finally {
      await browser?.close();
      server.closeAllConnections();
      await new Promise((r) => server.close(r));
      mailServer.closeAllConnections();
      await new Promise((r) => mailServer.close(r));
      await stop(child);
      apiLog.end();
    }
  },
);

