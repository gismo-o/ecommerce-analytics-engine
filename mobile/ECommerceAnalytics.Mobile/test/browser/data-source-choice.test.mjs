import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { fileURLToPath } from "node:url";
import { resolve } from "node:path";
import { mkdir } from "node:fs/promises";
import { build } from "esbuild";
import { chromium } from "playwright";

const mobile=fileURLToPath(new URL("../..",import.meta.url));
test("Platform seçimi, mevcut bağlantı ve dosya taslağı korunur",{timeout:45000},async(t)=>{
  const bundle=await build({stdin:{resolveDir:mobile,sourcefile:"source-fixture.tsx",loader:"tsx",contents:`
    import React,{useState} from "react";import{createRoot}from"react-dom/client";
    import{ShopifyConnectionCard}from"./src/stores/connections/ShopifyConnectionCard";
    import{SalesPlatformPicker}from"./src/stores/connections/SalesPlatformPicker";
    import{ApiError}from"./src/stores/client";
    const platforms=[{id:"shopify",name:"Shopify",kind:"store",availability:"unavailable"},
      {id:"woocommerce",name:"WooCommerce",kind:"store",availability:"planned"},
      {id:"trendyol",name:"Trendyol",kind:"marketplace",availability:"planned"},
      {id:"hepsiburada",name:"Hepsiburada",kind:"marketplace",availability:"planned"},
      {id:"amazon",name:"Amazon",kind:"marketplace",availability:"planned"},
      {id:"csv",name:"Satış dosyası",kind:"file",availability:"available"}];
    window.linked=false;window.fail=false;window.expired=0;window.authorizations=0;
    const client={salesPlatforms:async()=>{if(window.fail)throw new ApiError(401,"expired");return{platforms,linkedPlatform:window.linked?"shopify":null};},
      shopifyConnection:async()=>({available:false,connection:null})};
    function App(){const[selection,setSelection]=useState("initial");const[locked,setLocked]=useState(false);const[revision,setRevision]=useState(0);
      window.setLocked=setLocked;window.reset=()=>{setSelection("initial");setRevision(n=>n+1);};
      return <div style={{padding:16,fontFamily:"Arial",display:"flex",flexDirection:"column",gap:20}}>
        <SalesPlatformPicker key={revision} client={client} store={{id:"store"}} selection={selection} onSelect={setSelection} locked={locked} onSessionExpired={()=>window.expired++}/>
        <div style={{display:selection==="shopify"?"block":"none"}}><ShopifyConnectionCard client={client} store={{id:"store"}} disabled={false} onAuthorize={()=>window.authorizations++} onSessionExpired={()=>{}}/></div>
        <div style={{display:selection==="csv"?"block":"none"}}><button>CSV dosyamı seç</button><input aria-label="Dosya düzeni"/></div>
      </div>;}
    createRoot(document.getElementById("root")).render(<App/>);
  `},bundle:true,write:false,platform:"browser",target:"es2022",alias:{"react-native":"react-native-web"},define:{__DEV__:"false","process.env.NODE_ENV":'"production"'}});
  const server=http.createServer((req,res)=>{res.setHeader("Content-Type",req.url==="/bundle.js"?"text/javascript":"text/html");res.end(req.url==="/bundle.js"?bundle.outputFiles[0].contents:'<meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><div id="root"></div><script src="/bundle.js"></script>');});
  await new Promise(r=>server.listen(0,"127.0.0.1",r));const browser=await chromium.launch();
  try{
    const page=await browser.newPage({viewport:{width:360,height:800}});await page.goto(`http://127.0.0.1:${server.address().port}`);
    await t.test("yeni mağaza platform seçer, planlanan platformlara bağlanılamaz",async()=>{
      await page.getByRole("heading",{name:"Nerede satış yapıyorsun?"}).waitFor();
      assert.equal(await page.getByRole("button",{name:/^WooCommerce/}).isDisabled(),true);
      assert.equal(await page.getByRole("button",{name:/^Amazon/}).isDisabled(),true);
      assert.equal(await page.getByRole("button",{name:"CSV dosyamı seç",exact:true}).isVisible(),false);
      assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false);
      const artifacts=resolve(mobile,"../../artifacts/import-ux");await mkdir(artifacts,{recursive:true});
      await page.screenshot({path:resolve(artifacts,"platform-selection-mobile.png"),fullPage:true});
      await page.setViewportSize({width:1280,height:900});await page.screenshot({path:resolve(artifacts,"platform-selection-desktop.png"),fullPage:true});
      await page.setViewportSize({width:360,height:800});
    });
    await t.test("Shopify seçilince kurulum durumu açıklanır, seçim izin başlatmaz",async()=>{
      await page.getByRole("button",{name:/^Shopify —/}).click();await page.getByText("Shopify mağazanı bağla",{exact:true}).waitFor();
      assert.equal(await page.getByRole("button",{name:"Shopify ile bağlan",exact:true}).isDisabled(),true);
      assert.equal(await page.evaluate(()=>window.authorizations),0);
      await page.getByRole("button",{name:"Başka platform seç",exact:true}).click();
    });
    await t.test("dosya tek seçimle açılır, taslak sırasında platform değiştirilemez",async()=>{
      await page.getByRole("button",{name:/^Satış dosyası —/}).click();await page.getByRole("button",{name:"CSV dosyamı seç",exact:true}).waitFor();
      await page.getByLabel("Dosya düzeni").fill("Kaydedilmemiş seçim");await page.evaluate(()=>window.setLocked(true));
      await page.getByText(/Platform değiştirmek için devam eden işlemi tamamla/).waitFor();
      assert.equal(await page.getByRole("button",{name:"Başka platform seç",exact:true}).getAttribute("aria-disabled"),"true");
      assert.equal(await page.getByLabel("Dosya düzeni").inputValue(),"Kaydedilmemiş seçim");
      await page.evaluate(()=>window.setLocked(false));await page.getByRole("button",{name:"Başka platform seç",exact:true}).click();
      await page.getByRole("button",{name:/^Satış dosyası —/}).click();assert.equal(await page.getByLabel("Dosya düzeni").inputValue(),"Kaydedilmemiş seçim");
    });
    await t.test("mevcut Shopify bağlantısı doğrudan seçilir",async()=>{
      await page.evaluate(()=>{window.linked=true;window.reset();});await page.getByText("Satış kanalın: Shopify",{exact:true}).waitFor();
      assert.equal(await page.evaluate(()=>window.authorizations),0);
    });
    await t.test("yükleme hatası ve oturum süresi yönetilir, yeniden denenebilir",async()=>{
      await page.evaluate(()=>{window.linked=false;window.fail=true;window.reset();});await page.getByRole("alert").waitFor();
      assert.equal(await page.evaluate(()=>window.expired),1);await page.evaluate(()=>{window.fail=false;});
      await page.getByRole("button",{name:"Platformları yeniden yükle",exact:true}).click();await page.getByRole("button",{name:/^Shopify —/}).waitFor();
    });
  }finally{await browser.close();server.closeAllConnections();await new Promise(r=>server.close(r));}
});
