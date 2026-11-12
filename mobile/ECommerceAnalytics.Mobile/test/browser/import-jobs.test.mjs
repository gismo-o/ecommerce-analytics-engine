import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { fileURLToPath } from "node:url";
import { resolve } from "node:path";
import { mkdir } from "node:fs/promises";
import { build } from "esbuild";
import { chromium } from "playwright";

const mobile = fileURLToPath(new URL("../..", import.meta.url));
const artifacts = resolve(mobile, "../../artifacts/import-ux");
const job = {
  id: "job-a",
  storeId: "store-a",
  status: "queued",
  createdAt: "2026-11-06T12:00:00Z",
  expiresAt: "2026-11-07T12:00:00Z",
  attempts: 1,
  canRetry: false,
  hasMapping: true,
  errorCode: null,
  message: null,
  preview: { id: "job-a", rows: 8 },
  result: null,
};
test(
  "Aktarım durumu, tekrar ve iptal yarışı kullanıcıya doğru sonucu gösterir",
  { timeout: 45_000 },
  async (t) => {
    const bundle = await build({
      stdin: {
        resolveDir: mobile,
        sourcefile: "import-jobs-fixture.tsx",
        loader: "tsx",
        contents: `
      import React from "react";
      import { createRoot } from "react-dom/client";
      import { ImportJobsPanel } from "./src/stores/importing/ImportJobsPanel";
      const root = createRoot(document.getElementById("root"));
      let generation = 0;
      window.showJobs = (job, holdCancel = false, autoResume = false) => {
        window.jobs = [job]; window.published = 0; window.resumed = 0; window.expired = 0; window.retryCalls = 0;
        const client = {
          importJobs: async () => window.jobs,
          retryImport: async () => { window.retryCalls++; window.jobs = [{ ...job, status: "queued" }]; return window.jobs[0]; },
          cancelImport: async () => {
            if (holdCancel) return new Promise((resolve, reject) => { window.finishCancel = resolve; window.failCancel = reject; });
            window.jobs = [{ ...job, status: "succeeded", result: { version: 1 } }]; return window.jobs[0];
          }
        };
        root.render(<ImportJobsPanel key={++generation} client={client} store={{ id: job.storeId, version: 0 }}
          watchId={autoResume ? job.id : null} autoResume={autoResume} revision={0} disabled={false} onResume={() => window.resumed++}
          onPublished={async () => { window.published++; }} onSessionExpired={() => window.expired++} />);
      };
      window.closeJobs = () => root.render(<div>Başka mağaza</div>);
    `,
      },
      bundle: true,
      write: false,
      platform: "browser",
      target: "es2022",
      alias: { "react-native": "react-native-web" },
      define: { __DEV__: "false", "process.env.NODE_ENV": '"production"' },
    });
    const server = http.createServer((req, res) => {
      res.setHeader(
        "Content-Type",
        req.url === "/bundle.js" ? "text/javascript" : "text/html",
      );
      res.end(
        req.url === "/bundle.js"
          ? bundle.outputFiles[0].contents
          : '<meta name="viewport" content="width=device-width, initial-scale=1"><div id="root"></div><script src="/bundle.js"></script>',
      );
    });
    await new Promise((r) => server.listen(0, "127.0.0.1", r));
    const browser = await chromium.launch();
    try {
      const page = await browser.newPage({
        viewport: { width: 430, height: 932 },
      });
      await page.goto(`http://127.0.0.1:${server.address().port}`);
      await t.test("Boş Shopify dönemi kartta ve geçmişte açıklanır", async () => {
        await page.evaluate(value => window.showJobs(value), {
          ...job, automatic: true, status: "failed", errorCode: "shopify_empty", preview: { ...job.preview, rows: 0 },
        });
        const title = page.getByText("Son 60 günde aktarılacak gerçek sipariş yok", { exact: true });
        await title.waitFor();
        await page.getByRole("button", { name: /Aktarım geçmişi/ }).click();
        await page.getByText("Otomatik · Son 60 günde aktarılacak gerçek sipariş yok", { exact: true }).waitFor();
        assert.equal(await page.getByText(/tamamlanamadı/i).count(), 0);
      });
      await t.test("istenen Shopify önizlemesi hazır olunca açılır; dosya ve rapor kendiliğinden yayımlanmaz", async () => {
        await page.evaluate(value => window.showJobs(value, false, true), {
          ...job,status:"ready",preview:{...job.preview,source:{kind:"shopify"}},
        });
        await page.waitForFunction(()=>window.resumed===1);
        assert.equal(await page.evaluate(()=>window.published),0);
        await page.evaluate(value=>window.showJobs(value,false,true),{...job,status:"ready"});
        await page.getByText("Hazır bir dosyan var",{exact:true}).waitFor();
        assert.equal(await page.evaluate(()=>window.resumed),0);
      });
      await t.test("Shopify hazırlığı rapor yayımlamaz ve hazır önizleme inceleme bekler", async () => {
        const source = {kind:"shopify",shopDomain:"demo.myshopify.com",windowStart:"2026-10-01T10:00:00Z",windowEnd:"2026-10-31T10:00:00Z",fetchedAt:"2026-10-31T10:01:00Z"};
        await page.evaluate(value => window.showJobs(value), {...job,status:"fetching",preview:{...job.preview,source}});
        await page.getByText("Shopify siparişlerin alınıyor",{exact:true}).waitFor();
        assert.equal(await page.evaluate(()=>window.published),0);
        await page.evaluate(()=>{window.jobs=window.jobs.map(j=>({...j,status:"ready"}));});
        await page.getByText("Shopify siparişlerin hazır",{exact:true}).waitFor();
        await page.getByRole("button",{name:"Siparişleri incele",exact:true}).click();
        assert.equal(await page.evaluate(()=>window.resumed),1);
        assert.equal(await page.evaluate(()=>window.published),0);
        await mkdir(artifacts,{recursive:true});
        await page.screenshot({path:resolve(artifacts,"shopify-orders-ready.png")});
      });
      await t.test(
        "iş sürerken ekran kapanabilir ve başarı bir kez bildirilir",
        async () => {
          await page.evaluate((value) => window.showJobs(value), job);
          await page.getByText("Aktarım sırada", { exact: true }).waitFor();
          await page.getByText(/Bu ekranı kapatabilirsin/).waitFor();
          await page.evaluate(() => {
            window.jobs = window.jobs.map((j) => ({
              ...j,
              status: "succeeded",
              result: { version: 1 },
            }));
          });
          await page.waitForFunction(() => window.published === 1);
          await page.getByRole("button", { name: /Aktarım geçmişi/ }).click();
          await page
            .getByText("Tamamlandı · 8 satır", { exact: true })
            .waitFor();
          assert.equal(
            await page.getByText("Aktarım sırada", { exact: true }).count(),
            0,
          );
          assert.equal(await page.evaluate(() => window.published), 1);
        },
      );
      await t.test(
        "geçici hata görünür kalır ve yeniden denemede aynı dosya kullanılır",
        async () => {
          await page.evaluate(
            (value) =>
              window.showJobs({
                ...value,
                status: "failed",
                canRetry: true,
                errorCode: "temporary_failure",
              }),
            job,
          );
          await page
            .getByText("Aktarım tamamlanamadı", { exact: true })
            .waitFor();
          await page
            .getByRole("button", { name: "Yeniden dene", exact: true })
            .click();
          await page.getByText("Aktarım sırada", { exact: true }).waitFor();
          assert.equal(await page.evaluate(() => window.retryCalls), 1);
          await mkdir(artifacts, { recursive: true });
          await page.screenshot({
            path: resolve(artifacts, "import-progress.png"),
          });
        },
      );
      await t.test(
        "yayımlama iptalden önce bittiyse tamamlanan rapor gösterilir",
        async () => {
          await page.evaluate((value) => window.showJobs(value), job);
          await page
            .getByRole("button", { name: "Aktarımı iptal et", exact: true })
            .click();
          await page.getByRole("button", { name: /Aktarım geçmişi/ }).waitFor();
          assert.equal(await page.evaluate(() => window.published), 1);
          await page.getByRole("button", { name: /Aktarım geçmişi/ }).click();
          await page
            .getByText("Tamamlandı · 8 satır", { exact: true })
            .waitFor();
        },
      );
      await t.test(
        "kapatılmış mağazanın geç yanıtı yeni ekranı değiştirmez",
        async () => {
          await page.evaluate((value) => window.showJobs(value, true), job);
          await page
            .getByRole("button", { name: "Aktarımı iptal et", exact: true })
            .click();
          await page.waitForFunction(
            () => typeof window.finishCancel === "function",
          );
          await page.evaluate(() => window.closeJobs());
          await page.getByText("Başka mağaza", { exact: true }).waitFor();
          await page.evaluate(
            (value) =>
              window.finishCancel({
                ...value,
                status: "succeeded",
                result: { version: 1 },
              }),
            job,
          );
          assert.equal(await page.evaluate(() => window.published), 0);
          assert.equal(await page.evaluate(() => window.expired), 0);
        },
      );
    } finally {
      await browser.close();
      server.closeAllConnections();
      await new Promise((r) => server.close(r));
    }
  },
);

