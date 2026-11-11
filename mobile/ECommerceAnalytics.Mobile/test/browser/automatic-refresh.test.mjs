import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { fileURLToPath } from "node:url";
import { resolve } from "node:path";
import { mkdir } from "node:fs/promises";
import { build } from "esbuild";
import { chromium } from "playwright";

const mobile=fileURLToPath(new URL("../..",import.meta.url));
const artifacts=resolve(mobile,"../../artifacts/import-ux");
test("Otomatik rapor güncellemesi açık onay ister ve tek işlemle durdurulur",{timeout:45_000},async(t)=>{
  const bundle=await build({stdin:{resolveDir:mobile,sourcefile:"automatic-refresh-fixture.tsx",loader:"tsx",contents:`
    import React,{useState} from "react";import{createRoot}from"react-dom/client";
    import{AutomaticRefreshPanel}from"./src/stores/connections/AutomaticRefreshPanel";
    const initial={enabled:false,canEnable:false,nextRunAt:null,lastSucceededAt:null,errorCode:null,message:null,activeJobId:null};
    window.changes=[];window.failChange=false;window.liveChanges=[];
    function App(){const[state,setState]=useState(initial);const[busy,setBusy]=useState(false);
      window.fixture=(ready)=>setState({...initial,canEnable:ready});
      window.liveFixture=(enabled=false,pending=false)=>setState({...initial,enabled:true,canEnable:true,liveUpdates:{available:true,enabled,pending,lastReceivedAt:pending?"2026-11-11T10:00:00Z":null,lastAppliedAt:null}});
      return <div style={{padding:20,fontFamily:"Arial,sans-serif"}}><h2>Shopify raporların</h2>
      <AutomaticRefreshPanel timeZone="Europe/Istanbul" state={state} disabled={busy} onChange={async(enabled)=>{
        window.changes.push(enabled);setBusy(true);
        try{if(window.failChange)throw new Error("Sunucuya ulaşılamadı. Tekrar deneyebilirsin.");
        setState({...state,enabled,nextRunAt:enabled?"2026-11-10T16:00:00Z":null});}finally{setBusy(false);}
      }} onLiveChange={async(enabled)=>{window.liveChanges.push(enabled);setState({...state,liveUpdates:{...state.liveUpdates,enabled}});}}/></div>;}
    createRoot(document.getElementById("root")).render(<App/>);`},bundle:true,write:false,platform:"browser",target:"es2022",alias:{"react-native":"react-native-web"},define:{__DEV__:"false","process.env.NODE_ENV":'"production"'}});
  const server=http.createServer((req,res)=>{res.setHeader("Content-Type",req.url==="/bundle.js"?"text/javascript":"text/html");res.end(req.url==="/bundle.js"?bundle.outputFiles[0].contents:'<meta name="viewport" content="width=device-width,initial-scale=1"><div id="root"></div><script src="/bundle.js"></script>');});
  await new Promise(r=>server.listen(0,"127.0.0.1",r));const browser=await chromium.launch();
  try{
    const page=await browser.newPage({viewport:{width:430,height:932}});await page.goto(`http://127.0.0.1:${server.address().port}`);
    await t.test("ilk rapor onaylanmadan otomatik güncelleme sunulmaz",async()=>{
      await page.getByText("Otomatik güncelleme kapalı",{exact:true}).waitFor();
      assert.equal(await page.getByRole("button").count(),0);assert.deepEqual(await page.evaluate(()=>window.changes),[]);
    });
    await t.test("açma düğmesi yalnızca kapsamı açıklar; ikinci onay işlemi başlatır",async()=>{
      await page.evaluate(()=>window.fixture(true));await page.getByRole("button",{name:"Raporları otomatik güncelle",exact:true}).click();
      await page.getByText(/60 günden eski siparişlerdeki yeni değişiklikler kontrol edilemez/).waitFor();assert.deepEqual(await page.evaluate(()=>window.changes),[]);
      assert.equal(await page.locator("input").count(),0);assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false);
      await mkdir(artifacts,{recursive:true});await page.screenshot({path:resolve(artifacts,"automatic-refresh-consent.png")});
      await page.getByRole("button",{name:"Onayla ve otomatiği aç",exact:true}).click();await page.getByText("Otomatik güncelleme açık",{exact:true}).waitFor();
      assert.deepEqual(await page.evaluate(()=>window.changes),[true]);await page.getByText(/yaklaşık saatte bir/).waitFor();
      await page.getByText(/Sonraki kontrol: .*19:00 .*Europe\/Istanbul/).waitFor();
      await page.screenshot({path:resolve(artifacts,"automatic-refresh-enabled.png")});
    });
    await t.test("kapatma isteği tek işlemle gönderilir",async()=>{
      await page.getByRole("button",{name:"Otomatik güncellemeyi kapat",exact:true}).click();await page.getByText("Otomatik güncelleme kapalı",{exact:true}).waitFor();
      assert.deepEqual(await page.evaluate(()=>window.changes),[true,false]);
    });
    await t.test("başarısız istek açıkmış gibi gösterilmez ve tekrar onaylanabilir",async()=>{
      await page.evaluate(()=>{window.failChange=true;});await page.getByRole("button",{name:"Raporları otomatik güncelle",exact:true}).click();
      await page.getByRole("button",{name:"Onayla ve otomatiği aç",exact:true}).click();await page.getByRole("alert").waitFor();
      await page.getByText("Otomatik güncelleme kapalı",{exact:true}).waitFor();assert.equal(await page.getByRole("button",{name:"Onayla ve otomatiği aç",exact:true}).isEnabled(),true);
    });
    await t.test("hızlı güncelleme açıklaması onaydan önce istek göndermez",async()=>{
      await page.evaluate(()=>window.liveFixture());await page.getByRole("button",{name:"Hızlı güncellemeyi aç",exact:true}).click();
      await page.getByText(/Mevcut 60 günlük erişim sınırı değişmez/).waitFor();
      assert.deepEqual(await page.evaluate(()=>window.liveChanges),[]);
      await page.getByRole("button",{name:"Onayla ve hızlı güncellemeyi aç",exact:true}).click();
      await page.getByText("Hızlı güncelleme açık",{exact:true}).waitFor();
      assert.deepEqual(await page.evaluate(()=>window.liveChanges),[true]);
    });
    await t.test("bekleyen bildirim ve tek işlemle kapatma anlaşılır gösterilir",async()=>{
      await page.evaluate(()=>window.liveFixture(true,true));await page.getByText(/Yeni bir değişiklik bildirildi/).waitFor();
      assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false);
      await page.screenshot({path:resolve(artifacts,"shopify-live-updates.png"),fullPage:true});
      await page.getByRole("button",{name:"Hızlı güncellemeyi kapat",exact:true}).click();
      await page.getByText("Hızlı güncelleme kapalı",{exact:true}).waitFor();
      assert.deepEqual(await page.evaluate(()=>window.liveChanges),[true,false]);
    });
  }finally{await browser.close();await new Promise(r=>server.close(r));}
});

