export function shopifyDomain(value: string): string {
  const domain = value
    .trim()
    .toLowerCase()
    .replace(/^https:\/\//, "")
    .replace(/\/+$/, "");
  if (!/^[a-z0-9][a-z0-9-]{0,62}\.myshopify\.com$/.test(domain))
    throw new Error("Mağazanın ornek.myshopify.com adresini yaz.");
  return domain;
}
export function shopifyAuthorizationUrl(
  value: string,
  shop: string,
  apiBase: string,
): string {
  const url = new URL(value),
    callback = new URL(url.searchParams.get("redirect_uri") ?? "invalid"),
    apiOrigin = new URL(apiBase);
  const localApi =
    apiOrigin.protocol === "http:" &&
    ["localhost", "127.0.0.1"].includes(apiOrigin.hostname);
  const validCallbackOrigin =
    callback.origin === apiOrigin.origin ||
    (localApi &&
      callback.protocol === "https:" &&
      !callback.port &&
      /^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.trycloudflare\.com$/i.test(
        callback.hostname,
      ));
  if (
    url.protocol !== "https:" ||
    url.hostname !== shopifyDomain(shop) ||
    url.port ||
    url.username ||
    url.password ||
    url.hash ||
    url.pathname !== "/admin/oauth/authorize" ||
    url.searchParams.get("scope") !== "read_orders" ||
    [...url.searchParams.keys()].some(
      (key) => !["client_id", "scope", "redirect_uri", "state"].includes(key),
    ) ||
    ["client_id", "scope", "redirect_uri", "state"].some(
      (key) =>
        url.searchParams.getAll(key).length !== 1 || !url.searchParams.get(key),
    ) ||
    !validCallbackOrigin ||
    callback.pathname !== "/api/integrations/shopify/callback" ||
    callback.search ||
    callback.hash ||
    callback.username ||
    callback.password
  )
    throw new Error("Shopify bağlantısının yönlendirme adresi doğrulanamadı.");
  return url.href;
}
export function storeConnectionReturn(
  value: string,
  trustedOrigin: string,
): string | null {
  if (!value.includes("#store-connection/")) return null;
  const url = new URL(value),
    trusted = new URL(trustedOrigin);
  const validOrigin = (u: URL) =>
    !u.username &&
    !u.password &&
    u.pathname === "/" &&
    !u.search &&
    (u.protocol === "https:" ||
      (u.protocol === "http:" &&
        ["localhost", "127.0.0.1"].includes(u.hostname)));
  const match =
    /^#store-connection\/([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})$/i.exec(
      url.hash,
    );
  if (
    !validOrigin(url) ||
    !validOrigin(trusted) ||
    trusted.hash ||
    url.origin !== trusted.origin ||
    !match ||
    value.length > 2000
  )
    throw new Error("Mağaza bağlantısının dönüş adresi geçersiz.");
  return match[1].toLowerCase();
}
