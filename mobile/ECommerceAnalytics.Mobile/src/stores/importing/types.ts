export const mappingFields = [
  { key: "order_number", label: "Sipariş numarası", required: true },
  { key: "line_number", label: "Sipariş satır numarası" },
  { key: "ordered_at", label: "Sipariş tarihi", required: true },
  { key: "customer_code", label: "Müşteri kodu" },
  { key: "sku", label: "Ürün kodu", required: true },
  { key: "product_name", label: "Ürün adı", required: true },
  { key: "quantity", label: "Adet", required: true },
  { key: "unit_price", label: "Birim fiyat", required: true },
  { key: "discount_amount", label: "Satır indirim tutarı" },
  { key: "status", label: "Ödeme durumu" },
  { key: "refund_amount", label: "Satır iade tutarı" },
] as const;
export type SalesField = (typeof mappingFields)[number]["key"];
export type SaleStatus = "paid" | "pending" | "cancelled";
export type CsvMappingDefinition = {
  version: 1;
  delimiter: "comma" | "semicolon";
  numberFormat: "invariant" | "tr-TR";
  dateFormat: string;
  expectedHeaders: string[];
  columns: Partial<Record<SalesField, string>>;
  statusMappings: Record<string, SaleStatus>;
  generateLineNumbers: boolean;
  assumeZeroDiscounts: boolean;
  assumeZeroRefunds: boolean;
  defaultStatus: SaleStatus | null;
};
export type CsvInspection = {
  headers: string[];
  samples: string[][];
  rowCount: number;
  delimiter: "comma" | "semicolon";
  suggestedColumns: Partial<Record<SalesField, string>>;
  columnValues: Record<string, string[]>;
};
export type CsvMappingProfile = {
  id: string;
  name: string;
  definition: CsvMappingDefinition;
  createdAt: string;
};
export const statusOptions = [
  { value: "paid", label: "Ödenmiş" },
  { value: "pending", label: "Bekleyen" },
  { value: "cancelled", label: "İptal" },
];
export const dateOptions = [
  { value: "iso", label: "ISO — 2026-01-10T14:30:00+03:00" },
  { value: "dd.MM.yyyy HH:mm:ss", label: "10.01.2026 14:30:00" },
  { value: "dd.MM.yyyy", label: "10.01.2026" },
  { value: "yyyy-MM-dd HH:mm:ss", label: "2026-01-10 14:30:00" },
  { value: "yyyy-MM-dd", label: "2026-01-10" },
];
export function suggestStatuses(values: string[]): Record<string, SaleStatus> {
  const known: Record<string, SaleStatus> = {
    paid: "paid",
    pending: "pending",
    cancelled: "cancelled",
    ödendi: "paid",
    bekliyor: "pending",
    iptal: "cancelled",
  };
  const seen = new Set<string>();
  return Object.fromEntries(
    values.flatMap((v) => {
      if (seen.has(v.toLowerCase())) return [];
      seen.add(v.toLowerCase());
      const key = v.replaceAll("İ", "I").toLowerCase();
      const target = Object.hasOwn(known, key) ? known[key] : undefined;
      return target ? [[v, target]] : [];
    }),
  );
}
export function initialMapping(i: CsvInspection): CsvMappingDefinition {
  const status = i.suggestedColumns.status;
  return {
    version: 1,
    delimiter: i.delimiter,
    numberFormat: "invariant",
    dateFormat: "iso",
    expectedHeaders: i.headers,
    columns: { ...i.suggestedColumns },
    statusMappings: suggestStatuses(
      status ? (i.columnValues[status] ?? []) : [],
    ),
    generateLineNumbers: false,
    assumeZeroDiscounts: false,
    assumeZeroRefunds: false,
    defaultStatus: null,
  };
}
export function compatibleProfile(p: CsvMappingDefinition, i: CsvInspection) {
  return (
    p.version === 1 &&
    p.delimiter === i.delimiter &&
    p.expectedHeaders.length === i.headers.length &&
    p.expectedHeaders.every((h) => i.headers.includes(h))
  );
}
export function mappingProblems(
  d: CsvMappingDefinition,
  i: CsvInspection,
): string[] {
  const missing: string[] = [];
  for (const field of mappingFields)
    if ("required" in field && field.required && !d.columns[field.key])
      missing.push(field.label);
  if (!d.columns.line_number && !d.generateLineNumbers)
    missing.push("Satır numarası seçimi");
  if (!d.columns.discount_amount && !d.assumeZeroDiscounts)
    missing.push("İndirim seçimi");
  if (!d.columns.refund_amount && !d.assumeZeroRefunds)
    missing.push("İade seçimi");
  if (!d.columns.status && !d.defaultStatus)
    missing.push("Ödeme durumu seçimi");
  if (
    d.columns.status &&
    (i.columnValues[d.columns.status] ?? []).some(
      (v) =>
        !Object.keys(d.statusMappings).some(
          (k) => k.toLowerCase() === v.toLowerCase(),
        ),
    )
  )
    missing.push("Dosyadaki durumların karşılıkları");
  return missing;
}
