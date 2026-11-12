import { statSync, realpathSync } from "node:fs";
import { win32 } from "node:path";

function isFile(path) {
  try { return statSync(path).isFile(); } catch { return false; }
}

export function localInvocation(executable, args, {
  platform = process.platform,
  nodePath = process.execPath,
  environment = process.env,
  fileExists = isFile,
  canonicalPath = realpathSync,
} = {}) {
  if (executable !== "npm" || platform !== "win32") return { executable, args: [...args], shell: false };
  const paths = [];
  const declared = Object.entries(environment).find(([key]) => key.toLowerCase() === "npm_execpath")?.[1];
  const isLocalAbsolute = path => win32.isAbsolute(path) && !path.startsWith("\\\\") && !path.startsWith("//");
  if (declared && isLocalAbsolute(declared) && win32.basename(declared).toLowerCase() === "npm-cli.js") paths.push(declared);
  const nodes=[nodePath];
  try { nodes.push(canonicalPath(nodePath)); } catch {}
  for(const node of nodes) if(isLocalAbsolute(node)) paths.push(win32.join(win32.dirname(node), "node_modules", "npm", "bin", "npm-cli.js"));
  const search = Object.entries(environment).find(([key]) => key.toLowerCase() === "path")?.[1] ?? "";
  for (const value of search.split(";")) {
    const entry = value.replace(/^"|"$/g, "");
    if (!entry || !isLocalAbsolute(entry)) continue;
    paths.push(win32.join(entry, "node_modules", "npm", "bin", "npm-cli.js"));
    try {
      const target = canonicalPath(win32.join(entry, "npm"));
      if (isLocalAbsolute(target) && win32.basename(target).toLowerCase() === "npm-cli.js") paths.push(target);
    } catch {}
  }
  const cli = paths.find(path => fileExists(path));
  if (!cli) throw new Error("npm'nin JavaScript başlatıcısı bulunamadı. Node.js kurulumunu ve PATH ayarını kontrol et.");
  // cmd.exe veya shell kullanılmaz; boşluklar ve özel karakterler ayrı argüman olarak kalır.
  return { executable: nodePath, args: [cli, ...args], shell: false };
}
