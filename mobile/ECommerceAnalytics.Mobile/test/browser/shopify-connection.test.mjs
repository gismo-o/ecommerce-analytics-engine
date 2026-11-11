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
test(
  "Shopify bağlantısı tek alanla başlar ve siparişler onaydan önce yayımlanmaz",
  { timeout: 45_000 },
  async (t) => {
    const bundle = await build({
      stdin: {
        resolveDir: mobile,
        sourcefile: "shopify-fixture.tsx",
        loader: "tsx",
        contents: `
    import React from "react";
    import { createRoot } from "react-dom/client";
    import { ShopifyConnectionCard } from "./src/stores/connections/ShopifyConnectionCard";
    const root=createRoot(document.getElementById("root"));let generation=0;
    window.showConnection=(connected=false,available=true)=>{
      window.started="";window.navigation="";window.disconnected=0;window.expired=0;window.orderStarts=0;window.prepared=0;
      let connection=connected?{provider:"shopify",status:"connected",shopDomain:"demo.myshopify.com",shopName:"Deneme mağazası",currency:"TRY",timeZone:"Europe/Istanbul",verifiedAt:"2026-11-06T12:00:00Z",orderSyncSupported:true}:null;
      const client={shopifyConnection:async()=>({available,connection}),startShopify:async(_s,shop)=>{window.started=shop;return "https://demo.myshopify.com/admin/oauth/authorize?client_id=public";},
        prepareShopifyOrders:async()=>{window.orderStarts++;return {id:"job-a",status:"preparing"};},verifyShopify:async()=>connection,disconnectShopify:async()=>{window.disconnected++;connection={...connection,status:"disconnected"};}};
      root.render(<ShopifyConnectionCard key={++generation} client={client} store={{id:"store-a"}} disabled={false} onAuthorize={(url)=>{window.navigation=url;}} onImportStarted={()=>window.prepared++} onSessionExpired={()=>window.expired++}/>);
    };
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
          : '<meta name="viewport" content="width=device-width,initial-scale=1"><div id="root"></div><script src="/bundle.js"></script>',
      );
    });
    await new Promise((r) => server.listen(0, "127.0.0.1", r));
    const browser = await chromium.launch();
    try {
      const page = await browser.newPage({
        viewport: { width: 430, height: 932 },
      });
      await page.goto(`http://127.0.0.1:${server.address().port}`);
      await t.test(
        "mağaza adresi dışında elle anahtar girişi istenmez",
        async () => {
          await page.evaluate(() => window.showConnection());
          await page
            .getByLabel("Shopify mağaza adresi")
            .fill("demo.myshopify.com");
          assert.equal(await page.getByRole("textbox").count(), 1);
          await page
            .getByRole("button", { name: "Shopify ile bağlan", exact: true })
            .click();
          await page.waitForFunction(() =>
            window.navigation.startsWith("https://demo.myshopify.com/"),
          );
          assert.equal(
            await page.evaluate(() => window.started),
            "demo.myshopify.com",
          );
          await mkdir(artifacts, { recursive: true });
          await page.screenshot({
            path: resolve(artifacts, "shopify-start.png"),
          });
        },
      );
      await t.test(
        "bağlantıdan sonra tek düğmeyle sipariş hazırlama başlar",
        async () => {
          await page.evaluate(() => window.showConnection(true));
          await page.getByText("Shopify'a bağlı", { exact: true }).waitFor();
          await page
            .getByText(/Son 60 günün siparişlerini dosya yüklemeden al/)
            .waitFor();
          await page.getByRole("button",{name:"Siparişleri getir",exact:true}).click();
          await page.waitForFunction(()=>window.prepared===1);
          assert.equal(await page.evaluate(()=>window.orderStarts),1);
          await page.getByText(/Siparişler sunucuda hazırlanıyor/).waitFor();
          assert.equal(await page.getByRole("textbox").count(), 0);
          await page.getByRole("button", { name: /Bağlantı ayarları/ }).click();
          await page
            .getByRole("button", { name: "Bağlantıyı kontrol et", exact: true })
            .click();
          await page
            .getByText("Shopify bağlantın doğrulandı.", { exact: true })
            .waitFor();
          await page.screenshot({
            path: resolve(artifacts, "shopify-connected.png"),
          });
        },
      );
      await t.test(
        "bağlantıyı kesmek onay ister ve raporların kalacağı açıklanır",
        async () => {
          await page
            .getByRole("button", { name: "Bağlantıyı kes", exact: true })
            .click();
          assert.equal(await page.evaluate(() => window.disconnected), 0);
          await page.getByText(/Raporların kalır/).waitFor();
          await page
            .getByRole("button", { name: "Vazgeç", exact: true })
            .click();
          assert.equal(await page.evaluate(() => window.disconnected), 0);
          await page
            .getByRole("button", { name: "Bağlantıyı kes", exact: true })
            .click();
          await page
            .getByRole("button", { name: "Evet, bağlantıyı kes", exact: true })
            .click();
          await page
            .getByText("Erişim bilgileri silindi. Raporların korundu.", {
              exact: true,
            })
            .waitFor();
          assert.equal(await page.evaluate(() => window.disconnected), 1);
        },
      );
      await t.test(
        "sunucu yapılandırılmadıysa çalışmayan bağlantı düğmesi çıkmaz",
        async () => {
          await page.evaluate(() => window.showConnection(false, false));
          await page
            .getByRole("button", { name: "Shopify ile bağlan", exact: true })
            .waitFor({ state: "detached" });
          assert.equal(await page.getByRole("textbox").count(), 0);
        },
      );
    } finally {
      await browser.close();
      server.closeAllConnections();
      await new Promise((r) => server.close(r));
    }
  },
);

