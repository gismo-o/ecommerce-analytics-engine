import { spawn } from "node:child_process";
import { once } from "node:events";
import { createServer } from "node:net";
import { chmodSync, existsSync, lstatSync, mkdirSync, readFileSync, unlinkSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { setTimeout as delay } from "node:timers/promises";
import { loadLocalSettings, loadLocalShopify, localEnvironment, adminConnection } from "./lib/local-settings.mjs";
import { localInvocation } from "./lib/local-process.mjs";
import { createLocalWebServer } from "./lib/local-web.mjs";

const root=resolve(dirname(fileURLToPath(import.meta.url)),"..");
const stateDirectory=join(root,".store-keys","local-development");
const command=process.argv[2] ?? "start";
if(!["start","stop","doctor"].includes(command) || process.argv.length>3) {
  console.error("Kullanım: node scripts/run-local.mjs [start|stop|doctor]");process.exit(1);
}
const controller=new AbortController();
const children=new Set();let lockOwned=false;let web;let settings;let shopify;let shuttingDown=false;let cleanupPromise;
const lockPath=join(stateDirectory,"session.lock");
function safeMessage(value) {
  let message=String(value);
  for(const secret of [...Object.values(settings ?? {}), shopify?.Shopify__ClientSecret ?? ""].filter(v=>typeof v==="string" && v.length>0)) message=message.replaceAll(secret,"[gizli]");
  return message.slice(-4000);
}
const dockerEnvironment={...process.env};
for(const key of ["DOCKER_HOST","DOCKER_CONTEXT","DOCKER_TLS","DOCKER_TLS_VERIFY","DOCKER_CERT_PATH"]) delete dockerEnvironment[key];
function dockerHost() {
  if(process.platform==="win32") return "npipe:////./pipe/docker_engine";
  const sockets=["/var/run/docker.sock",join(homedir(),".docker","run","docker.sock")];
  if(process.env.XDG_RUNTIME_DIR) sockets.push(join(process.env.XDG_RUNTIME_DIR,"docker.sock"));
  const found=sockets.find(path=>{try{return lstatSync(path).isSocket() || lstatSync(path).isSymbolicLink();}catch{return false;}});
  if(!found) throw new Error("Yerel Docker soketi bulunamadı. Docker Engine veya Docker Desktop'ı başlat.");
  return "unix://"+found;
}
const composeArgs=["compose","--project-name","commerce-local-free","--file",join(root,"compose.local.yaml")];
async function run(executable,args,{env=dockerEnvironment,input,quiet=false,allowFailure=false,cwd=root}={}) {
  const invocation=localInvocation(executable,args,{environment:env});
  const child=spawn(invocation.executable,invocation.args,{cwd,env,shell:invocation.shell,stdio:["pipe","pipe","pipe"],signal:controller.signal});
  children.add(child);child.once("exit",()=>children.delete(child));child.once("error",()=>{if(!child.pid) children.delete(child);});let output="";
  const append=chunk=>{ output=(output+chunk.toString()).slice(-32000); if(!quiet) process.stdout.write(safeMessage(chunk.toString())); };
  child.stdout.on("data",append);child.stderr.on("data",append);
  const completed=once(child,"exit");child.stdin.on("error",()=>{});child.stdin.end(input);
  try { const [code]=await completed;if(code!==0 && !allowFailure) throw new Error("Komut tamamlanamadı: "+executable+" "+args[0]+(quiet ? ". Ayrıntı: "+safeMessage(output) : ""));return {code,output}; }
  finally { if(child.exitCode!==null) children.delete(child); }
}
function acquireLock() {
  try { writeFileSync(lockPath,String(process.pid),{flag:"wx",mode:0o600});lockOwned=true; }
  catch(error) {
    if(error.code!=="EEXIST" || lstatSync(lockPath).isSymbolicLink()) throw new Error("Yerel oturum kilidi güvenle açılamadı.");
    const previous=readFileSync(lockPath,"utf8");const pid=Number(previous);
    if(!Number.isSafeInteger(pid) || pid<=0) throw new Error("Oturum kilidi okunamadı. Çalışan yerel başlatıcıyı kontrol et.");
    try { process.kill(pid,0);throw new Error("Yerel başlatıcı zaten çalışıyor. Açık terminali kullan veya Ctrl+C ile durdur."); }
    catch(probe) { if(probe.code!=="ESRCH") throw probe; }
    if(readFileSync(lockPath,"utf8")!==previous) throw new Error("Yerel oturum değişti. Tekrar dene.");
    unlinkSync(lockPath);writeFileSync(lockPath,String(process.pid),{flag:"wx",mode:0o600});lockOwned=true;
  }
}
async function assertPortFree(port) {
  const server=createServer();try { server.listen(port,"127.0.0.1");await once(server,"listening"); }
  catch { throw new Error(`${port} portu kullanımda. O porttaki uygulamayı kendi terminalinden durdur.`); }
  finally { if(server.listening) await new Promise(r=>server.close(r)); }
}
function cleanup() {
  if(cleanupPromise) return cleanupPromise;
  shuttingDown=true;
  cleanupPromise=(async()=>{
    const owned=[...children];
    if(process.platform==="win32") {
      await Promise.all(owned.filter(child=>child.pid && child.exitCode===null && child.signalCode===null).map(child=>new Promise(resolve=>{
        const killer=spawn("taskkill",["/PID",String(child.pid),"/T","/F"],{stdio:"ignore",windowsHide:true});
        killer.once("exit",resolve);killer.once("error",resolve);
      })));
    }
    controller.abort();web?.closeAllConnections();web?.close();
    for(const child of owned) if(child.exitCode===null) child.kill("SIGTERM");
    await delay(300);
    for(const child of owned) if(child.exitCode===null) child.kill("SIGKILL");
    if(lockOwned && existsSync(lockPath) && readFileSync(lockPath,"utf8")===String(process.pid)) unlinkSync(lockPath);
  })();
  return cleanupPromise;
}
for(const signal of ["SIGINT","SIGTERM"]) process.once(signal,()=>{ void cleanup().then(()=>process.exit(0)); });
try {
  if(Number(process.versions.node.split(".")[0])<24) throw new Error("Node.js 24 veya üzeri gerekli.");
  const host=dockerHost();
  const docker=(args,options)=>run("docker",["--host="+host,...args],options);
  await docker(["info","--format","{{.ServerVersion}}"],{quiet:true});
  if(command==="stop") {
    settings=loadLocalSettings(stateDirectory,{allowCreate:false});acquireLock();
    await docker([...composeArgs,"stop"],{env:{...dockerEnvironment,LOCAL_POSTGRES_PASSWORD:settings.adminPassword},quiet:true});
    console.log("Yerel veritabanı ve posta kutusu durdu. Veriler ve anahtarlar korundu.");
  } else {
    await run("dotnet",["--version"],{quiet:true});await run("npm",["--version"],{quiet:true});
    if(command==="doctor") {
      console.log("Node.js, .NET, npm ve yerel Docker erişimi hazır. Ücretli hizmet veya uzak workflow başlatılmadı.");
    } else {
      const volumes=await docker(["volume","ls","--format","{{.Name}}"],{quiet:true});
      const existingVolume=volumes.output.split(/\r?\n/).includes("commerce-local-free_postgres_data");
      if(volumes.output.split(/\r?\n/).includes("ecommerce-analytics-engine_postgres_data"))
        console.log("Eski geliştirme veritabanı da bulundu. Bu komut ayrı ortam açar; önceki Shopify bağlantın için: docs/operations/existing-shopify-recovery.md");
      settings=loadLocalSettings(stateDirectory,{allowCreate:!existingVolume});acquireLock();
      await assertPortFree(5156);await assertPortFree(8081);
      shopify=loadLocalShopify(stateDirectory);
      const env=Object.assign(localEnvironment(settings,process.env),shopify ?? {});
      const buildEnv=Object.fromEntries(Object.entries(env).filter(([name])=>!/^(ConnectionStrings|Shopify|StoreAccounts|AccountMail|StoreImportJobs|RevenueSummary)__/.test(name)));
      buildEnv.EXPO_NO_DOTENV="1";
      const keyring=join(stateDirectory,"keyring");mkdirSync(keyring,{recursive:true,mode:0o700});
      if(lstatSync(keyring).isSymbolicLink()) throw new Error("Yerel anahtar klasörü bağlantı olamaz.");
      if(process.platform!=="win32") chmodSync(keyring,0o700);
      env.StoreAccounts__KeyRingPath=keyring;
      const composeEnv={...dockerEnvironment,LOCAL_POSTGRES_PASSWORD:settings.adminPassword};
      console.log("Yerel PostgreSQL ve test posta kutusu hazırlanıyor...");
      await docker([...composeArgs,"up","--detach","--wait"],{env:composeEnv,quiet:true});
      console.log("API ve migration derleniyor...");
      await run("dotnet",["build","src/ECommerceAnalytics.Api","-c","Release","-m:1","-nodeReuse:false"],{env:buildEnv,quiet:true});
      await run("dotnet",["build","src/ECommerceAnalytics.Migrations","-c","Release","-m:1","-nodeReuse:false"],{env:buildEnv,quiet:true});
      await run("dotnet",["run","--project","src/ECommerceAnalytics.Migrations","-c","Release","--no-build"],{env:{...buildEnv,ConnectionStrings__AnalyticsDb:adminConnection(settings)},quiet:true});
      const permissions=readFileSync(join(root,"database/setup/0004_store_runtime_permissions.sql"),"utf8");
      const setup=`DO $$ BEGIN
        IF EXISTS(SELECT 1 FROM pg_roles WHERE rolname='commerce_local_runtime' AND (rolsuper OR rolbypassrls OR rolcreatedb OR rolcreaterole OR rolreplication))
        OR EXISTS(SELECT 1 FROM pg_auth_members WHERE member=(SELECT oid FROM pg_roles WHERE rolname='commerce_local_runtime'))
        THEN RAISE EXCEPTION 'Yerel çalışma hesabı ayrıcalıklı olamaz.'; END IF;
        IF NOT EXISTS(SELECT 1 FROM pg_roles WHERE rolname='commerce_local_runtime') THEN CREATE ROLE commerce_local_runtime LOGIN; END IF;
        END $$;
        ALTER ROLE commerce_local_runtime WITH LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE NOREPLICATION PASSWORD '${settings.runtimePassword}';\n`+permissions;
      await docker([...composeArgs,"exec","-T","postgres","psql","-X","-U","commerce_local_admin","-d","ecommerce_analytics","-v","ON_ERROR_STOP=1","-v","runtime_role=commerce_local_runtime","--quiet"],{env:composeEnv,input:setup,quiet:true});
      const mobile=join(root,"mobile/ECommerceAnalytics.Mobile");
      if(!existsSync(join(mobile,"node_modules"))) await run("npm",["ci"],{env:buildEnv,cwd:mobile,quiet:true});
      console.log("Web ekranı hazırlanıyor...");await run("npm",["run","export:web"],{env:buildEnv,cwd:mobile,quiet:true});
      const api=spawn("dotnet",[join(root,"src/ECommerceAnalytics.Api/bin/Release/net10.0/ECommerceAnalytics.Api.dll"),"--urls","http://127.0.0.1:5156"],{cwd:join(root,"src/ECommerceAnalytics.Api"),env,stdio:["ignore","pipe","pipe"]});
      children.add(api);api.once("exit",()=>children.delete(api));let apiOutput="";for(const stream of [api.stdout,api.stderr]) stream.on("data",chunk=>{apiOutput=(apiOutput+chunk.toString()).slice(-4000);});
      const apiExited=once(api,"exit");apiExited.catch(()=>{});let apiError=false;api.once("error",()=>{apiError=true;});
      let ready=false;
      for(let attempt=0;attempt<60;attempt++) {
        if(controller.signal.aborted) throw new Error("Yerel başlatma durduruldu.");
        if(apiError || api.exitCode!==null) throw new Error("API başlatılamadı. "+safeMessage(apiOutput));
        try { const response=await fetch("http://127.0.0.1:5156/health/ready",{signal:AbortSignal.timeout(1000)});if(response.ok){ready=true;break;} } catch {}
        await delay(500);
      }
      if(!ready) throw new Error("API henüz hazır değil. Yerel Docker ve veritabanı izinlerini kontrol et.");
      web=createLocalWebServer(join(mobile,"dist"));web.listen(8081,"127.0.0.1");await once(web,"listening");
      console.log("Hazır. Mağazam: http://localhost:8081\nTest e-postaları: http://localhost:8026\nDışarıya e-posta gönderilmez.\nCtrl+C API ve web ekranını durdurur. Veritabanı/posta kutusu için: node scripts/run-local.mjs stop");
      console.log(shopify ? "Shopify yerel denemesi açık. Tünel adımları: docs/operations/local-development.md" : "Shopify kapalı. İsteğe bağlı ücretsiz deneme: docs/operations/local-development.md");
      const [code]=await apiExited;children.delete(api);if(!shuttingDown) throw new Error("API durdu (kod "+code+"). "+safeMessage(apiOutput));
    }
  }
} catch(error) { if(!shuttingDown) { console.error(safeMessage(error.message));process.exitCode=1; } }
finally { await cleanup(); }
