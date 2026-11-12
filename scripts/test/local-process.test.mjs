import test from "node:test";
import assert from "node:assert/strict";
import { mkdtempSync, writeFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { spawnSync } from "node:child_process";
import { localInvocation } from "../lib/local-process.mjs";

const missing = () => { throw new Error("missing"); };
test("Windows npm komutu boşluk içeren Node kurulumunda kabuk açmaz", () => {
  const nodePath="C:\\Program Files\\nodejs\\node.exe";
  const cli="C:\\Program Files\\nodejs\\node_modules\\npm\\bin\\npm-cli.js";
  const result=localInvocation("npm",["run","export:web"],{platform:"win32",nodePath,environment:{},fileExists:p=>p===cli,canonicalPath:missing});
  assert.deepEqual(result,{executable:nodePath,args:[cli,"run","export:web"],shell:false});
});
test("Windows npm ayrı PATH kurulumundan ve küçük büyük harfli ortam alanından bulunur", () => {
  const cli="C:\\Users\\Demo\\AppData\\Roaming\\npm\\node_modules\\npm\\bin\\npm-cli.js";
  const result=localInvocation("npm",["--version"],{platform:"win32",nodePath:"C:\\node\\node.exe",environment:{Path:'relative;"C:\\Users\\Demo\\AppData\\Roaming\\npm"'},fileExists:p=>p===cli,canonicalPath:missing});
  assert.equal(result.args[0],cli);assert.equal(result.shell,false);
});
test("Bildirilmiş npm CLI dışında cmd dosyası çalıştırılmaz", () => {
  assert.throws(()=>localInvocation("npm",[],{platform:"win32",nodePath:"C:\\node\\node.exe",environment:{npm_execpath:"C:\\bad\\npm.cmd"},fileExists:()=>false,canonicalPath:missing}),/JavaScript başlatıcısı/);
});
test("Diğer komutların argümanları değiştirilmeden ve kabuksuz iletilir", () => {
  const args=["--host=npipe:////./pipe/docker_engine","compose"];
  const result=localInvocation("docker",args,{platform:"win32"});
  assert.deepEqual(result,{executable:"docker",args,shell:false});assert.notEqual(result.args,args);
});
test("Gerçek alt süreç özel karakterleri komut olarak değil veri olarak alır", t => {
  const dir=mkdtempSync(join(tmpdir(),"commerce npm args "));t.after(()=>rmSync(dir,{recursive:true,force:true}));
  const cli=join(dir,"npm-cli.js");writeFileSync(cli,"console.log(JSON.stringify(process.argv.slice(2)))");
  const args=["run","value & echo unsafe","$(echo unsafe)","C:\\has spaces\\project"];
  const invocation=localInvocation("npm",args,{platform:"win32",nodePath:process.execPath,environment:{npm_execpath:cli},canonicalPath:missing});
  const result=spawnSync(invocation.executable,invocation.args,{shell:invocation.shell,encoding:"utf8"});
  assert.equal(result.status,0);assert.equal(result.stderr,"");assert.deepEqual(JSON.parse(result.stdout),args);
});

test("Sembolik Node kurulumunun gerçek klasöründeki npm bulunur", () => {
  const node="C:\\NodeLink\\node.exe",real="C:\\versions\\v26\\node.exe",cli="C:\\versions\\v26\\node_modules\\npm\\bin\\npm-cli.js";
  const result=localInvocation("npm",[],{platform:"win32",nodePath:node,environment:{},fileExists:p=>p===cli,canonicalPath:p=>{if(p===node)return real;throw new Error("missing");}});
  assert.equal(result.executable,node);assert.equal(result.args[0],cli);
});
test("Göreli ve ağ paylaşımı yolları npm başlatıcısı olarak kabul edilmez", () => {
  const inspected=[];
  assert.throws(()=>localInvocation("npm",[],{platform:"win32",nodePath:"C:\\node\\node.exe",environment:{npm_execpath:"relative/npm-cli.js",PATH:"relative;\\\\remote\\share"},fileExists:p=>{inspected.push(p);return false;},canonicalPath:missing}),/JavaScript başlatıcısı/);
  assert.ok(inspected.every(p=>p.startsWith("C:")));
});
