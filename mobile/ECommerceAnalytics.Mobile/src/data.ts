import type { Report, Manifest } from "./types";

export function normalizeApiUrl(value: string): string {
  const url = new URL(value.trim());
  const privateHost =
    /^(localhost|127\.0\.0\.1|10\.\d+\.\d+\.\d+|192\.168\.\d+\.\d+|172\.(1[6-9]|2\d|3[01])\.\d+\.\d+)$/.test(
      url.hostname,
    );
  if (url.protocol !== "https:" && !(url.protocol === "http:" && privateHost))
    throw new Error("İnternet adresinde HTTPS, yerel ağda HTTP kullanın.");
  if (
    url.username ||
    url.password ||
    url.search ||
    url.hash ||
    url.pathname !== "/"
  )
    throw new Error(
      "Yalnızca API ana adresini yazın. Örnek: http://192.168.1.10:5156",
    );
  return url.origin;
}

export function validateReport(value: unknown, period: string): Report {
  const r = value as Report;
  if (
    !r ||
    r.currency !== "GBP" ||
    r.rulesVersion !== "uci-retail-v1" ||
    r.period !== period ||
    !r.summary ||
    !Number.isFinite(r.summary.netSales) ||
    !Array.isArray(r.daily) ||
    !Array.isArray(r.products) ||
    !Array.isArray(r.customers) ||
    !Array.isArray(r.cohorts) ||
    !Array.isArray(r.segments) ||
    !Array.isArray(r.countries)
  ) {
    throw new Error(
      "API, bu uygulamanın beklediği GBP perakende raporunu döndürmedi.",
    );
  }
  return r;
}

export async function loadRemote(
  base: string,
  period: string,
  signal: AbortSignal,
): Promise<{ manifest: Manifest; report: Report }> {
  const responses = await Promise.all([
    fetch(`${base}/api/retail/manifest`, { signal }),
    fetch(`${base}/api/retail/reports/${encodeURIComponent(period)}`, {
      signal,
    }),
  ]);
  if (responses.some((r) => !r.ok))
    throw new Error(
      "API verisi alınamadı. UCI aktarımını ve bağlantı adresini kontrol edin.",
    );
  const [manifest, rawReport] = await Promise.all(
    responses.map((r) => r.json()),
  );
  if (manifest.id !== "uci-online-retail" || manifest.currency !== "GBP")
    throw new Error("UCI veri kaynağı doğrulanamadı.");
  return { manifest, report: validateReport(rawReport, period) };
}

export const money = (value: number, compact = false, currency = "GBP") => {
  const divisor =
    compact && Math.abs(value) >= 1_000_000
      ? 1_000_000
      : compact && Math.abs(value) >= 1_000
        ? 1_000
        : 1;
  const formatted = new Intl.NumberFormat("tr-TR", {
    style: "currency",
    currency,
    maximumFractionDigits: compact ? 1 : 2,
  }).format(value / divisor);
  return (
    formatted +
    (divisor === 1_000_000 ? " milyon" : divisor === 1_000 ? " bin" : "")
  );
};
export const count = (value: number) =>
  new Intl.NumberFormat("tr-TR", { maximumFractionDigits: 0 }).format(value);
export function monthName(value: string) {
  return new Intl.DateTimeFormat("tr-TR", {
    month: "long",
    year: "numeric",
    timeZone: "UTC",
  }).format(new Date(`${value.slice(0, 7)}-01T00:00:00Z`));
}
export const segmentNames: Record<string, string> = {
  loyal: "Sadık",
  new: "Yeni",
  active: "Aktif",
  at_risk: "Riskte",
};
