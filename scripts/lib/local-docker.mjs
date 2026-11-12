import { lstatSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";

export function localDockerEnvironment(inherited = process.env) {
  const environment = { ...inherited };
  for (const name of Object.keys(environment))
    if (["DOCKER_HOST", "DOCKER_CONTEXT", "DOCKER_TLS", "DOCKER_TLS_VERIFY", "DOCKER_CERT_PATH"].includes(name.toUpperCase())) delete environment[name];
  return environment;
}

export function localDockerHost({ platform = process.platform, environment = process.env, home = homedir(), stat = lstatSync } = {}) {
  if (platform === "win32") return "npipe:////./pipe/docker_engine";
  const sockets = ["/var/run/docker.sock", join(home, ".docker", "run", "docker.sock")];
  if (environment.XDG_RUNTIME_DIR) sockets.push(join(environment.XDG_RUNTIME_DIR, "docker.sock"));
  const found = sockets.find(path => {
    try { const info = stat(path); return info.isSocket() || info.isSymbolicLink(); } catch { return false; }
  });
  if (!found) throw new Error("Yerel Docker soketi bulunamadı. Docker Engine veya Docker Desktop'ı başlat.");
  return "unix://" + found;
}
