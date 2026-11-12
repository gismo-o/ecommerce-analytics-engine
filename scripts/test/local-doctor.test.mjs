import test from "node:test";
import assert from "node:assert/strict";
import { chmodSync, lstatSync, mkdtempSync, mkdirSync, readFileSync, realpathSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { diagnoseLocalEnvironment, formatLocalDiagnosis, inspectKeyRing, runDiagnosticCommand } from "../lib/local-doctor.mjs";
import { inspectLocalConfiguration, loadLocalSettings } from "../lib/local-settings.mjs";
import { localDockerEnvironment, localDockerHost } from "../lib/local-docker.mjs";

const currentName = "commerce-local-free-postgres-1", oldName = "ecommerce-analytics-engine-postgres-1";
const empty = () => ({ connections: 0, connected: 0, reconnectRequired: 0, savedCredentials: 0, connectedWithCredentials: 0 });
const stored = () => ({ connections: 2, connected: 1, reconnectRequired: 0, savedCredentials: 1, connectedWithCredentials: 1 });
function fixture(t) {
  const root = realpathSync(mkdtempSync(join(tmpdir(), "commerce-doctor-")));
  t.after(() => rmSync(root, { force: true, recursive: true }));
  return { root, directory: join(root, ".store-keys", "local-development"), keyDirectory: join(root, ".aspnet", "DataProtection-Keys") };
}
function keys(path) { mkdirSync(path, { recursive: true, mode: 0o700 }); writeFileSync(join(path, "key-example.xml"), "private-key-material"); }
function shopify(path) {
  mkdirSync(path, { recursive: true, mode: 0o700 });
  writeFileSync(join(path, "shopify.json"), JSON.stringify({ clientId: "a".repeat(32), clientSecret: "secret-value-".repeat(4), tunnelOrigin: "https://private-tunnel.trycloudflare.com" }), { mode: 0o600 });
}
function fake({ old = stored(), current = empty(), oldState = "running", currentState = "running", invalidOld = false, dbFailure = false } = {}) {
  const calls = [];
  const run = async (executable, args, options) => {
    calls.push({ executable, args, options });
    if (executable === "dotnet") return { ok: true, output: "10.0.402\n" };
    if (executable === "npm") return { ok: true, output: "11.0.0\n" };
    assert.equal(executable, "docker"); assert.equal(args[0], "--host=unix:///var/run/docker.sock");
    const cmd = args[1];
    if (cmd === "info") return { ok: true, output: "29.0.0\n" };
    if (cmd === "volume") return { ok: true, output: "commerce-local-free_postgres_data\necommerce-analytics-engine_postgres_data\n" };
    if (cmd === "ps") return { ok: true, output: `${currentName}\n${oldName}\nother-private-container\n` };
    if (cmd === "inspect") {
      const existing = args.at(-1) === oldName;
      assert.ok([currentName, oldName].includes(args.at(-1)));
      assert.ok(!args[4].includes("POSTGRES_PASSWORD"));
      return { ok: true, output: JSON.stringify({ running: (existing ? oldState : currentState) === "running",
        project: invalidOld && existing ? "other-project" : existing ? "ecommerce-analytics-engine" : "commerce-local-free", service: "postgres",
        environment: [null, "POSTGRES_USER=postgres", "POSTGRES_DB=ecommerce_analytics"], ports: { "5432/tcp": [{ HostIp: "127.0.0.1", HostPort: existing ? "5432" : "55433" }] } }) };
    }
    assert.equal(cmd, "exec"); assert.ok(args.includes(currentName) || args.includes(oldName));
    assert.ok(args.includes("PGOPTIONS=-c default_transaction_read_only=on -c statement_timeout=3000 -c lock_timeout=1000"));
    assert.ok(args.includes("PGCONNECT_TIMEOUT=3")); assert.ok(args.includes("-X")); assert.ok(args.includes("-w"));
    assert.ok(!args.some(value => /^--password/.test(value)));
    if (dbFailure && args.includes(oldName)) throw new Error("database-password-do-not-print");
    if (args.at(-1).startsWith("SELECT to_regclass")) return { ok: true, output: "t\n" };
    assert.match(args.at(-1), /^SELECT json_build_object/);
    assert.doesNotMatch(args.at(-1), /SELECT\s+(?:\*|protected_credentials)\s+FROM/i);
    return { ok: true, output: JSON.stringify(args.includes(oldName) ? old : current) };
  };
  return { calls, run };
}
const diagnose = (root, run, environment = {}) => diagnoseLocalEnvironment({ root, home: root, environment, run, dockerHost: () => "unix:///var/run/docker.sock" });

test("Eski erişim kaydı ve anahtarlar varsa ayrı ortamda yeni hesap açtırılmaz", async t => {
  const { root, directory, keyDirectory } = fixture(t); loadLocalSettings(directory); keys(keyDirectory);
  const { calls, run } = fake();
  const report = await diagnose(root, run, { PATH: "/local/path", Shopify__ClientId: "terminal-client", Shopify__ClientSecret: "terminal-secret", Shopify__CallbackUrl: "callback-secret", DOCKER_HOST: "tcp://remote:2376", DOCKER_TLS_VERIFY: "1", ConnectionStrings__AnalyticsDb: "remote-password", NODE_OPTIONS: "private-hook", AWS_SECRET_ACCESS_KEY: "aws-secret" });
  assert.equal(report.nextAction, "recover_existing"); assert.equal(report.terminalApplicationSettingsPresent, true);
  assert.equal(report.keyRings.existing.count, 1); assert.equal(report.databases[1].connections.connectedWithCredentials, 1);
  const text = formatLocalDiagnosis(report) + JSON.stringify(report);
  for (const secret of ["terminal-client", "terminal-secret", "callback-secret", "remote-password", "private-key-material", "aws-secret"])
    assert.ok(!text.includes(secret));
  for (const call of calls) {
    for (const name of ["Shopify__ClientSecret", "ConnectionStrings__AnalyticsDb", "DOCKER_HOST", "DOCKER_TLS_VERIFY", "NODE_OPTIONS", "AWS_SECRET_ACCESS_KEY"]) assert.ok(!Object.hasOwn(call.options.environment, name));
    assert.equal(call.options.environment.PATH, "/local/path");
    if (call.executable !== "docker") assert.deepEqual(call.args, ["--version"]);
    if (call.executable === "docker") assert.ok(["info", "volume", "ps", "inspect", "exec"].includes(call.args[1]));
  }
});

test("Anahtar yoksa eski şifreli bağlantı kaydı yenisiyle değiştirilmez", async t => {
  const { root } = fixture(t); const { run } = fake();
  assert.equal((await diagnose(root, run)).nextAction, "restore_existing_keys");
});

test("Duran ve okunamayan veritabanları boş kabul edilmez", async t => {
  const { root } = fixture(t);
  for (const setup of [{ oldState: "stopped" }, { invalidOld: true }, { dbFailure: true }]) {
    const { run, calls } = fake(setup); const report = await diagnose(root, run);
    assert.equal(report.nextAction, "inspect_existing_database"); assert.equal(report.databases[1].connections, null);
    assert.ok(!JSON.stringify(report).includes("database-password-do-not-print"));
    if (!setup.dbFailure) assert.equal(calls.filter(c => c.args[1] === "exec" && c.args.includes(oldName)).length, 0);
  }
});

test("Yanlış Compose kimliği veya herkese açık portta psql çalıştırılmaz", async t => {
  const { root } = fixture(t); const base = fake();
  const run = async (...args) => {
    const result = await base.run(...args);
    if (args[1][1] === "inspect" && args[1].at(-1) === oldName) {
      const row = JSON.parse(result.output); row.ports["5432/tcp"][0].HostIp = "0.0.0.0";
      return { ok: true, output: JSON.stringify(row) };
    }
    return result;
  };
  const report = await diagnose(root, run);
  assert.equal(report.databases[1].state, "unreadable");
  assert.equal(base.calls.filter(c => c.args[1] === "exec" && c.args.includes(oldName)).length, 0);
});

test("İki ortamda da kayıt varsa seçim yapmadan kayıtlar birleştirilmez", async t => {
  const { root } = fixture(t); const { run } = fake({ current: stored() });
  assert.equal((await diagnose(root, run)).nextAction, "choose_existing_data");
});

test("Ayrılmış ortamda bağlantı, anahtar ve özel uygulama ayarı birlikte aranır", async t => {
  const { root, directory } = fixture(t); loadLocalSettings(directory);
  const { run } = fake({ old: empty(), current: stored() });
  assert.equal((await diagnose(root, run)).nextAction, "restore_isolated_keys");
  keys(join(directory, "keyring"));
  assert.equal((await diagnose(root, run)).nextAction, "restore_shopify_configuration");
  shopify(directory);
  const report = await diagnose(root, run); assert.equal(report.nextAction, "verify_isolated_connection");
  assert.match(formatLocalDiagnosis(report), /sağlayıcı erişimi bu komutla doğrulanmadı/);
  assert.ok(!JSON.stringify(report).includes("secret-value")); assert.ok(!JSON.stringify(report).includes("private-tunnel"));
});

test("Mevcut volume için kayıp ayar dosyasının yerine sır oluşturulmaz", async t => {
  const { root, directory } = fixture(t); const { run } = fake({ old: empty() });
  assert.equal((await diagnose(root, run)).nextAction, "restore_local_settings");
  assert.throws(() => lstatSync(directory), { code: "ENOENT" });
});

test("Docker erişimi olmasa da özel dosya durumu raporlanır ve ham hata sızmaz", async t => {
  const { root } = fixture(t);
  const report = await diagnoseLocalEnvironment({ root, home: root, run: async () => { throw new Error("raw-client-secret"); }, dockerHost: () => { throw new Error("raw-host-secret"); } });
  assert.equal(report.nextAction, "prepare_tools"); assert.equal(report.tools.dotnet, false);
  assert.equal(report.configuration.shopify, "missing");
  assert.ok(!formatLocalDiagnosis(report).includes("raw-"));
});

test("Bozuk sayaç yanıtı ve inspect hatası gizli alanları rapora taşımaz", async t => {
  const { root } = fixture(t);
  for (const old of [{ ...stored(), secret: "sensitive-response" }, { ...stored(), connected: "sensitive-response" }, { ...stored(), connected: -1 }]) {
    const { run } = fake({ old }); const report = await diagnose(root, run);
    assert.equal(report.databases[1].state, "unreadable"); assert.ok(!JSON.stringify(report).includes("sensitive-response"));
  }
});

test("Tanılama özel dosya içeriğini ve izinlerini değiştirmez", async t => {
  const { root, directory } = fixture(t); loadLocalSettings(directory); shopify(directory);
  const files = ["settings.json", "shopify.json"].map(name => join(directory, name));
  const before = files.map(path => ({ content: readFileSync(path, "utf8"), mode: lstatSync(path).mode, time: lstatSync(path).mtimeMs }));
  const { run } = fake({ old: empty() }); await diagnose(root, run);
  assert.deepEqual(files.map(path => ({ content: readFileSync(path, "utf8"), mode: lstatSync(path).mode, time: lstatSync(path).mtimeMs })), before);
});

test("Geniş Unix izinleri tanılamada düzeltilmeden raporlanır", { skip: process.platform === "win32" }, t => {
  const { directory } = fixture(t); loadLocalSettings(directory);
  const path = join(directory, "settings.json"); chmodSync(path, 0o644);
  assert.equal(inspectLocalConfiguration(directory).settings, "unreadable"); assert.equal(lstatSync(path).mode & 0o777, 0o644);
});

test("Sembolik özel dosya ve anahtar dizini takip edilmez", { skip: process.platform === "win32" }, t => {
  const { root, directory, keyDirectory } = fixture(t); mkdirSync(directory, { recursive: true, mode: 0o700 });
  const external = join(root, "external.json"); writeFileSync(external, "unchanged"); symlinkSync(external, join(directory, "shopify.json"));
  assert.equal(inspectLocalConfiguration(directory).shopify, "unreadable"); assert.equal(readFileSync(external, "utf8"), "unchanged");
  const realKeys = join(root, "real-keys"); keys(realKeys); mkdirSync(join(root, ".aspnet")); symlinkSync(realKeys, keyDirectory);
  assert.deepEqual(inspectKeyRing(keyDirectory), { state: "unreadable", count: 0 });
});

test("Yerel Docker Windows pipe veya yerel soket kullanır; uzak seçiciler taşınmaz", () => {
  assert.equal(localDockerHost({ platform: "win32" }), "npipe:////./pipe/docker_engine");
  assert.equal(localDockerHost({ platform: "linux", stat: path => ({ isSocket: () => path === "/var/run/docker.sock", isSymbolicLink: () => false }) }), "unix:///var/run/docker.sock");
  assert.throws(() => localDockerHost({ platform: "linux", stat: () => { throw new Error(); } }), /Yerel Docker/);
  const original = { PATH: "path", DOCKER_HOST: "remote", docker_context: "remote", DOCKER_TLS: "1", DOCKER_TLS_VERIFY: "1", DOCKER_CERT_PATH: "secret", DOCKER_CONFIG: "local-config" };
  assert.deepEqual(localDockerEnvironment(original), { PATH: "path", DOCKER_CONFIG: "local-config" });
  assert.equal(original.DOCKER_HOST, "remote");
});

test("Komut hatasının stderr ve stdout içeriği kullanıcıya döndürülmez", async () => {
  const result = await runDiagnosticCommand(process.execPath, ["-e", 'process.stdout.write("stdout-secret");process.stderr.write("stderr-secret");process.exit(1)']);
  assert.deepEqual(result, { ok: false, output: "" });
});

test("İlk kurulumda Docker veya özel ayar dosyası oluşturulmaz", async t => {
  const { root, directory } = fixture(t); const base = fake();
  const run = async (...args) => {
    if (args[0] === "docker" && ["volume", "ps"].includes(args[1][1])) return { ok: true, output: "" };
    return base.run(...args);
  };
  assert.equal((await diagnose(root, run)).nextAction, "configure_shopify");
  assert.throws(() => lstatSync(directory), { code: "ENOENT" });
  shopify(directory); assert.equal((await diagnose(root, run)).nextAction, "connect_shopify");
  assert.equal(base.calls.filter(c => c.args[1] === "inspect" || c.args[1] === "exec").length, 0);
});

test("Uzak Docker uç noktası enjekte edilse bile bağlantı açılmaz", async t => {
  const { root } = fixture(t); const base = fake();
  const report = await diagnoseLocalEnvironment({ root, home: root, run: base.run, dockerHost: () => "tcp://remote-private:2376" });
  assert.equal(report.nextAction, "start_docker"); assert.equal(base.calls.filter(c => c.executable === "docker").length, 0);
  assert.ok(!JSON.stringify(report).includes("remote-private"));
});

test("Var olan konteynerin inspect hatası kayıp veritabanı olarak sunulmaz", async t => {
  const { root } = fixture(t); const base = fake();
  const run = async (...args) => {
    if (args[0] === "docker" && args[1][1] === "inspect" && args[1].at(-1) === oldName) return { ok: false, output: "" };
    return base.run(...args);
  };
  const report = await diagnose(root, run); assert.equal(report.databases[1].state, "unreadable");
  assert.equal(report.nextAction, "inspect_existing_database");
});

test("Bağlantısı kesilmiş eski mağaza da yeni ortamda hesap açmaya yönlendirilmez", async t => {
  const { root } = fixture(t);
  const { run } = fake({ old: { ...empty(), connections: 1 } });
  const report = await diagnose(root, run);
  assert.equal(report.nextAction, "reconnect_existing");
  assert.match(formatLocalDiagnosis(report), /Mevcut hesabına dönüp yeniden izin ver/);
});
