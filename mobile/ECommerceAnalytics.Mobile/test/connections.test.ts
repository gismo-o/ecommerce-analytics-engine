import test from "node:test";
import assert from "node:assert/strict";
import {
  shopifyAuthorizationUrl,
  shopifyDomain,
  storeConnectionReturn,
} from "../src/stores/connections/links";
const api = "https://api.example.test";
const shop = "demo.myshopify.com";
function auth(callback = api + "/api/integrations/shopify/callback") {
  const url = new URL(`https://${shop}/admin/oauth/authorize`);
  url.search = new URLSearchParams({
    client_id: "public-client-id",
    scope: "read_orders",
    state: "opaque-state",
    redirect_uri: callback,
  }).toString();
  return url.href;
}
test("Shopify yönlendirmesi yalnızca seçilen mağazaya ve bu API'nin callback adresine gider", () => {
  assert.equal(shopifyDomain("https://Demo.myshopify.com/"), shop);
  assert.equal(shopifyAuthorizationUrl(auth(), shop, api), auth());
  for (const value of [
    auth().replace(shop, "evil.test"),
    auth("https://evil.test/callback"),
    auth().replace("scope=read_orders", "scope=write_orders"),
    auth() + "&state=second",
    auth() + "#fragment",
  ])
    assert.throws(() => shopifyAuthorizationUrl(value, shop, api));
  for (const input of [
    "127.0.0.1",
    "http://demo.myshopify.com",
    "demo.myshopify.com:444",
    "demo.myshopify.com.evil.test",
  ])
    assert.throws(() => shopifyDomain(input));
});
test("OAuth dönüşü yalnızca güvenilir panelin kök adresinde bir mağaza kimliği taşır", () => {
  const id = "cf8d1440-87dc-47e4-a2e0-ecb2b3428b11";
  assert.equal(
    storeConnectionReturn(
      `https://app.example.test/#store-connection/${id}`,
      "https://app.example.test",
    ),
    id,
  );
  assert.equal(
    storeConnectionReturn(
      "https://app.example.test/",
      "https://app.example.test",
    ),
    null,
  );
  for (const link of [
    `https://evil.test/#store-connection/${id}`,
    `https://app.example.test/other#store-connection/${id}`,
    `https://app.example.test/#store-connection/${id}?token=secret`,
  ])
    assert.throws(() =>
      storeConnectionReturn(link, "https://app.example.test"),
    );
});
