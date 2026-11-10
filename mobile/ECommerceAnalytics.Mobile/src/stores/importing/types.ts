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
  formats?: {
    numberCandidates: string[];
    dateCandidates: string[];
    numberFormat: string | null;
    dateFormat: string | null;
  };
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
  { value: "dd/MM/yyyy", label: "Gün / Ay / Yıl — 10/01/2026" },
  { value: "MM/dd/yyyy", label: "Ay / Gün / Yıl — 01/10/2026" },
  {
    value: "dd/MM/yyyy HH:mm:ss",
    label: "Gün / Ay / Yıl — 10/01/2026 14:30:00",
  },
  {
    value: "MM/dd/yyyy HH:mm:ss",
    label: "Ay / Gün / Yıl — 01/10/2026 14:30:00",
  },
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
    numberFormat: i.formats?.numberFormat === "tr-TR" ? "tr-TR" : "invariant",
    dateFormat: i.formats?.dateFormat ?? "iso",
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

export type MappingMemory = { remember: boolean };
export type ImportPlan = {
  definition: CsvMappingDefinition;
  profileId: string;
  profileChoiceRequired: boolean;
  numberResolved: boolean;
  dateResolved: boolean;
};
export function mappingSignature(d: CsvMappingDefinition): string {
  const entries = (value: Record<string, unknown>) =>
    Object.entries(value).sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0));
  return JSON.stringify([
    d.version,
    d.delimiter,
    d.numberFormat,
    d.dateFormat,
    [...d.expectedHeaders].sort(),
    entries(d.columns),
    entries(d.statusMappings),
    d.generateLineNumbers,
    d.assumeZeroDiscounts,
    d.assumeZeroRefunds,
    d.defaultStatus,
  ]);
}
export function prepareImport(
  i: CsvInspection,
  profiles: CsvMappingProfile[],
  selected?: string,
): ImportPlan {
  let matches = profiles.filter((p) => compatibleProfile(p.definition, i));
  if (selected) matches = matches.filter((p) => p.id === selected);
  else if (selected === "") matches = [];
  else
    matches = matches.filter((p) => {
      const d = p.definition,
        f = i.formats;
      if (!f) return true;
      if (
        d.columns.ordered_at === i.suggestedColumns.ordered_at &&
        f.dateCandidates.length &&
        !f.dateCandidates.includes(d.dateFormat)
      )
        return false;
      const sameNumbers = (
        [
          "line_number",
          "quantity",
          "unit_price",
          "discount_amount",
          "refund_amount",
        ] as SalesField[]
      ).every((field) => d.columns[field] === i.suggestedColumns[field]);
      return (
        !sameNumbers ||
        !f.numberCandidates.length ||
        f.numberCandidates.includes(d.numberFormat)
      );
    });
  const distinct = new Map(
    matches.map((p) => [mappingSignature(p.definition), p]),
  );
  if (distinct.size === 1) {
    const p = [...distinct.values()][0];
    return {
      definition: cloneMapping(p.definition),
      profileId: p.id,
      profileChoiceRequired: false,
      numberResolved: true,
      dateResolved: true,
    };
  }
  return {
    definition: initialMapping(i),
    profileId: "",
    profileChoiceRequired: distinct.size > 1,
    numberResolved: !!i.formats?.numberFormat,
    dateResolved: !!i.formats?.dateFormat,
  };
}
export function cloneMapping(d: CsvMappingDefinition): CsvMappingDefinition {
  return {
    ...d,
    expectedHeaders: [...d.expectedHeaders],
    columns: { ...d.columns },
    statusMappings: { ...d.statusMappings },
  };
}
export type CsvFieldError = { row: number; field: string; message: string };
export function groupCsvErrors(errors: CsvFieldError[]) {
  const groups = new Map<
    string,
    { field: string; label: string; rows: number[]; messages: string[] }
  >();
  for (const e of errors) {
    let group = groups.get(e.field);
    if (!group) {
      group = {
        field: e.field,
        label: mappingFields.find((f) => f.key === e.field)?.label ?? "Dosya",
        rows: [],
        messages: [],
      };
      groups.set(e.field, group);
    }
    if (e.row > 0 && !group.rows.includes(e.row)) group.rows.push(e.row);
    if (!group.messages.includes(e.message)) group.messages.push(e.message);
  }
  return [...groups.values()];
}
