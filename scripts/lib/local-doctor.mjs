import { execFile } from "node:child_process";
import { lstatSync, readdirSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, isAbsolute, join, parse, resolve } from "node:path";
import { promisify } from "node:util";
import { inspectLocalConfiguration } from "./local-settings.mjs";
import { localDockerEnvironment, localDockerHost } from "./local-docker.mjs";
import { localInvocation } from "./local-process.mjs";

const execute = promisify(execFile);
const COMMAND_ENVIRONMENT = /^(PATH|PATHEXT|SYSTEMROOT|WINDIR|COMSPEC|SYSTEMDRIVE|PROGRAMFILES(?:\(X86\))?|PROGRAMDATA|ALLUSERSPROFILE|HOME|USERPROFILE|HOMEDRIVE|HOMEPATH|LOCALAPPDATA|APPDATA|TEMP|TMP|TMPDIR|LANG|LC_ALL|DOTNET_ROOT(?:_X64|_X86|\(X86\))?|DOTNET_CLI_HOME|DOCKER_CONFIG|NPM_EXECPATH|NPM_CONFIG_CACHE)$/i;
const ENVIRONMENTS = [
  { id: "isolated", container: "commerce-local-free-postgres-1", project: "commerce-local-free", volume: "commerce-local-free_postgres_data" },
  { id: "existing", container: "ecommerce-analytics-engine-postgres-1", project: "ecommerce-analytics-engine", volume: "ecommerce-analytics-engine_postgres_data" },
];
const COUNTS = ["connections", "connected", "reconnectRequired", "savedCredentials", "connectedWithCredentials"];
const READ_ONLY = "PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=3000 -c lock_timeout=1000";
const CONNECTION_QUERY = `SELECT json_build_object(
  'connections',count(*),'connected',count(*) FILTER(WHERE status='connected'),
  'reconnectRequired',count(*) FILTER(WHERE status='reconnect_required'),
  'savedCredentials',count(protected_credentials),
  'connectedWithCredentials',count(*) FILTER(WHERE status='connected' AND protected_credentials IS NOT NULL)
) FROM commerce.store_connections WHERE provider='shopify'`;

export async function runDiagnosticCommand(executable, args, { cwd, environment } = {}) {
  try {
    const invocation = localInvocation(executable, args, { environment });
    const result = await execute(invocation.executable, invocation.args, {
      cwd, env: environment, shell: false, timeout: 8000, maxBuffer: 65536, windowsHide: true,
    });
    return { ok: true, output: result.stdout };
  } catch { return { ok: false, output: "" }; }
}

export function inspectKeyRing(directory) {
  if (!directory || !isAbsolute(directory)) return { state: "unreadable", count: 0 };
  try {
    const location = resolve(directory);
    for (let path = location; path !== parse(path).root; path = dirname(path))
      if (lstatSync(path).isSymbolicLink()) throw new Error();
    if (!lstatSync(location).isDirectory()) throw new Error();
    const keys = readdirSync(location, { withFileTypes: true }).filter(file => /^key-.+\.xml$/i.test(file.name));
    if (keys.some(file => !file.isFile())) throw new Error();
    return { state: "readable", count: keys.length };
  } catch (error) { return { state: error.code === "ENOENT" ? "missing" : "unreadable", count: 0 }; }
}

function credentials(environment) {
  const values = Object.entries(environment).map(([key, value]) => [key.replaceAll("__", ":").toLowerCase(), value]);
  return ["shopify:clientid", "shopify:clientsecret", "shopify:callbackurl"]
    .every(name => values.some(([key, value]) => key === name && typeof value === "string" && value.trim().length > 0));
}

