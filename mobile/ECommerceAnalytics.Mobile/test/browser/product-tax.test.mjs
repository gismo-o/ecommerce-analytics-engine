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
test("Ürün vergisi satıştan ayrı ve isteğe bağlı bir ayrıntı olarak gösterilir", { timeout: 45_000 }, async (t) => {
  const bundle = await build({
    stdin: { resolveDir: mobile, sourcefile: "product-tax-fixture.tsx", loader: "tsx", contents: `
      import React from "react";
      import {createRoot} from "react-dom/client";
      import {ProductTaxDetails} from "./src/stores/finance/ProductTaxDetails";
      createRoot(document.getElementById("root")).render(<>
        <h1>Vergi hariç net ürün satışı</h1><p id="net">₺90,00</p>
        <ProductTaxDetails taxes={{salesTax:36,refundedTax:18,netTax:18}} formatMoney={value=>new Intl.NumberFormat("tr-TR",{style:"currency",currency:"TRY"}).format(value)}/>
      </>);` },
    bundle: true, write: false, platform: "browser", target: "es2022", alias: { "react-native": "react-native-web" },
    define: { __DEV__: "false", "process.env.NODE_ENV": '"production"' },
  });
  const server = http.createServer((req, res) => {
    res.setHeader("Content-Type", req.url === "/bundle.js" ? "text/javascript" : "text/html");
    res.end(req.url === "/bundle.js" ? bundle.outputFiles[0].contents : '<meta name="viewport" content="width=device-width,initial-scale=1"><div id="root"></div><script src="/bundle.js"></script>');
  });
  await new Promise(r => server.listen(0, "127.0.0.1", r));
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ viewport: { width: 430, height: 932 } });
    await page.goto(`http://127.0.0.1:${server.address().port}`);
    await t.test("vergi ayrıntıları ana akışı uzatmadan kapalı başlar", async () => {
      const button = page.getByRole("button", { name: /Vergi ayrıntıları/ });
      await button.waitFor(); assert.equal(await button.getAttribute("aria-expanded"), "false");
      assert.equal(await page.getByText("Satışlardaki ürün vergisi", { exact: true }).count(), 0);
      assert.equal(await page.locator("#net").textContent(), "₺90,00");
    });
    await t.test("açılan vergi tutarları ürün satışına yeniden eklenmez", async () => {
      const button = page.getByRole("button", { name: /Vergi ayrıntıları/ }); await button.click();
      assert.equal(await button.getAttribute("aria-expanded"), "true");
      await page.getByText("Satışlardaki ürün vergisi", { exact: true }).waitFor();
      await page.getByText("₺36,00", { exact: true }).waitFor();
      assert.equal(await page.getByText("₺18,00", { exact: true }).count(), 2);
      assert.equal(await page.locator("#net").textContent(), "₺90,00");
      await page.getByText("Kargo vergisi bu tutarlara dahil değildir.", { exact: true }).waitFor();
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth), false);
      await mkdir(artifacts, { recursive: true }); await page.screenshot({ path: resolve(artifacts, "product-tax-details.png") });
      await button.click(); assert.equal(await button.getAttribute("aria-expanded"), "false");
    });
  } finally { await browser.close(); await new Promise(r => server.close(r)); }
});
