export type Summary = {
  grossSales: number;
  credits: number;
  netSales: number;
  invoiceCount: number;
  customerCount: number;
  unitsSold: number;
  averageInvoice: number;
  creditRate: number;
  anonymousSaleLines: number;
};
export type Product = {
  sku: string;
  name: string;
  netSales: number;
  unitsSold: number;
  creditedUnits: number;
};
export type Customer = {
  id: string;
  country: string;
  recencyDays: number;
  frequency: number;
  netSales: number;
  segment: string;
};
export type Report = {
  period: string;
  startDate: string;
  endDate: string;
  currency: "GBP";
  rulesVersion: string;
  dateBasis: string;
  summary: Summary;
  daily: { date: string; netSales: number; grossSales: number }[];
  products: Product[];
  customers: Customer[];
  segments: { key: string; count: number }[];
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
