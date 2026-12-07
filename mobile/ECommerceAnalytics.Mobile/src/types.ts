export type ProductTaxSummary = { salesTax: number; refundedTax: number; netTax: number };
export type Summary = {
  taxes?: ProductTaxSummary | null;
  grossSales: number;
  credits: number;
  netSales: number;
  invoiceCount: number;
  customerCount: number;
  unitsSold: number;
  averageInvoice: number;
  creditRate: number;
  anonymousSaleLines: number;
  anonymousSales?: { orderCount: number; netSales: number };
};
export type Product = {
  sku: string;
  name: string;
  netSales: number;
  unitsSold: number;
  creditedUnits: number | null;
};
export type Customer = {
  id: string;
  country: string;
  recencyDays: number;
  frequency: number;
  netSales: number;
  segment: string;
};
export type ImportSource = {
  kind: "shopify" | "trendyol" | "woocommerce" | "ikas" | "hepsiburada" | "etsy";
  windowStart: string;
  windowEnd: string;
  fetchedAt: string | null;
  shopDomain: string;
  historyStart?: string | null;
};
export type Report = {
  source?: ImportSource | null;
  period: string;
  startDate: string;
  endDate: string;
  currency: "GBP" | "TRY" | "EUR" | "USD";
  storeId?: string;
  snapshotVersion?: number;
  publishedAt?: string;
  periods?: string[];
  rulesVersion: string;
  dateBasis: string;
  summary: Summary;
  daily: { date: string; netSales: number; grossSales: number }[];
  products: Product[];
  productsByUnits?: Product[] | null;
  customers: Customer[];
  segments: { key: string; count: number; customers?: Customer[] | null }[];
  countries: { name: string; netSales: number }[];
  cohorts: {
    month: string;
    size: number;
    cells: ({ active: number; rate: number } | null)[];
  }[];
};
export type Manifest = {
  id: string;
  title: string;
  currency: string;
  rulesVersion: string;
  sourceUrl: string;
  doi: string;
  attribution: string;
  license: string;
  sourceRows: number;
  classifications: Record<string, number>;
  missingCustomerRows: number;
  exactDuplicateRows: number;
  startDate: string;
  endDate: string;
  dateBasis: string;
  sourceSha256: string;
  importedAt: string;
  periods?: string[];
};
export type Dataset = { metadata: Manifest; reports: Record<string, Report> };

