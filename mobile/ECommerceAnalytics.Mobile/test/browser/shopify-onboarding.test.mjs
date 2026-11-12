import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { fileURLToPath } from "node:url";
import { resolve } from "node:path";
import { mkdir } from "node:fs/promises";
import { build } from "esbuild";
import { chromium } from "playwright";

const mobile = fileURLToPath(new URL("../..", import.meta.url));
test("Shopify kurulumu ilk rapordan açık onaylı otomatik takibe geçer", { timeout: 45000 }, async t => {
  const bundle = await build({ stdin: { resolveDir: mobile, sourcefile: "onboarding-fixture.tsx", loader: "tsx", contents: `
    import React,{useState} from "react";import{createRoot}from"react-dom/client";
    import{ShopifyConnectionCard}from"./src/stores/connections/ShopifyConnectionCard";
    import{SalesPlatformPicker}from"./src/stores/connections/SalesPlatformPicker";
    const root=createRoot(document.getElementById("root"));let generation=0;
    window.showSetup=(mode="first",compact=false)=>{
      window.preparations=0;window.received=0;window.changes=[];window.managed=0;
      const verified={id:"store",currency:"TRY",timeZone:"Europe/Istanbul",version:0};
      const initial={...verified,currency:compact&&mode!=="reportMismatch"?"TRY":"USD",timeZone:compact&&mode!=="reportMismatch"?"Europe/Istanbul":"America/New_York",version:mode==="publishedMismatch"?1:0};
      let state={available:mode!=="paused",connection:{provider:"shopify",status:"connected",shopDomain:"demo.myshopify.com",currency:"TRY",timeZone:"Europe/Istanbul",orderSyncSupported:true},
        automaticRefresh:{enabled:false,canEnable:mode==="automation",nextRunAt:null,lastSucceededAt:null,message:null,activeJobId:null}};
      const client={shopifyConnection:async()=>state,salesPlatforms:async()=>({platforms:[],linkedPlatform:"shopify"}),
        prepareShopifyReport:async()=>{window.preparations++;return new Promise((resolve,reject)=>{
          window.finish=()=>resolve({store:verified,job:{id:"first-job",status:"preparing"}});
          window.fail=()=>reject(new Error("request-body-secret"));});},
        setAutomaticRefresh:async(_s,enabled)=>{window.changes.push(enabled);state={...state,automaticRefresh:{...state.automaticRefresh,enabled}};return state.automaticRefresh;}};
      function App(){const[store,setStore]=useState(initial);const[busy,setBusy]=useState(false);const[selection,setSelection]=useState("shopify");
        return <div style={{padding:16,display:"flex",flexDirection:"column",gap:16,fontFamily:"Arial"}}>
          {!compact&&<SalesPlatformPicker client={client} store={store} selection={selection} onSelect={setSelection} locked={busy} onSessionExpired={()=>{}}/>}
          <ShopifyConnectionCard client={client} store={store} compact={compact} disabled={false}
            onBusyChange={setBusy} onStoreUpdated={setStore} onImportStarted={()=>window.received++}
            onAuthorize={()=>{}} onSessionExpired={()=>{}} onManageConnection={()=>window.managed++}/>
          <div aria-label="Kayıtlı ayarlar">{store.currency} / {store.timeZone}</div>
        </div>;}
      root.render(<App key={++generation}/>);
    };` }, bundle: true, write: false, platform: "browser", target: "es2022",
    alias: { "react-native": "react-native-web" }, define: { __DEV__: "false", "process.env.NODE_ENV": '"production"' } });
  const server = http.createServer((req, res) => {
    res.setHeader("Content-Type", req.url === "/bundle.js" ? "text/javascript" : "text/html");
    res.end(req.url === "/bundle.js" ? bundle.outputFiles[0].contents
      : '<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><div id="root"></div><script src="/bundle.js"></script>');
  });
  await new Promise(r => server.listen(0, "127.0.0.1", r));
  const browser = await chromium.launch();
  try {
    const page = await browser.newPage({ viewport: { width: 360, height: 800 } });
    const errors = []; page.on("pageerror", e => errors.push(e.message));
    await page.goto(`http://127.0.0.1:${server.address().port}`);
    await t.test("tek hazırlık işlemi ayarları alır ve ağ beklerken platform değişmez", async () => {
      await page.evaluate(() => window.showSetup());
      await page.getByText(/2. adım/).waitFor();
      await page.getByText(/boş mağazanın para birimi ve saat dilimi Shopify'dan alınacak/).waitFor();
      assert.equal(await page.getByLabel("Kayıtlı ayarlar").innerText(), "USD / America/New_York");
      await page.getByRole("button", { name: "İlk raporumu hazırla", exact: true }).click();
      assert.equal(await page.getByRole("button", { name: "Başka platform seç", exact: true }).isDisabled(), true);
      assert.equal(await page.evaluate(() => window.preparations), 1); assert.equal(await page.evaluate(() => window.received), 0);
      await page.evaluate(() => window.finish()); await page.waitForFunction(() => window.received === 1);
      assert.equal(await page.getByLabel("Kayıtlı ayarlar").innerText(), "TRY / Europe/Istanbul");
      assert.deepEqual(await page.evaluate(() => window.changes), []);
    });
    await t.test("hata ayarları değiştirmez ve teknik hata metni gösterilmez", async () => {
      await page.evaluate(() => window.showSetup());
      await page.getByRole("button", { name: "İlk raporumu hazırla", exact: true }).click();
      await page.evaluate(() => window.fail()); await page.getByRole("alert").waitFor();
      assert.equal(await page.getByLabel("Kayıtlı ayarlar").innerText(), "USD / America/New_York");
      assert.equal(await page.getByText("request-body-secret", { exact: true }).count(), 0);
      assert.equal(await page.getByRole("button", { name: "İlk raporumu hazırla", exact: true }).isEnabled(), true);
    });
    await t.test("veri içeren mağazada ayarlar kendiliğinden değiştirilmez", async () => {
      await page.evaluate(() => window.showSetup("publishedMismatch"));
      await page.getByText(/Veri içeren mağazanın ayarları değiştirilemez/).waitFor();
      assert.equal(await page.getByRole("button", { name: /İlk raporumu hazırla|Siparişleri getir/ }).count(), 0);
      assert.equal(await page.evaluate(() => window.preparations), 0);
    });
    await t.test("rapor ekranında otomatik takip açık onayla açılır", async () => {
      await page.evaluate(() => window.showSetup("automation", true));
      await page.getByRole("button", { name: "Raporları otomatik güncelle", exact: true }).click();
      assert.deepEqual(await page.evaluate(() => window.changes), []);
      await page.getByRole("button", { name: "Onayla ve otomatiği aç", exact: true }).click();
      await page.getByText("Otomatik güncelleme açık", { exact: true }).waitFor();
      assert.deepEqual(await page.evaluate(() => window.changes), [true]);
      assert.equal(await page.getByRole("textbox").count(), 0);
      assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth), false);
      const artifacts = resolve(mobile, "../../artifacts/import-ux"); await mkdir(artifacts, { recursive: true });
      await page.screenshot({ path: resolve(artifacts, "shopify-report-automation.png"), fullPage: true });
    });
    await t.test("kapatılan mağazanın geciken hazırlık yanıtı yeni ekranı değiştirmez", async () => {
      await page.evaluate(() => window.showSetup());
      await page.getByRole("button", { name: "İlk raporumu hazırla", exact: true }).click();
      await page.evaluate(() => { const finish=window.finish;window.showSetup("publishedMismatch");setTimeout(finish,30); });
      await page.getByText(/Veri içeren mağazanın ayarları değiştirilemez/).waitFor();
      assert.equal(await page.evaluate(() => window.received),0);
      assert.equal(await page.getByLabel("Kayıtlı ayarlar").innerText(), "USD / America/New_York");
    });
    await t.test("rapor ayarı sağlayıcıdan farklıysa otomatik takip açılmaz", async () => {
      await page.evaluate(() => window.showSetup("reportMismatch",true));
      await page.getByText(/raporunun para birimi veya saat dilimi farklı/).waitFor();
      assert.equal(await page.getByRole("button", { name: "Raporları otomatik güncelle", exact: true }).count(),0);
    });
    await t.test("duraklatılan bağlantı otomatik takip açıkmış gibi sunulmaz", async () => {
      await page.evaluate(() => window.showSetup("paused", true));
      await page.getByText(/bağlantın duraklatıldı/).waitFor();
      assert.equal(await page.getByText("Otomatik güncelleme açık", { exact: true }).count(), 0);
      await page.getByRole("button", { name: "Mağaza bağlantısını yönet", exact: true }).click();
      assert.equal(await page.evaluate(() => window.managed), 1);
    });
    assert.deepEqual(errors, []);
  } finally { await browser.close(); server.closeAllConnections(); await new Promise(r => server.close(r)); }
});