async function inspectDatabase(definition, docker, volumes, containers) {
  const result = { id: definition.id, state: "missing", volume: volumes.includes(definition.volume), connections: null };
  if (!containers.includes(definition.container)) return result;
  // Docker çıktısına bile parola veya tam ortam dökümü alınmaz.
  const format = '{"running":{{json .State.Running}},"project":{{json (index .Config.Labels "com.docker.compose.project")}},"service":{{json (index .Config.Labels "com.docker.compose.service")}},"environment":[null{{range .Config.Env}}{{if or (eq (index (split . "=") 0) "POSTGRES_USER") (eq (index (split . "=") 0) "POSTGRES_DB")}},{{json .}}{{end}}{{end}}],"ports":{{json .HostConfig.PortBindings}}}';
  const inspection = await docker(["inspect", "--type=container", "--format", format, definition.container]);
  if (!inspection.ok) return { ...result, state: "unreadable" };
  try {
    const { running, project, service, environment: variables, ports } = JSON.parse(inspection.output);
    if (typeof running !== "boolean" || project !== definition.project || service !== "postgres" ||
      !Array.isArray(variables) || variables.length > 256) throw new Error();
    const bindings = ports?.["5432/tcp"];
    if (!Array.isArray(bindings) || bindings.length !== 1 || bindings[0].HostIp !== "127.0.0.1" ||
      !/^\d{1,5}$/.test(bindings[0].HostPort) || Number(bindings[0].HostPort) < 1 || Number(bindings[0].HostPort) > 65535) throw new Error();
    if (!running) return { ...result, state: "stopped" };
    const variable = name => {
      const matches = variables.filter(value => typeof value === "string" && value.startsWith(name + "="));
      if (matches.length !== 1) throw new Error();
      return matches[0].slice(name.length + 1);
    };
    const user = variable("POSTGRES_USER");
    if (variable("POSTGRES_DB") !== "ecommerce_analytics" || !/^[a-z_][a-z0-9_]{0,62}$/i.test(user)) throw new Error();
    const query = sql => docker(["exec", "--env", READ_ONLY, "--env", "PGCONNECT_TIMEOUT=3", definition.container,
      "psql", "-X", "-w", "-q", "-t", "-A", "-v", "ON_ERROR_STOP=1", "-U", user, "-d", "ecommerce_analytics", "-c", sql]);
    const schema = await query("SELECT to_regclass('commerce.store_connections') IS NOT NULL");
    if (!schema.ok) return { ...result, state: "unreadable" };
    if (schema.output.trim() === "f") return { ...result, state: "schema_missing" };
    if (schema.output.trim() !== "t") throw new Error();
    const response = await query(CONNECTION_QUERY);
    if (!response.ok) return { ...result, state: "unreadable" };
    const counts = JSON.parse(response.output);
    if (!counts || Object.keys(counts).length !== COUNTS.length || !COUNTS.every(key =>
      Object.hasOwn(counts, key) && Number.isSafeInteger(counts[key]) && counts[key] >= 0 && counts[key] <= counts.connections)) throw new Error();
    return { ...result, state: "readable", connections: Object.fromEntries(COUNTS.map(key => [key, counts[key]])) };
  } catch { return { ...result, state: "unreadable" }; }
}

function recommend(report) {
  const current = report.databases.find(db => db.id === "isolated");
  const old = report.databases.find(db => db.id === "existing");
  if (!report.tools.node || !report.tools.dotnet || !report.tools.npm) return "prepare_tools";
  if (!report.tools.docker) return "start_docker";
  if (old?.connections?.connections > 0 && current?.connections?.connections > 0) return "choose_existing_data";
  if (old?.connections?.savedCredentials > 0)
    return report.keyRings.existing.count > 0 ? "recover_existing" : "restore_existing_keys";
  if (old?.connections?.connections > 0) return "reconnect_existing";
  if (old && (old.volume || old.state !== "missing") && old.state !== "readable") return "inspect_existing_database";
  if (current?.connections?.savedCredentials > 0) {
    if (!report.keyRings.isolated.count) return "restore_isolated_keys";
    return report.configuration.shopify === "valid" ? "verify_isolated_connection" : "restore_shopify_configuration";
  }
  if (current?.volume && report.configuration.settings !== "valid") return "restore_local_settings";
  if (current && current.state !== "missing" && current.state !== "readable" && current.state !== "schema_missing") return "inspect_isolated_database";
  if (report.configuration.settings === "unreadable" || report.configuration.shopify === "unreadable") return "inspect_configuration";
  return report.configuration.shopify === "valid" ? "connect_shopify" : "configure_shopify";
}

