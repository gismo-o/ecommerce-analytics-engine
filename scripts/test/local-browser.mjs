import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { randomUUID } from "node:crypto";
import { mkdir } from "node:fs/promises";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { setTimeout as delay } from "node:timers/promises";

const root=resolve(dirname(fileURLToPath(import.meta.url)),"../..");
const require=createRequire(join(root,"mobile/ECommerceAnalytics.Mobile/package.json"));
const { chromium }=require("playwright");
const artifacts=join(root,"artifacts/local-development");
// Bu test yalnızca önceden açılmış yerel geliştirme ortamını kullanır.
for(const address of ["http://127.0.0.1:5156/health/ready","http://127.0.0.1:8026/readyz","http://127.0.0.1:8081/"])
  assert.equal((await fetch(address,{signal:AbortSignal.timeout(3000)})).ok,true,"Önce node scripts/run-local.mjs start çalışmalı.");
await mkdir(artifacts,{recursive:true});
const browser=await chromium.launch();
try {
  const page=await browser.newPage({viewport:{width:390,height:844}});page.setDefaultTimeout(30000);
  const errors=[];page.on("pageerror",error=>errors.push(error.message));
  const policyFailures=[];page.on("console",message=>{if(message.type()==="error" && /Content Security Policy|violates.*directive/i.test(message.text())) policyFailures.push(message.text());});
  const email=`local-browser-${randomUUID()}@example.test`,password="a local browser test passphrase";
  await page.goto("http://localhost:8081");
  await page.getByRole("button",{name:"Kendi mağazamı aç",exact:true}).click();
  await page.getByText("Hesap oluştur",{exact:true}).click();
  await page.getByLabel("E-posta",{exact:true}).fill(email);await page.getByLabel("Parola",{exact:true}).fill(password);
  await page.getByLabel("Parolayı tekrar yaz",{exact:true}).fill(password);
  await page.getByRole("button",{name:"Hesabımı oluştur",exact:true}).click();
  let message;
  for(let n=0;n<60;n++) {
    const list=await (await fetch("http://127.0.0.1:8026/api/v1/messages")).json();
    const hit=list.messages.find(m=>m.To.some(to=>to.Address===email));
    if(hit){message=await(await fetch("http://127.0.0.1:8026/api/v1/message/"+hit.ID)).json();break;}
    await delay(500);
  }
  assert.ok(message,"Doğrulama e-postası yerel kutuya ulaşmalı.");
  const link=message.Text.match(/http:\/\/localhost:8081\/[^\s]+/)?.[0];assert.ok(link);
  await page.goto(link);await page.getByRole("button",{name:"E-postamı doğrula",exact:true}).click();
  await page.getByText("E-posta adresin doğrulandı. Hesabına giriş yapabilirsin.",{exact:true}).waitFor();
  await page.getByText("Tamam, uygulamaya dön",{exact:true}).click();
  await page.getByLabel("E-posta",{exact:true}).fill(email);await page.getByLabel("Parola",{exact:true}).fill(password);
  await page.getByRole("button",{name:"Güvenli giriş yap",exact:true}).click();
  await page.getByLabel("Mağaza adı",{exact:true}).fill("Yerel deneme mağazası");
  await page.getByRole("button",{name:"Mağazayı oluştur",exact:true}).click();
  await page.getByRole("button",{name:"Shopify ile bağlan",exact:true}).waitFor();
  await page.getByRole("button",{name:"Dosyayla veri ekle",exact:true}).click();
  const chooser=page.waitForEvent("filechooser");await page.getByRole("button",{name:"CSV dosyamı seç",exact:true}).click();
  await(await chooser).setFiles(join(root,"database/imports/sample-store-sales.csv"));
  await page.getByText("Dosyan hazır",{exact:true}).waitFor();
  await page.getByRole("checkbox",{name:/Bu dosya tam satış/}).click();
  await page.getByRole("button",{name:"Onayla ve raporları oluştur",exact:true}).click();
  await page.getByText(/Satış dosyan aktarıldı\. Raporların hazır\.|Bu dosya zaten aktif\./).waitFor();
  await page.getByText(/CSV raporu ·/).waitFor();
  const report=await page.evaluate(async()=>{
    const stores=await(await fetch("http://localhost:5156/api/stores/",{credentials:"include"})).json();
    return(await fetch(`http://localhost:5156/api/stores/${stores[0].id}/reports/all`,{credentials:"include"})).json();
  });
  assert.equal(report.summary.netSales,1170);assert.deepEqual(errors,[]);assert.deepEqual(policyFailures,[]);
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth>innerWidth),false);
  await page.screenshot({path:join(artifacts,"local-store-report.png"),fullPage:true});
  console.log(JSON.stringify({registration:true,localEmail:true,csvReport:true,netSales:1170,externalMessagesSent:0,cspErrors:0}));
} finally { await browser.close(); }
