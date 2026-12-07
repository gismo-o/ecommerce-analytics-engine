import type { Customer, Product, Report } from "../types";
export function validatePrivateReport(
  raw: unknown,
  store: { id: string; currency: string },
  period: string,
): Report {
  const r = raw as Report;
  const finite = (x: unknown) => typeof x === "number" && Number.isFinite(x);
  const validCustomer = (c: Customer) => c != null && typeof c.id === "string" &&
    finite(c.netSales) && finite(c.frequency) && finite(c.recencyDays);
  const validProduct = (p: Product) => p != null && typeof p.sku === "string" &&
    typeof p.name === "string" && finite(p.netSales) && finite(p.unitsSold);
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
  const tax = r?.summary?.taxes;
  const validTax = tax == null || (
    [tax.salesTax, tax.refundedTax, tax.netTax].every(value => finite(value) && value >= 0 && value <= 1e12 && Math.abs(value * 100 - Math.round(value * 100)) < 1e-6) &&
    tax.refundedTax <= tax.salesTax && Math.round(tax.salesTax * 100) - Math.round(tax.refundedTax * 100) === Math.round(tax.netTax * 100)
  );
  const anonymous = r?.summary?.anonymousSales;
  const validAnonymous = anonymous === undefined || (anonymous != null &&
    Number.isSafeInteger(anonymous.orderCount) && anonymous.orderCount >= 0 &&
    anonymous.orderCount <= r.summary.invoiceCount && anonymous.orderCount <= r.summary.anonymousSaleLines &&
    finite(anonymous.netSales) && anonymous.netSales >= 0 && anonymous.netSales <= r.summary.netSales &&
    (anonymous.orderCount > 0 || (anonymous.netSales === 0 && r.summary.anonymousSaleLines === 0)));
  const source = r?.source;
  const validDomain =
    source == null ? true :
    source.kind === "shopify" ? typeof source.shopDomain === "string" && /^[a-z0-9][a-z0-9-]*\.myshopify\.com$/.test(source.shopDomain) :
    source.kind === "trendyol" ? typeof source.shopDomain === "string" && /^trendyol:[0-9]{1,20}$/.test(source.shopDomain) :
    source.kind === "woocommerce" ? typeof source.shopDomain === "string" && source.shopDomain.length >= 3 && source.shopDomain.length <= 253 :
    source.kind === "ikas" ? typeof source.shopDomain === "string" && /^[a-z0-9][a-z0-9-]*\.myikas\.com$/.test(source.shopDomain) :
    source.kind === "hepsiburada" ? typeof source.shopDomain === "string" && /^hepsiburada:[a-z0-9-]{4,64}$/.test(source.shopDomain) :
    source.kind === "etsy" ? typeof source.shopDomain === "string" && /^etsy:[0-9]{1,20}$/.test(source.shopDomain) :
    false;
  const maxWindowDays = source?.kind === "shopify" ? 60 : 90;
  const validSource = source == null || (
    validDomain &&
    typeof source.windowStart === "string" && typeof source.windowEnd === "string" &&
    Number.isFinite(Date.parse(source.windowStart)) && Number.isFinite(Date.parse(source.windowEnd)) &&
    Date.parse(source.windowEnd) > Date.parse(source.windowStart) &&
    Date.parse(source.windowEnd) - Date.parse(source.windowStart) <= maxWindowDays * 86400000 + 60000 &&
    (source.historyStart == null || (typeof source.historyStart === "string" && Number.isFinite(Date.parse(source.historyStart)) && Date.parse(source.historyStart) <= Date.parse(source.windowStart))) &&
    typeof source.fetchedAt === "string" && Number.isFinite(Date.parse(source.fetchedAt)) &&
    Array.isArray(r.cohorts) && r.cohorts.length === 0 && Array.isArray(r.customers) && r.customers.every(c => c?.segment === "active")
  );
  if (
    !validAnonymous || !validSource || !validTax || !r ||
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
    r.products.some(p => !validProduct(p)) ||
    (r.productsByUnits != null && (!Array.isArray(r.productsByUnits) ||
      r.productsByUnits.length > 100 || r.productsByUnits.some(p => !validProduct(p)))) ||
    r.customers.some(c => !validCustomer(c)) ||
    r.segments.some(group => !group || (group.customers != null && (
      source != null || !Array.isArray(group.customers) || !Number.isSafeInteger(group.count) ||
      group.count < 0 || group.customers.length !== Math.min(100, group.count) ||
      group.customers.some(c => !validCustomer(c) || c.segment !== group.key)
    ))) ||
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

