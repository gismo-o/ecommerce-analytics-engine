import test from "node:test";
import assert from "node:assert/strict";
import { chmodSync, lstatSync, mkdtempSync, mkdirSync, realpathSync, readFileSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { adminConnection, loadLocalMail, loadLocalSettings, loadLocalShopify, localEnvironment } from "../lib/local-settings.mjs";

function fixture(t) {
  const root = realpathSync(mkdtempSync(join(tmpdir(), "commerce-settings-")));
  t.after(() => rmSync(root, { recursive: true, force: true }));
  return { root, settings: join(root, "private") };
}

test("Yerel parolalar ve gizlilik anahtarı yalnızca ilk açılışta oluşturulur", t => {
  const { settings } = fixture(t);
  const first = loadLocalSettings(settings);
  assert.deepEqual(loadLocalSettings(settings), first);
  assert.deepEqual(loadLocalSettings(settings, { allowCreate: false }), first);
  for (const key of ["adminPassword", "runtimePassword", "privacyHashKey"]) assert.match(first[key], /^[a-f0-9]{64}$/);
  assert.equal(new Set([first.adminPassword, first.runtimePassword, first.privacyHashKey]).size, 3);
  assert.match(adminConnection(first), /^Host=127\.0\.0\.1;Port=55433;Database=ecommerce_analytics;Username=commerce_local_admin;Password=[a-f0-9]{64};Timeout=3$/);
});

test("Eksik sır dosyası mevcut veritabanı için kendiliğinden yenilenmez", t => {
  const { settings } = fixture(t);
  assert.throws(() => loadLocalSettings(settings, { allowCreate: false }), /yeni parola üretilmedi/);
  assert.throws(() => lstatSync(settings), { code: "ENOENT" });
});

test("Dosya ve dizin Unix üzerinde yalnızca kullanıcıya açılır", { skip: process.platform === "win32" }, t => {
  const { settings } = fixture(t);
  loadLocalSettings(settings);
  chmodSync(settings, 0o755); chmodSync(join(settings, "settings.json"), 0o644);
  loadLocalSettings(settings);
  assert.equal(lstatSync(settings).mode & 0o777, 0o700);
  assert.equal(lstatSync(join(settings, "settings.json")).mode & 0o777, 0o600);
});

test("Bozuk veya farklı biçimdeki ayarlar değiştirilmeden reddedilir", t => {
  const { settings } = fixture(t);
  const first = loadLocalSettings(settings);
  const path = join(settings, "settings.json");
  for (const value of ["not json", JSON.stringify({ ...first, version: 2 }), JSON.stringify({ ...first, extra: true }), JSON.stringify({ ...first, runtimePassword: "x';DROP DATABASE;--" }), "null", "[]"]) {
    writeFileSync(path, value);
    assert.throws(() => loadLocalSettings(settings), /güvenle okunamadı/);
    assert.equal(readFileSync(path, "utf8"), value);
  }
});

test("Sembolik dizin, üst dizin ve sır dosyası takip edilmez", { skip: process.platform === "win32" }, t => {
  const { root } = fixture(t); const target = join(root, "target"); mkdirSync(target);
  const direct = join(root, "linked"); symlinkSync(target, direct);
  assert.throws(() => loadLocalSettings(direct), /güvenle okunamadı/);
  assert.throws(() => loadLocalSettings(join(direct, "private")), /güvenle okunamadı/);
  const settings = join(root, "private"); mkdirSync(settings);
  const external = join(root, "external.json"); writeFileSync(external, "unchanged"); symlinkSync(external, join(settings, "settings.json"));
  assert.throws(() => loadLocalSettings(settings), /güvenle okunamadı/);
  assert.equal(readFileSync(external, "utf8"), "unchanged");
});

test("Dış veritabanı, posta ve Shopify ayarları yerel çalışmaya taşınmaz", t => {
  const { settings } = fixture(t); const values = loadLocalSettings(settings);
  const inherited = {
    PATH: "/original/path", HTTPS_PROXY: "http://proxy.invalid:8080",
    ConnectionStrings__AnalyticsDb: "remote-db", "connectionstrings:Other": "other-remote",
    AccountMail__ApiKey: "re_prod_secret_key", accountmail__from: "prod@paid.invalid", "accountmail:ApiBaseUrl": "https://paid-mail.invalid",
    Shopify__Enabled: "true", SHOPIFY__CLIENTSECRET: "production-secret", "shopify:WebhooksEnabled": "true",
    StoreAccounts__AllowedOrigins__9: "https://external.invalid", "storeaccounts:InviteCode": "production-invite",
    DOTNET_ENVIRONMENT: "Production", ASPNETCORE_ENVIRONMENT: "Production", aspnetcore_urls: "http://0.0.0.0:9000",
    Kestrel__Endpoints__Public__Url: "http://0.0.0.0:9001", ASPNETCORE_Kestrel__Endpoints__Public__Url: "http://0.0.0.0:9002",
    POSTGRES_PASSWORD: "admin-credential", PGPASSWORD: "other-credential", PGHOST: "external-db.invalid",
  };
  const env = localEnvironment(values, inherited);
  assert.equal(inherited.AccountMail__ApiKey, "re_prod_secret_key");
  assert.equal(env.PATH, inherited.PATH); assert.equal(env.HTTPS_PROXY, inherited.HTTPS_PROXY);
  assert.match(env.ConnectionStrings__AnalyticsDb, /^Host=127\.0\.0\.1;Port=55433;Database=ecommerce_analytics;Username=commerce_local_runtime;/);
  assert.ok(env.ConnectionStrings__AnalyticsDb.includes(values.runtimePassword));
  assert.ok(!Object.values(env).includes(values.adminPassword));
  assert.equal(env.AccountMail__Provider, "Resend");
  assert.equal(env.AccountMail__ApiBaseUrl, "https://api.resend.com");
  assert.equal(env.AccountMail__ApiKey, "");
  assert.equal(env.AccountMail__WorkerEnabled, "false");
  assert.equal(env.Shopify__Enabled, "false"); assert.equal(env.Shopify__WebhooksEnabled, "false"); assert.equal(env.Shopify__PrivacyEnabled, "false");
  assert.equal(env.Shopify__ClientSecret, ""); assert.equal(env.Shopify__PrivacyHashKey, values.privacyHashKey);
  assert.equal(env.ASPNETCORE_ENVIRONMENT, "Development"); assert.equal(env.DOTNET_ENVIRONMENT, "Development");
  assert.equal(env.ASPNETCORE_URLS, "http://127.0.0.1:5156");
  assert.equal(env.EXPO_NO_DOTENV, "1");
  assert.equal(env.EXPO_PUBLIC_STORE_API_URL, "http://localhost:5156"); assert.equal(env.EXPO_PUBLIC_ACCOUNT_WEB_URL, "http://localhost:8081");
  for (const name of ["connectionstrings:Other", "accountmail:ApiBaseUrl", "accountmail__from", "SHOPIFY__CLIENTSECRET", "StoreAccounts__AllowedOrigins__9", "storeaccounts:InviteCode", "POSTGRES_PASSWORD", "PGPASSWORD", "PGHOST", "aspnetcore_urls", "Kestrel__Endpoints__Public__Url", "ASPNETCORE_Kestrel__Endpoints__Public__Url"]) assert.equal(env[name], undefined);
});

test("Resend e-posta ayarları yalnızca özel mail.json dosyası hazırlandığında açılır", t => {
  const { settings } = fixture(t);
  assert.equal(loadLocalMail(settings), null);
  loadLocalSettings(settings);
  assert.equal(loadLocalMail(settings), null);
  const value = { apiKey: "re_test_1234567890", from: "Commerce Analytics <onboarding@resend.dev>" };
  writeFileSync(join(settings, "mail.json"), JSON.stringify(value));
  const env = loadLocalMail(settings);
  assert.deepEqual(env, {
    AccountMail__Provider: "Resend",
    AccountMail__ApiBaseUrl: "https://api.resend.com",
    AccountMail__ApiKey: value.apiKey,
    AccountMail__From: value.from,
    AccountMail__WorkerEnabled: "true",
  });
  if (process.platform !== "win32") assert.equal(lstatSync(join(settings, "mail.json")).mode & 0o777, 0o600);
});

test("Geçersiz mail.json dosyası değiştirilmeden reddedilir", t => {
  const { settings } = fixture(t); loadLocalSettings(settings);
  const path = join(settings, "mail.json");
  for (const value of [
    null, [], { apiKey: "short", from: "a@b.com" },
    { apiKey: "re_test_1234567890", from: "not-an-email" },
    { apiKey: "re_test_1234567890\n", from: "a@b.com" },
    { apiKey: "re_test_1234567890", from: "a@b.com", extra: true },
  ]) {
    const text = JSON.stringify(value); writeFileSync(path, text);
    assert.throws(() => loadLocalMail(settings), /güvenle okunamadı/);
    assert.equal(readFileSync(path, "utf8"), text);
  }
});


test("Shopify yalnızca özel ayar dosyası açıkça hazırlandığında açılır", t => {
  const { settings } = fixture(t);
  assert.equal(loadLocalShopify(settings), null);
  loadLocalSettings(settings);
  assert.equal(loadLocalShopify(settings), null);
  const value = { clientId: "b".repeat(32), clientSecret: "a".repeat(32), tunnelOrigin: "https://Blue-Shop.trycloudflare.com/" };
  writeFileSync(join(settings, "shopify.json"), JSON.stringify(value));
  const env = loadLocalShopify(settings);
  assert.deepEqual(env, {
    Shopify__Enabled: "true", Shopify__WebhooksEnabled: "true", Shopify__PrivacyEnabled: "true",
    Shopify__ClientId: value.clientId, Shopify__ClientSecret: value.clientSecret,
    Shopify__CallbackUrl: "https://blue-shop.trycloudflare.com/api/integrations/shopify/callback",
  });
  if (process.platform !== "win32") assert.equal(lstatSync(join(settings, "shopify.json")).mode & 0o777, 0o600);
});

test("Shopify dosyasında farklı sunucu, port, yol, sorgu veya geçersiz kimlik kabul edilmez", t => {
  const { settings } = fixture(t); loadLocalSettings(settings);
  const original = { clientId: "b".repeat(32), clientSecret: "a".repeat(32), tunnelOrigin: "https://blue-shop.trycloudflare.com" };
  const invalid = [
    ...["http://blue-shop.trycloudflare.com", "https://evil.test", "https://one.two.trycloudflare.com", "https://blue-shop.trycloudflare.com.evil.test", "https://blue-shop.trycloudflare.com:443", "https://blue-shop.trycloudflare.com:8443", "https://user:pass@blue-shop.trycloudflare.com", "https://blue-shop.trycloudflare.com/path", "https://blue-shop.trycloudflare.com?token=x", "https://blue-shop.trycloudflare.com#fragment", "https://-blue.trycloudflare.com", "https://blue-.trycloudflare.com", "https://" + "a".repeat(64) + ".trycloudflare.com"].map(tunnelOrigin => ({ ...original, tunnelOrigin })),
    { ...original, extra: true }, { ...original, clientId: "short" }, { ...original, clientId: "x".repeat(129) },
    { ...original, clientId: "-".repeat(32) }, { ...original, clientSecret: "short" }, { ...original, clientSecret: "x".repeat(513) },
    { ...original, clientSecret: "x".repeat(32) + "\n" }, { ...original, clientSecret: "x".repeat(32) + "\u0085" },
    null, [], { clientId: original.clientId, clientSecret: original.clientSecret },
  ];
  const path = join(settings, "shopify.json");
  for (const value of invalid) {
    const text = JSON.stringify(value); writeFileSync(path, text);
    assert.throws(() => loadLocalShopify(settings), /güvenle okunamadı/);
    assert.equal(readFileSync(path, "utf8"), text);
  }
  writeFileSync(path, "x".repeat(4097)); assert.throws(() => loadLocalShopify(settings), /güvenle okunamadı/);
});

test("Shopify dosyası sembolik bağlantı üzerinden okunmaz", { skip: process.platform === "win32" }, t => {
  const { root, settings } = fixture(t); loadLocalSettings(settings);
  const external = join(root, "external-shopify.json"); writeFileSync(external, JSON.stringify({ clientId: "b".repeat(32), clientSecret: "a".repeat(32), tunnelOrigin: "https://blue-shop.trycloudflare.com" }));
  symlinkSync(external, join(settings, "shopify.json"));
  assert.throws(() => loadLocalShopify(settings), /güvenle okunamadı/);
});
