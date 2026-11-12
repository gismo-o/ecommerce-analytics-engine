import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { fileURLToPath } from "node:url";
import { resolve } from "node:path";
import { mkdir } from "node:fs/promises";
import { build } from "esbuild";
import { chromium } from "playwright";

const mobile=fileURLToPath(new URL("../..",import.meta.url));
test("Shopify geçmişi kapsamı açıklar ve boş mağazanın ayarları tek işlemle alınır",{timeout:45_000},async(t)=>{
  const bundle=await build({stdin:{resolveDir:mobile,sourcefile:"history-fixture.tsx",loader:"tsx",contents:`
    import React,{useState} from "react";
    import {createRoot} from "react-dom/client";
    import {ImportSourceNotice} from "./src/stores/connections/ImportSourceNotice";
    import {ShopifyConnectionCard} from "./src/stores/connections/ShopifyConnectionCard";
    const root=createRoot(document.getElementById("root"));
    const source={kind:"shopify",shopDomain:"demo.myshopify.com",windowStart:"2026-09-12T10:00:00Z",windowEnd:"2026-11-11T10:00:00Z",fetchedAt:"2026-11-11T10:01:00Z",historyStart:"2026-08-01T10:00:00Z"};
    const settings={id:"store",version:0,currency:"TRY",timeZone:"Europe/Istanbul"};
    window.adoptions=0;window.preparations=0;
    const client={shopifyConnection:async()=>({available:true,connection:{provider:"shopify",status:"connected",shopDomain:source.shopDomain,currency:"TRY",timeZone:"Europe/Istanbul",orderSyncSupported:true}}),
      prepareShopifyReport:async()=>{window.adoptions++;window.preparations++;return {store:settings,job:{id:"first-report",status:"preparing"}};}};
    function App(){const[store,setStore]=useState({...settings,currency:"USD",timeZone:"America/New_York"});
      return <div style={{padding:16,fontFamily:"Arial,sans-serif"}}><h1>Mağazam</h1>
        <ImportSourceNotice source={source} timeZone="Europe/Istanbul"/>
        <ShopifyConnectionCard client={client} store={store} disabled={false} onAuthorize={()=>{}} onSessionExpired={()=>{}} onStoreUpdated={setStore}/></div>;}
    createRoot(document.getElementById("root")).render(<App/>);
  `},bundle:true,write:false,platform:"browser",target:"es2022",alias:{"react-native":"react-native-web"},define:{__DEV__:"false","process.env.NODE_ENV":'"production"'}});
  const server=http.createServer((req,res)=>{
    res.setHeader("Content-Type",req.url==="/bundle.js"?"text/javascript":"text/html");
    res.end(req.url==="/bundle.js"?bundle.outputFiles[0].contents:'<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><style>body{margin:0;background:#f4f7fb}</style><div id="root"></div><script src="/bundle.js"></script>');
  });
  await new Promise(r=>server.listen(0,"127.0.0.1",r));const browser=await chromium.launch();
  try{
    const page=await browser.newPage({viewport:{width:360,height:800}});const errors=[];
    page.on("pageerror",e=>errors.push(e.message));await page.goto(`http://127.0.0.1:${server.address().port}`);
    await t.test("kapsam ve son güncelleme görünür, hesaplama ayrıntıları kapalı başlar",async()=>{
      await page.getByText("Shopify · Kaydedilen satış geçmişin",{exact:true}).waitFor();
      await page.getByText(/Daha eski siparişlerdeki yeni değişiklikler otomatik alınamaz/).waitFor();
      assert.equal(await page.getByText(/Bu tutar kâr veya nakit akışı değildir/).count(),0);
      assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false);
    });
    await t.test("ayrıntı açıldığında vergi, iade ve kâr ayrımı açıklanır",async()=>{
      await page.getByRole("button",{name:"Nasıl hesaplanıyor?",exact:true}).click();
      await page.getByText(/Bu tutar kâr veya nakit akışı değildir/).waitFor();
      await page.getByRole("button",{name:"Hesaplama ayrıntılarını kapat",exact:true}).click();
    });
    await t.test("ayarlar yalnızca hazırlık onayıyla alınır ve aynı işlem siparişleri hazırlar",async()=>{
      assert.equal(await page.evaluate(()=>window.adoptions),0);
      assert.equal(await page.getByRole("button",{name:"Shopify ayarlarını kullan",exact:true}).count(),0);
      await page.getByRole("button",{name:"İlk raporumu hazırla",exact:true}).click();
      await page.getByText(/Siparişler sunucuda hazırlanıyor/).waitFor();
      assert.equal(await page.evaluate(()=>window.adoptions),1);assert.equal(await page.evaluate(()=>window.preparations),1);
      const artifacts=resolve(mobile,"../../artifacts/import-ux");await mkdir(artifacts,{recursive:true});
      await page.screenshot({path:resolve(artifacts,"shopify-history.png"),fullPage:true});
      assert.deepEqual(errors,[]);
    });
  }finally{await browser.close();server.closeAllConnections();await new Promise(r=>server.close(r));}
});
