import { createShopifyRelayServer } from "./lib/shopify-relay.mjs";

const args = process.argv.slice(2);
if (args.length === 1 && args[0] === "--help") {
  console.log("Kullanım: node scripts/run-shopify-relay.mjs\nYalnızca 127.0.0.1:5157 üzerinde Shopify bildirim geçidini başlatır. Yerel API 5156 portunda çalışmalı.");
} else if (args.length) {
  console.error("Parametre kabul edilmiyor. Yardım için --help kullan.");
  process.exitCode = 1;
} else {
  const server = createShopifyRelayServer();
  server.on("error", () => { console.error("Shopify geçidi başlatılamadı. 5157 portunu kontrol et."); process.exitCode = 1; });
  server.listen(5157, "127.0.0.1", () => {
    console.log("Shopify geçidi: http://127.0.0.1:5157");
    console.log("HTTPS tünelini yalnızca bu porta yönlendir. Hesap, mağaza ve posta kutusu yolları kapalıdır.");
  });
  const stop = () => { server.close(); server.closeAllConnections(); };
  process.once("SIGINT", stop); process.once("SIGTERM", stop);
}
