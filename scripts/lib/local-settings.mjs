import { randomBytes } from "node:crypto";
import { execFileSync } from "node:child_process";
import { constants, closeSync, existsSync, fchmodSync, fstatSync, lstatSync, mkdirSync, openSync, readFileSync, writeFileSync, chmodSync } from "node:fs";
import { dirname, join, parse, resolve } from "node:path";

const properties = ["version", "adminPassword", "runtimePassword", "privacyHashKey"];
const secretNames = properties.slice(1);
const genericError = () => new Error("Yerel ayarlar güvenle okunamadı. Ayar dosyasını ve erişim izinlerini kontrol et; dosya değiştirilmedi.");

let windowsSid;
function restrictWindowsAccess(path, directory) {
  if (process.platform !== "win32") return;
  const systemDirectory = join(process.env.SystemRoot ?? "C:\\Windows", "System32");
  const run = (name, args) => execFileSync(join(systemDirectory, name), args, {
    encoding: "utf8", windowsHide: true, timeout: 10_000, maxBuffer: 16_384,
    stdio: ["ignore", "pipe", "pipe"],
  });
  try {
    if (!windowsSid) {
      const output = run("whoami.exe", ["/user", "/fo", "csv", "/nh"]);
      windowsSid = output.match(/"(S-1(?:-\d+){2,15})"\s*$/)?.[1];
      if (!windowsSid) throw genericError();
    }
    const access = directory ? "(OI)(CI)F" : "F";
    // Kalıtılmış ve önceden açıkça verilmiş izinler yalnızca kullanıcı/SYSTEM erişimine çevrilir.
    // /T kullanılmaz; sembolik bağlantılar çağıran tarafından önceden reddedilir.
    run("icacls.exe", [path, "/setowner", "*" + windowsSid]);
    run("icacls.exe", [path, "/reset"]);
    run("icacls.exe", [path, "/inheritance:r", "/grant:r", `*${windowsSid}:${access}`, `*S-1-5-18:${access}`]);
  } catch { throw genericError(); }
}

function owned(stat) {
  if (typeof process.getuid === "function" && stat.uid !== process.getuid()) throw genericError();
}
function safeParents(directory) {
  const paths = [];
  for (let current = directory; current !== parse(current).root; current = dirname(current)) paths.push(current);
  for (const current of paths.reverse()) {
    try { if (lstatSync(current).isSymbolicLink()) throw genericError(); }
    catch (error) { if (error.code !== "ENOENT") throw error; }
  }
}
function validate(settings) {
  if (settings === null || typeof settings !== "object" || Array.isArray(settings) || settings.version !== 1 ||
      Object.keys(settings).length !== properties.length || !properties.every(key => Object.hasOwn(settings, key)) ||
      !secretNames.every(key => typeof settings[key] === "string" && /^[a-f0-9]{64}$/.test(settings[key]))) throw genericError();
  return settings;
}
function readPrivateJson(path, validator = validate, { harden = true } = {}) {
  const before = lstatSync(path);
  if (before.isSymbolicLink() || !before.isFile()) throw genericError();
  owned(before);
  if (harden) restrictWindowsAccess(path, false);
  const descriptor = openSync(path, constants.O_RDONLY | (constants.O_NOFOLLOW ?? 0));
  try {
    const stat = fstatSync(descriptor);
    if (!stat.isFile() || stat.size > 4096 || stat.dev !== before.dev || stat.ino !== before.ino) throw genericError();
    owned(stat);
    if (process.platform !== "win32") {
      if (harden) fchmodSync(descriptor, 0o600);
      else if ((stat.mode & 0o077) !== 0 || stat.nlink !== 1) throw genericError();
    }
    try { return validator(JSON.parse(readFileSync(descriptor, "utf8"))); }
    catch { throw genericError(); }
  } finally { closeSync(descriptor); }
}

