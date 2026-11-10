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
const headers = [
  "order_number",
  "line_number",
  "ordered_at",
  "customer_code",
  "sku",
  "product_name",
  "quantity",
  "unit_price",
  "discount_amount",
  "status",
  "refund_amount",
];
const inspection = {
  headers,
  suggestedColumns: Object.fromEntries(headers.map((h) => [h, h])),
  delimiter: "comma",
  rowCount: 8,
  samples: [
    [
      "S1",
      "1",
      "2026-01-10T14:30:00+03:00",
      "C1",
      "P1",
      "Ürün",
      "1",
      "10.00",
      "0",
      "paid",
      "0",
    ],
  ],
  columnValues: { status: ["paid", "pending", "cancelled"] },
  formats: {
    numberCandidates: ["invariant"],
    dateCandidates: ["iso"],
    numberFormat: "invariant",
    dateFormat: "iso",
  },
};
test(
  "Aktarım ekranı tanınan alanları gizler ve yalnızca belirsizliği sorar",
  { timeout: 45_000 },
  async (t) => {
    const bundle = await build({
      stdin: {
        resolveDir: mobile,
        sourcefile: "import-ui-fixture.tsx",
        loader: "tsx",
        contents: `
      import React from "react";
      import { createRoot } from "react-dom/client";
      import { CsvMappingEditor } from "./src/stores/importing/CsvMappingEditor";
      import { ImportErrors } from "./src/stores/importing/ImportErrors";
      const root = createRoot(document.getElementById("root")); let generation = 0;
      window.showImport = (inspection) => {
        window.previewCalls = 0;
        const client = { inspectCsv: async () => inspection, mappingProfiles: async () => [],
          previewMapped: async () => { window.previewCalls++; return { id: "preview", netSales: 1170 }; } };
        root.render(<CsvMappingEditor key={++generation} client={client} store={{ id: "store", currency: "TRY", timeZone: "Europe/Istanbul" }}
          bytes={new Uint8Array([1])} fileName="satışlar.csv" disabled={false} onInvalidate={() => {}}
          onPreview={() => {}} onRememberChange={() => {}} onSessionExpired={() => {}} />);
      };
      window.showErrors = (errors) => root.render(<ImportErrors key={++generation} errors={errors} />);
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
      if (req.url === "/app.js") {
        res.setHeader("Content-Type", "text/javascript");
        res.end(bundle.outputFiles[0].contents);
      } else {
        res.setHeader("Content-Type", "text/html");
        res.end(
          '<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>body{margin:0;background:#f4f7fb;padding:16px;box-sizing:border-box}</style><div id="root"></div><script src="/app.js"></script>',
        );
      }
    });
    let browser;
    try {
      await new Promise((r, reject) => {
        server.once("error", reject);
        server.listen(0, "127.0.0.1", r);
      });
      browser = await chromium.launch();
      const page = await browser.newPage({
        viewport: { width: 430, height: 932 },
      });
      const errors = [];
      page.on("pageerror", (e) => errors.push(e.message));
      await page.goto(`http://127.0.0.1:${server.address().port}`);
      await t.test("tanınan dosyada uzun eşleme formu açılmaz", async () => {
        await page.evaluate((i) => window.showImport(i), inspection);
        await page.getByText("Dosyan hazır", { exact: true }).waitFor();
        assert.equal(await page.evaluate(() => window.previewCalls), 1);
        assert.equal(
          await page.getByRole("button", { name: /^Sipariş numarası/ }).count(),
          0,
        );
        assert.equal(
          await page
            .getByRole("button", { name: /^Tarihleri nasıl okuyalım/ })
            .count(),
          0,
        );
        assert.equal(
          await page.getByRole("button", { name: /^Durum:/ }).count(),
          0,
        );
        await mkdir(artifacts, { recursive: true });
        await page.screenshot({
          path: resolve(artifacts, "automatic-import.png"),
        });
        await page
          .getByRole("button", {
            name: "Dosya ayarlarını incele veya değiştir",
            exact: true,
          })
          .click();
        assert.equal(
          await page.getByRole("button", { name: /^Sipariş numarası/ }).count(),
          1,
        );
      });
      await t.test(
        "belirsiz tarihte tek seçim istenir ve seçmeden önizleme çağrılmaz",
        async () => {
          await page.evaluate((i) => window.showImport(i), {
            ...inspection,
            samples: [
              inspection.samples[0].map((v, n) => (n === 2 ? "03/04/2026" : v)),
            ],
            formats: {
              ...inspection.formats,
              dateFormat: null,
              dateCandidates: ["dd/MM/yyyy", "MM/dd/yyyy"],
            },
          });
          await page
            .getByText("Dosyanı kontrol edelim", { exact: true })
            .waitFor();
          await page
            .getByRole("button", { name: /^Tarihleri nasıl okuyalım/ })
            .waitFor();
          assert.equal(await page.evaluate(() => window.previewCalls), 0);
          assert.equal(
            await page
              .getByRole("button", { name: /^Sipariş numarası/ })
              .count(),
            0,
          );
          await page
            .getByRole("button", { name: /^Tarihleri nasıl okuyalım/ })
            .click();
          await page
            .getByRole("button", {
              name: "Gün önce — 3 Nisan 2026",
              exact: true,
            })
            .click();
          await page
            .getByRole("button", { name: "Önizlemeyi hazırla", exact: true })
            .click();
          await page.getByText("Dosyan hazır", { exact: true }).waitFor();
          assert.equal(await page.evaluate(() => window.previewCalls), 1);
        },
      );
      await t.test(
        "belirsiz iade ve indirim sütunu sıfır varsayımına zorlanmaz",
        async () => {
          await page.evaluate((i) => window.showImport(i), {
            ...inspection,
            headers: [...inspection.headers, "Discount", "Refund"],
            suggestedColumns: Object.fromEntries(
              Object.entries(inspection.suggestedColumns).filter(
                ([key]) => !["discount_amount", "refund_amount"].includes(key),
              ),
            ),
          });
          await page
            .getByText("Dosyanı kontrol edelim", { exact: true })
            .waitFor();
          assert.equal(await page.evaluate(() => window.previewCalls), 0);
          assert.equal(
            await page
              .getByRole("button", { name: /^Satır indirim tutarı:/ })
              .count(),
            1,
          );
          assert.equal(
            await page
              .getByRole("button", { name: /^Satır iade tutarı:/ })
              .count(),
            1,
          );
          assert.equal(
            await page
              .getByRole("checkbox", { name: /Bu dosyada indirim ve iade yok/ })
              .getAttribute("aria-checked"),
            "false",
          );
          const zeroChoice = page.getByRole("checkbox", {
            name: /Bu dosyada indirim ve iade yok/,
          });
          await zeroChoice.click();
          await page.getByRole("checkbox", { name: /Bu dosyada indirim ve iade yok/, checked: true }).waitFor();
          assert.equal(await zeroChoice.getAttribute("aria-checked"), "true");
        },
      );
      await t.test(
        "sekiz satırlık tarih hatası tek kartta özetlenir",
        async () => {
          await page.evaluate(
            (errors) => window.showErrors(errors),
            Array.from({ length: 8 }, (_, n) => ({
              row: n + 2,
              field: "ordered_at",
              message: "Tarih okunamadı. Dosyanın tarih biçimini kontrol edin.",
            })),
          );
          await page
            .getByText("Sipariş tarihi · 8 satır", { exact: true })
            .waitFor();
          assert.equal(
            await page
              .getByText(
                "Tarih okunamadı. Dosyanın tarih biçimini kontrol edin.",
                { exact: true },
              )
              .count(),
            1,
          );
          assert.equal(await page.getByText(/^Satır 2:/).count(), 0);
          await page.screenshot({
            path: resolve(artifacts, "grouped-errors.png"),
          });
          await page
            .getByRole("button", {
              name: "Satır ayrıntılarını göster",
              exact: true,
            })
            .click();
          assert.equal(await page.getByText(/^Satır 2:/).count(), 1);
        },
      );
      assert.deepEqual(errors, []);
    } finally {
      await browser?.close();
      server.closeAllConnections();
      await new Promise((r) => server.close(r));
    }
  },
);
