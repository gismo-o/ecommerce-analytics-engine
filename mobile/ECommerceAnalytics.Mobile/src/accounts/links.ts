export type AccountLink = {
  kind: "confirm" | "reset";
  userId: string;
  code: string;
};
export function parseAccountLink(
  value: string,
  trustedOrigin: string,
): AccountLink {
  const u = new URL(value.trim()),
    trusted = new URL(trustedOrigin);
  if (
    trusted.username ||
    trusted.password ||
    trusted.pathname !== "/" ||
    trusted.search ||
    trusted.hash ||
    (trusted.protocol !== "https:" &&
      !(
        trusted.protocol === "http:" &&
        ["localhost", "127.0.0.1"].includes(trusted.hostname)
      ))
  )
    throw new Error("Uygulamanın hesap bağlantısı adresi geçersiz.");
  if (
    u.origin !== trusted.origin ||
    u.username ||
    u.password ||
    u.pathname !== "/" ||
    u.search ||
    value.length > 12_000
  )
    throw new Error("Bu bağlantı uygulamanın doğrulanmış adresine ait değil.");
  const match = /^#account\/(confirm|reset)\?(.+)$/.exec(u.hash);
  if (!match) throw new Error("Hesap bağlantısı okunamadı.");
  const params = new URLSearchParams(match[2]);
  const userId = params.get("userId") ?? "",
    code = params.get("code") ?? "";
  if (
    [...params.keys()].some((k) => k !== "userId" && k !== "code") ||
    params.getAll("userId").length !== 1 ||
    params.getAll("code").length !== 1 ||
    !/^[A-Za-z0-9_.-]{1,256}$/.test(userId) ||
    !/^[A-Za-z0-9_-]{1,8192}$/.test(code)
  )
    throw new Error("Hesap bağlantısı eksik veya geçersiz.");
  return { kind: match[1] as AccountLink["kind"], userId, code };
}
export function accountWebOrigin(): string {
  return process.env.EXPO_PUBLIC_ACCOUNT_WEB_URL ?? "http://localhost:8081";
}