export function loadLocalSettings(directory, { allowCreate = true } = {}) {
  const location = resolve(directory);
  const path = join(location, "settings.json");
  safeParents(location);
  if (!allowCreate && !existsSync(path)) throw new Error("Yerel ayarlar bulunamadı. Mevcut veritabanını korumak için yeni parola üretilmedi; eski ayar dosyasını geri yükle.");
  mkdirSync(location, { recursive: true, mode: 0o700 });
  const directoryStat = lstatSync(location);
  if (directoryStat.isSymbolicLink() || !directoryStat.isDirectory()) throw genericError();
  owned(directoryStat);
  if (process.platform !== "win32") chmodSync(location, 0o700);
  else restrictWindowsAccess(location, true);
  try { return readPrivateJson(path); }
  catch (error) { if (error.code !== "ENOENT") throw error; }
  if (!allowCreate) throw genericError();
  const settings = { version: 1, ...Object.fromEntries(secretNames.map(key => [key, randomBytes(32).toString("hex")])) };
  let descriptor;
  try { descriptor = openSync(path, constants.O_WRONLY | constants.O_CREAT | constants.O_EXCL | (constants.O_NOFOLLOW ?? 0), 0o600); }
  catch (error) { if (error.code === "EEXIST") return readPrivateJson(path); throw genericError(); }
  try { restrictWindowsAccess(path, false); writeFileSync(descriptor, JSON.stringify(settings, null, 2) + "\n", "utf8"); }
  finally { closeSync(descriptor); }
  return settings;
}