export async function diagnoseLocalEnvironment({ root, environment = process.env, platform = process.platform,
  home = homedir(), run = runDiagnosticCommand, dockerHost = () => localDockerHost({ platform, environment, home }) } = {}) {
  const state = join(root, ".store-keys", "local-development");
  const existingKeyPath = platform === "win32"
    ? environment.LOCALAPPDATA && join(environment.LOCALAPPDATA, "ASP.NET", "DataProtection-Keys")
    : join(home, ".aspnet", "DataProtection-Keys");
  const report = {
    version: 1,
    tools: { node: Number(process.versions.node.split(".")[0]) >= 24, dotnet: false, npm: false, docker: false },
    configuration: inspectLocalConfiguration(state),
    terminalApplicationSettingsPresent: credentials(environment),
    keyRings: { isolated: inspectKeyRing(join(state, "keyring")), existing: inspectKeyRing(existingKeyPath) },
    databases: [],
    nextAction: "start_docker",
  };
  const localEnv = Object.fromEntries(Object.entries(localDockerEnvironment(environment)).filter(([key]) => COMMAND_ENVIRONMENT.test(key)));
  Object.assign(localEnv, { DOTNET_CLI_TELEMETRY_OPTOUT: "1", DOTNET_NOLOGO: "1", DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE: "true", NPM_CONFIG_UPDATE_NOTIFIER: "false" });
  const invoke = async (executable, args) => {
    try { return await run(executable, args, { cwd: root, environment: localEnv }); }
    catch { return { ok: false, output: "" }; }
  };
  const probes = await Promise.allSettled([invoke("dotnet", ["--version"]), invoke("npm", ["--version"])]);
  report.tools.dotnet = probes[0].status === "fulfilled" && probes[0].value.ok && /^10\.\d+\.\d+\s*$/.test(probes[0].value.output);
  report.tools.npm = probes[1].status === "fulfilled" && probes[1].value.ok && /^\d+\.\d+\.\d+\s*$/.test(probes[1].value.output);
  try {
    const host = dockerHost();
    // Enjekte edilen veya bozuk bir uç nokta da uzak Docker bağlantısı açamaz.
    if (!/^unix:\/\/\//.test(host) && host !== "npipe:////./pipe/docker_engine") throw new Error();
    const docker = args => invoke("docker", ["--host=" + host, ...args]);
    report.tools.docker = (await docker(["info", "--format", "{{.ServerVersion}}"])).ok;
    if (report.tools.docker) {
      const volumes = await docker(["volume", "ls", "--format", "{{.Name}}"]);
      const containers = await docker(["ps", "--all", "--format", "{{.Names}}"]);
      if (!volumes.ok || !containers.ok) throw new Error();
      const names = volumes.output.trim().split(/\r?\n/);
      const containerNames = containers.output.trim().split(/\r?\n/);
      for (const definition of ENVIRONMENTS) report.databases.push(await inspectDatabase(definition, docker, names, containerNames));
    }
  } catch { report.tools.docker = false; }
  report.nextAction = recommend(report);
  return report;
}

const STATE_LABELS = { missing: "bulunamadı", stopped: "duruyor", readable: "okunabildi", unreadable: "okunamadı", schema_missing: "bağlantı tablosu henüz yok", valid: "biçimi doğrulandı" };
const NEXT_ACTIONS = {
  prepare_tools: "Kontrol gerekli görünen Node.js/.NET/npm araçlarını kur veya PATH ayarını düzelt. Tanılama paket kurmaz.",
  start_docker: "Yerel Docker erişimini kontrol et. Bu tanılama Docker'ı veya konteynerleri başlatmaz.",
  recover_existing: "Önce eski ortamdaki hesabına dön: docs/operations/existing-shopify-recovery.md. Yeni hesap açma veya anahtar taşıma.",
  reconnect_existing: "Eski ortamda Shopify kaydı var ancak erişim bilgisi kalmamış. Mevcut hesabına dönüp yeniden izin ver; yeni ortamda hesap açarak raporlarını ayırma.",
  restore_existing_keys: "Eski veritabanında erişim kaydı var; eski Data Protection anahtarlarını yedeğinden geri getir. Yeni anahtar üretme.",
  choose_existing_data: "İki ortamda da erişim kaydı var. Kullanacağın mevcut hesabı ve ortamı belirle; kayıtlar otomatik birleştirilmedi.",
  inspect_existing_database: "Eski ortamın verisi henüz okunamadı; boş olduğu varsayılmadı. Önce mevcut bağlantıya dönüş rehberinden eski PostgreSQL'i kontrol et.",
  inspect_isolated_database: "Ayrılmış PostgreSQL henüz okunamadı; boş olduğu varsayılmadı. Mevcut ayarları ve volume'u koruyarak yerel ortamı kontrol et.",
  restore_isolated_keys: "Ayrılmış ortamda erişim kaydı var; aynı ortamın keyring yedeğini geri getir. Yeni anahtar üretme.",
  restore_shopify_configuration: "Kayıtlı bağlantıyı koru; aynı Shopify uygulamasının özel ayar dosyasını geri getir. Eski Client ID/Secret yerine yeni uygulama kullanma.",
  restore_local_settings: "Mevcut PostgreSQL volume'u için özel ayar dosyası eksik veya okunamıyor. settings.json yedeğini geri getir; parola/gizlilik anahtarı üretme.",
  inspect_configuration: "Özel ayar dosyasının biçimini, bağlantı olmadığını ve erişim izinlerini kendi bilgisayarında kontrol et. Dosya içeriğini paylaşma.",
  verify_isolated_connection: "Kayıt ve yerel kurulum bulundu. Mevcut hesabınla giriş yapıp bağlantıyı kontrol et; sağlayıcı erişimi bu komutla doğrulanmadı.",
  connect_shopify: "Yeni deneme ortamı için uygulamayı açıp Shopify'ı bağla. Callback ve webhook adresleri mevcut tünelle eşleşmeli.",
  configure_shopify: "Yeni deneme için özel Shopify dosyasını hazırla: docs/operations/local-development.md. PowerShell değişkenleri ücretsiz başlatıcıya aktarılmaz.",
};

export function formatLocalDiagnosis(report) {
  const lines = ["Yerel Shopify tanılaması", "Veritabanı, ayar ve anahtar değişikliği yapılmadı; konteyner başlatılmadı."];
  for (const [name, ready] of Object.entries(report.tools)) lines.push(`${name}: ${ready ? "hazır" : "kontrol gerekli"}`);
  lines.push(`Özel ortam ayarları: ${STATE_LABELS[report.configuration.settings]}`,
    `Özel Shopify dosyası: ${STATE_LABELS[report.configuration.shopify]}`,
    `Bu terminalde Shopify uygulama ayarları: ${report.terminalApplicationSettingsPresent ? "var" : "yok"}`,
    "Ücretsiz başlatıcı terminaldeki Shopify ayarlarını devralmaz.");
  for (const [id, keyRing] of Object.entries(report.keyRings))
    lines.push(`${id === "existing" ? "Eski" : "Ayrılmış"} anahtar klasörü: ${STATE_LABELS[keyRing.state]} · ${keyRing.count} anahtar dosyası`);
  for (const db of report.databases) {
    const name = db.id === "existing" ? "Eski veritabanı" : "Ayrılmış veritabanı";
    lines.push(`${name}: ${STATE_LABELS[db.state]} · kalıcı volume ${db.volume ? "var" : "bulunamadı"}`);
    if (db.connections) lines.push(`  Shopify: ${db.connections.connections} kayıt · ${db.connections.connected} bağlı durum · ${db.connections.savedCredentials} kayıtlı erişim bilgisi`);
  }
  lines.push("Yalnızca projenin standart iki yerel ortamı kontrol edildi; farklı proje adı veya anahtar konumu ayrıca incelenmeli.",
    "Kayıt bulunması veya anahtar sayısı, şifrenin çözülebildiğini ya da Shopify erişiminin geçerli olduğunu kanıtlamaz.",
    "Sonraki adım: " + NEXT_ACTIONS[report.nextAction]);
  return lines.join("\n");
}
