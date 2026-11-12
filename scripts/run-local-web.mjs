import { resolve, dirname } from "node:path";
import { fileURLToPath } from "node:url";
import { createLocalWebServer } from "./lib/local-web.mjs";

if(process.argv.length>2) {
  console.error("Kullanım: node scripts/run-local-web.mjs");process.exitCode=1;
} else {
  const root=resolve(dirname(fileURLToPath(import.meta.url)),"..");
  try {
    const server=createLocalWebServer(resolve(root,"mobile/ECommerceAnalytics.Mobile/dist"));
    server.on("error",()=>{console.error("Web ekranı açılamadı. 8081 portunu kontrol et.");process.exitCode=1;});
    server.listen(8081,"127.0.0.1",()=>console.log("Mağazam: http://localhost:8081\nMevcut yerel API 5156 portunda kullanılacak. Bu komut veritabanı veya API başlatmaz."));
    const stop=()=>{server.close();server.closeAllConnections();};
    process.once("SIGINT",stop);process.once("SIGTERM",stop);
  } catch { console.error("Web çıktısı bulunamadı. Önce yerel web derlemesini hazırla.");process.exitCode=1; }
}