function validateShopify(settings) {
  const keys = ["clientId", "clientSecret", "tunnelOrigin"];
  if (settings === null || typeof settings !== "object" || Array.isArray(settings) ||
      Object.keys(settings).length !== keys.length || !keys.every(key => Object.hasOwn(settings, key)) ||
      typeof settings.clientId !== "string" || !/^[a-z0-9]{16,128}$/i.test(settings.clientId) ||
      typeof settings.clientSecret !== "string" || settings.clientSecret.length < 32 || settings.clientSecret.length > 512 || /[\u0000-\u001f\u007f-\u009f]/.test(settings.clientSecret) ||
      typeof settings.tunnelOrigin !== "string" || !/^https:\/\/[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.trycloudflare\.com\/?$/i.test(settings.tunnelOrigin)) throw genericError();
  const origin = new URL(settings.tunnelOrigin).origin;
  return {
    Shopify__Enabled: "true",
    Shopify__WebhooksEnabled: "true",
    Shopify__PrivacyEnabled: "true",
    Shopify__ClientId: settings.clientId,
    Shopify__ClientSecret: settings.clientSecret,
    Shopify__CallbackUrl: origin + "/api/integrations/shopify/callback",
  };
}

function validateMail(settings) {
  const keys = ["apiKey", "from"];
  if (settings === null || typeof settings !== "object" || Array.isArray(settings) ||
      Object.keys(settings).length !== keys.length || !keys.every(key => Object.hasOwn(settings, key)) ||
      typeof settings.apiKey !== "string" || settings.apiKey.length < 10 || settings.apiKey.length > 512 || /[\u0000-\u001f\u007f-\u009f]/.test(settings.apiKey) ||
      typeof settings.from !== "string" || settings.from.length < 3 || settings.from.length > 254 || !settings.from.includes("@") || /[\u0000-\u001f\u007f-\u009f]/.test(settings.from)) throw genericError();
  return {
    AccountMail__Provider: "Resend",
    AccountMail__ApiBaseUrl: "https://api.resend.com",
    AccountMail__ApiKey: settings.apiKey,
    AccountMail__From: settings.from,
    AccountMail__WorkerEnabled: "true",
  };
}

export function loadLocalMail(directory) {
  const location = resolve(directory);
  safeParents(location);
  let stat;
  try { stat = lstatSync(location); }
  catch (error) { if (error.code === "ENOENT") return null; throw genericError(); }
  if (stat.isSymbolicLink() || !stat.isDirectory()) throw genericError();
  owned(stat);
  if (process.platform !== "win32") chmodSync(location, 0o700);
  else restrictWindowsAccess(location, true);
  try { return readPrivateJson(join(location, "mail.json"), validateMail); }
  catch (error) { if (error.code === "ENOENT") return null; throw error; }
}

export function loadLocalShopify(directory) {
  const location = resolve(directory);
  safeParents(location);
  let stat;
  try { stat = lstatSync(location); }
  catch (error) { if (error.code === "ENOENT") return null; throw genericError(); }
  if (stat.isSymbolicLink() || !stat.isDirectory()) throw genericError();
  owned(stat);
  if (process.platform !== "win32") chmodSync(location, 0o700);
  else restrictWindowsAccess(location, true);
  try { return readPrivateJson(join(location, "shopify.json"), validateShopify); }
  catch (error) { if (error.code === "ENOENT") return null; throw error; }
}

export function inspectLocalConfiguration(directory) {
  const location = resolve(directory);
  const inspect = (name, validator) => {
    try {
      safeParents(location);
      const stat = lstatSync(location);
      if (stat.isSymbolicLink() || !stat.isDirectory()) throw genericError();
      owned(stat);
      if (process.platform !== "win32" && (stat.mode & 0o077) !== 0) throw genericError();
      readPrivateJson(join(location, name), validator, { harden: false });
      return "valid";
    } catch (error) { return error.code === "ENOENT" ? "missing" : "unreadable"; }
  };
  // Tanılama sırları, dosya içeriğini ve ham hata metnini dışarı döndürmez; ACL değiştirmez.
  return { settings: inspect("settings.json", validate), shopify: inspect("shopify.json", validateShopify) };
}

export function adminConnection(settings) {
  validate(settings);
  return `Host=127.0.0.1;Port=55433;Database=ecommerce_analytics;Username=commerce_local_admin;Password=${settings.adminPassword};Timeout=3`;
}

export function localEnvironment(settings, inherited = process.env) {
  validate(settings);
  const environment = { ...inherited };
  // Önceden tanımlanmış üretim bağlantıları ve posta hesapları yerel sürece taşınmaz.
  for (const name of Object.keys(environment)) {
    const normalized = name.replaceAll("__", ":").toLowerCase();
    if (/^(connectionstrings|accountmail|shopify|storeaccounts|storeimportjobs|revenuesummary|kestrel):/.test(normalized) ||
        /^(postgres_|pgpassword$|pghost$|pgport$|pguser$|pgdatabase$|pgservice|pgoptions$)/i.test(name) ||
        /^(aspnetcore_|dotnet_environment$|allowedhosts$)/i.test(name)) delete environment[name];
  }
  return Object.assign(environment, {
    ASPNETCORE_ENVIRONMENT: "Development",
    DOTNET_ENVIRONMENT: "Development",
    ASPNETCORE_URLS: "http://127.0.0.1:5156",
    ASPNETCORE_PREVENTHOSTINGSTARTUP: "true",
    AllowedHosts: "localhost;127.0.0.1",
    ConnectionStrings__AnalyticsDb: `Host=127.0.0.1;Port=55433;Database=ecommerce_analytics;Username=commerce_local_runtime;Password=${settings.runtimePassword};Timeout=3`,
    StoreAccounts__Enabled: "true",
    StoreAccounts__AllowedOrigins__0: "http://localhost:8081",
    StoreAccounts__AllowedOrigins__1: "http://127.0.0.1:8081",
    StoreImportJobs__WorkerEnabled: "true",
    RevenueSummary__RefreshEnabled: "false",
    AccountMail__Provider: "Resend",
    AccountMail__ApiBaseUrl: "https://api.resend.com",
    AccountMail__ApiKey: "",
    AccountMail__From: "commerce@example.test",
    AccountMail__LinkBaseUrl: "http://localhost:8081",
    AccountMail__WorkerEnabled: "false",
    Shopify__Enabled: "false",
    Shopify__WebhooksEnabled: "false",
    Shopify__PrivacyEnabled: "false",
    Shopify__MaintenanceEnabled: "true",
    Shopify__PrivacyWorkerEnabled: "true",
    Shopify__PrivacyHashKey: settings.privacyHashKey,
    Shopify__ClientId: "",
    Shopify__ClientSecret: "",
    Shopify__CallbackUrl: "",
    EXPO_PUBLIC_STORE_API_URL: "http://localhost:5156",
    EXPO_PUBLIC_ACCOUNT_WEB_URL: "http://localhost:8081",
    EXPO_NO_TELEMETRY: "1",
    EXPO_NO_DOTENV: "1",
    EXPO_OFFLINE: "1",
  });
}
