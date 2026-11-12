import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { fileURLToPath } from "node:url";
import { resolve } from "node:path";
import { mkdir } from "node:fs/promises";
import { build } from "esbuild";
import { chromium } from "playwright";

const mobile=fileURLToPath(new URL("../..",import.meta.url));
test("Shopify ana yol olarak görünür, CSV isteğe bağlı açılır",{timeout:45000},async(t)=>{
  const bundle=await build({stdin:{resolveDir:mobile,sourcefile:"source-fixture.tsx",loader:"tsx",contents:`
    import React,{useState} from "react";import{createRoot}from"react-dom/client";
    import{ShopifyConnectionCard}from"./src/stores/connections/ShopifyConnectionCard";
    import{CsvUploadSection}from"./src/stores/importing/CsvUploadSection";
    const client={shopifyConnection:async()=>({available:false,connection:null})};
    function App(){const[draft,setDraft]=useState(false);window.setDraft=setDraft;
      return <div style={{padding:16,fontFamily:"Arial",display:"flex",flexDirection:"column",gap:20}}>
        <ShopifyConnectionCard client={client} store={{id:"store"}} disabled={false} onAuthorize={()=>{}} onSessionExpired={()=>{}}/>
        <CsvUploadSection hasWork={draft} disabled={false}><button>CSV dosyamı seç</button><input aria-label="Dosya düzeni"/></CsvUploadSection>
      </div>;}
    createRoot(document.getElementById("root")).render(<App/>);
  `},bundle:true,write:false,platform:"browser",target:"es2022",alias:{"react-native":"react-native-web"},define:{__DEV__:"false","process.env.NODE_ENV":'"production"'}});
  const server=http.createServer((req,res)=>{res.setHeader("Content-Type",req.url==="/bundle.js"?"text/javascript":"text/html");res.end(req.url==="/bundle.js"?bundle.outputFiles[0].contents:'<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><div id="root"></div><script src="/bundle.js"></script>');});
  await new Promise(r=>server.listen(0,"127.0.0.1",r));const browser=await chromium.launch();
  try{
    const page=await browser.newPage({viewport:{width:360,height:800}});await page.goto(`http://127.0.0.1:${server.address().port}`);
    await t.test("kurulum kapalıyken Shopify kaybolmaz ve CSV yükleme varsayılan kapalıdır",async()=>{
      await page.getByText("Shopify mağazanı bağla",{exact:true}).waitFor();
      assert.equal(await page.getByRole("button",{name:"Shopify ile bağlan",exact:true}).isDisabled(),true);
      assert.equal(await page.getByRole("button",{name:"CSV dosyamı seç",exact:true}).count(),0);
      assert.equal(await page.getByRole("button",{name:"Dosyayla veri ekle",exact:true}).getAttribute("aria-expanded"),"false");
      assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false);
      const artifacts=resolve(mobile,"../../artifacts/import-ux");await mkdir(artifacts,{recursive:true});await page.screenshot({path:resolve(artifacts,"shopify-first-setup.png"),fullPage:true});
    });
    await t.test("dosya akışı yalnızca seçilince açılır",async()=>{
      await page.getByRole("button",{name:"Dosyayla veri ekle",exact:true}).click();await page.getByRole("button",{name:"CSV dosyamı seç",exact:true}).waitFor();
      await page.getByRole("button",{name:"Dosyayla veri ekleme açık",exact:true}).click();
      assert.equal(await page.getByRole("button",{name:"CSV dosyamı seç",exact:true}).count(),0);
    });
    await t.test("devam eden dosya taslağı kendiliğinden açılır ve gizlenerek kaybolmaz",async()=>{
      await page.evaluate(()=>window.setDraft(true));await page.getByRole("button",{name:"CSV dosyamı seç",exact:true}).waitFor();
      const disclosure=page.getByRole("button",{name:"Dosyayla veri ekleme açık",exact:true});assert.equal(await disclosure.isDisabled(),true);
      await page.getByLabel("Dosya düzeni").fill("Kaydedilmemiş seçim");assert.equal(await page.getByLabel("Dosya düzeni").inputValue(),"Kaydedilmemiş seçim");
    });
  }finally{await browser.close();server.closeAllConnections();await new Promise(r=>server.close(r));}
});
