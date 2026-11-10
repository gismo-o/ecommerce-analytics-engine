import type { Report } from "../types";
export function validatePrivateReport(
  raw: unknown,
  store: { id: string; currency: string },
  period: string,
): Report {
  const r = raw as Report;
  const finite = (x: unknown) => typeof x === "number" && Number.isFinite(x);
  const amounts = [
    "grossSales",
    "credits",
    "netSales",
    "invoiceCount",
    "customerCount",
    "unitsSold",
    "averageInvoice",
    "creditRate",
    "anonymousSaleLines",
  ] as const;
  if (
    !r ||
    r.rulesVersion !== "store-csv-v1" ||
    r.storeId !== store.id ||
    r.currency !== store.currency ||
    !["GBP", "TRY", "USD", "EUR"].includes(r.currency) ||
    r.period !== period ||
    !r.summary ||
    amounts.some((key) => !finite(r.summary[key])) ||
    !Array.isArray(r.daily) ||
    !Array.isArray(r.products) ||
    !Array.isArray(r.customers) ||
    !Array.isArray(r.cohorts) ||
    !Array.isArray(r.countries) ||
    !Array.isArray(r.segments) ||
    !Array.isArray(r.periods) ||
    r.daily.length > 1830 ||
    r.products.length > 100 ||
    r.customers.length > 100 ||
    r.cohorts.length > 6 ||
    r.daily.some(
      (d) =>
        !d ||
        typeof d.date !== "string" ||
        !finite(d.netSales) ||
        !finite(d.grossSales),
    ) ||
    r.products.some(
      (p) =>
        !p ||
        typeof p.sku !== "string" ||
        typeof p.name !== "string" ||
        !finite(p.netSales) ||
        !finite(p.unitsSold),
    ) ||
    r.customers.some(
      (c) =>
        !c ||
        typeof c.id !== "string" ||
        !finite(c.netSales) ||
        !finite(c.frequency) ||
        !finite(c.recencyDays),
    ) ||
    r.cohorts.some(
      (c) =>
        !c ||
        typeof c.month !== "string" ||
        !finite(c.size) ||
        !Array.isArray(c.cells) ||
        c.cells.length !== 6 ||
        c.cells.some(
          (v) => v !== null && (!finite(v.active) || !finite(v.rate)),
        ),
    )
  )
    throw new Error("Mağaza raporu doğrulanamadı. Veriler gösterilmedi.");
  return r;
}
