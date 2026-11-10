import React from "react";
import { StyleSheet, Text } from "react-native";
import { ImportCheck, ImportChoice } from "./ImportControls";
import {
  dateOptions,
  mappingFields,
  statusOptions,
  type CsvFieldError,
  type CsvInspection,
  type CsvMappingDefinition,
  type SaleStatus,
  type SalesField,
} from "./types";

const numericFields: SalesField[] = [
  "line_number",
  "quantity",
  "unit_price",
  "discount_amount",
  "refund_amount",
];
const numberOptions = [
  { value: "invariant", label: "1,234.56 — nokta ondalık" },
  { value: "tr-TR", label: "1.234,56 — virgül ondalık" },
];
function dateLabel(format: string, fallback: string, sample: string) {
  if (!format.includes("/")) return fallback;
  const match = /^(\d{2})\/(\d{2})\/(\d{4})/.exec(sample);
  if (!match) return fallback;
  const dayFirst = format.startsWith("dd/");
  const day = Number(match[dayFirst ? 1 : 2]),
    month = Number(match[dayFirst ? 2 : 1]);
  const months = [
    "Ocak",
    "Şubat",
    "Mart",
    "Nisan",
    "Mayıs",
    "Haziran",
    "Temmuz",
    "Ağustos",
    "Eylül",
    "Ekim",
    "Kasım",
    "Aralık",
  ];
  return `${dayFirst ? "Gün önce" : "Ay önce"} — ${day} ${months[month - 1] ?? ""} ${match[3]}`;
}
export function ImportFields({
  definition,
  inspection,
  advanced,
  numberResolved,
  dateResolved,
  rowErrors,
  locked,
  timeZone,
  change,
  column,
  onNumber,
  onDate,
}: {
  definition: CsvMappingDefinition;
  inspection: CsvInspection;
  advanced: boolean;
  numberResolved: boolean;
  dateResolved: boolean;
  rowErrors: CsvFieldError[];
  locked: boolean;
  timeZone: string;
  change: (d: CsvMappingDefinition) => void;
  column: (field: SalesField, header: string) => void;
  onNumber: () => void;
  onDate: () => void;
}) {
  const sourceOptions = [
    { value: "", label: "Sütun seçilmedi" },
    ...inspection.headers.map((h) => ({ value: h, label: h })),
  ];
  const statusHeader = definition.columns.status;
  const statusValues = statusHeader
    ? (inspection.columnValues[statusHeader] ?? [])
    : [];
  const unmappedStatuses = statusValues.filter(
    (v) =>
      !Object.keys(definition.statusMappings).some(
        (k) => k.toLowerCase() === v.toLowerCase(),
      ),
  );
  const showNumber =
    advanced ||
    !numberResolved ||
    rowErrors.some((e) => numericFields.includes(e.field as SalesField));
  const showDate =
    advanced ||
    !dateResolved ||
    rowErrors.some((e) => e.field === "ordered_at");
  const fieldsToShow = mappingFields.filter(
    (field) =>
      advanced ||
      ("required" in field && !definition.columns[field.key]) ||
      (field.key === "line_number" &&
        !definition.columns.line_number &&
        !definition.generateLineNumbers) ||
      (field.key === "discount_amount" &&
        !definition.columns.discount_amount &&
        !definition.assumeZeroDiscounts) ||
      (field.key === "refund_amount" &&
        !definition.columns.refund_amount &&
        !definition.assumeZeroRefunds) ||
      (field.key === "status" &&
        !definition.columns.status &&
        !definition.defaultStatus) ||
      rowErrors.some((e) => e.field === field.key && e.field !== "ordered_at"),
  );
  const dateSample =
    inspection.samples[0]?.[
      inspection.headers.indexOf(definition.columns.ordered_at ?? "")
    ] ?? "";
  return (
    <>
      {!dateResolved && (
        <Text style={s.body}>
          {inspection.formats?.dateCandidates.length &&
          inspection.formats.dateCandidates.length > 1
            ? "Tarihler iki farklı şekilde okunabiliyor. Gün ve ay sırasını bir kez seç."
            : "Dosyanın tarih biçimini seçelim. Bu seçimi sonraki yükleme için hatırlayabiliriz."}
        </Text>
      )}
      {showDate && (
        <>
          <ImportChoice
            label="Tarihleri nasıl okuyalım?"
            value={dateResolved ? definition.dateFormat : ""}
            disabled={locked}
            options={[
              ...(!dateResolved
                ? [{ value: "", label: "Tarih biçimini seç", disabled: true }]
                : []),
              ...dateOptions
                .filter(
                  (o) =>
                    advanced ||
                    !inspection.formats?.dateCandidates.length ||
                    inspection.formats.dateCandidates.includes(o.value),
                )
                .map((o) => ({
                  ...o,
                  label: advanced
                    ? o.label
                    : dateLabel(o.value, o.label, dateSample),
                })),
            ]}
            onChange={(v) => {
              onDate();
              change({ ...definition, dateFormat: v });
            }}
          />
          <Text style={s.small}>
            Dosyadan örnek:{" "}
            {inspection.samples[0]?.[
              inspection.headers.indexOf(definition.columns.ordered_at ?? "")
            ] || "—"}
            . Yerel saatler {timeZone} saatine göre okunur.
          </Text>
        </>
      )}
      {!numberResolved && (
        <Text style={s.body}>
          Sayı biçimini bir kez kontrol edelim. Binlik ayırıcı ve ondalık
          ayırıcı farklı tutarlar oluşturabilir.
        </Text>
      )}
      {showNumber && (
        <ImportChoice
          label="Sayıları nasıl okuyalım?"
          value={numberResolved ? definition.numberFormat : ""}
          disabled={locked}
          options={[
            ...(!numberResolved
              ? [{ value: "", label: "Sayı biçimini seç", disabled: true }]
              : []),
            ...numberOptions,
          ]}
          onChange={(v) => {
            onNumber();
            change({
              ...definition,
              numberFormat: v as CsvMappingDefinition["numberFormat"],
            });
          }}
        />
      )}
      {fieldsToShow.map((field) => (
        <ImportChoice
          key={field.key}
          label={field.label + ("required" in field ? " *" : "")}
          value={definition.columns[field.key] ?? ""}
          disabled={locked}
          options={sourceOptions}
          onChange={(header) => column(field.key, header)}
        />
      ))}
      {!definition.columns.line_number && (
        <ImportCheck
          label="Sipariş satırlarını dosya sırasıyla numaralandır"
          checked={definition.generateLineNumbers}
          disabled={locked}
          onChange={() =>
            change({
              ...definition,
              generateLineNumbers: !definition.generateLineNumbers,
            })
          }
        />
      )}
      {!definition.columns.discount_amount &&
      !definition.columns.refund_amount ? (
        <ImportCheck
          label="Bu dosyada indirim ve iade yok; bu tutarları sıfır kabul et"
          checked={
            definition.assumeZeroDiscounts && definition.assumeZeroRefunds
          }
          disabled={locked}
          onChange={() => {
            const checked = !(
              definition.assumeZeroDiscounts && definition.assumeZeroRefunds
            );
            change({
              ...definition,
              assumeZeroDiscounts: checked,
              assumeZeroRefunds: checked,
            });
          }}
        />
      ) : (
        <>
          {!definition.columns.discount_amount && (
            <ImportCheck
              label="Bu dosyada indirim yok; indirimleri sıfır kabul et"
              checked={definition.assumeZeroDiscounts}
              disabled={locked}
              onChange={() =>
                change({
                  ...definition,
                  assumeZeroDiscounts: !definition.assumeZeroDiscounts,
                })
              }
            />
          )}
          {!definition.columns.refund_amount && (
            <ImportCheck
              label="Bu dosyada iade yok; iadeleri sıfır kabul et"
              checked={definition.assumeZeroRefunds}
              disabled={locked}
              onChange={() =>
                change({
                  ...definition,
                  assumeZeroRefunds: !definition.assumeZeroRefunds,
                })
              }
            />
          )}
        </>
      )}
      {!statusHeader ? (
        <ImportChoice
          label="Bu dosyadaki siparişler"
          value={definition.defaultStatus ?? ""}
          disabled={locked}
          options={[
            { value: "", label: "Ödeme durumunu seç", disabled: true },
            ...statusOptions,
          ]}
          onChange={(v) =>
            change({ ...definition, defaultStatus: v as SaleStatus })
          }
        />
      ) : (
        (advanced || unmappedStatuses.length > 0) && (
          <>
            {unmappedStatuses.length > 0 && (
              <Text style={s.body}>
                Bu ödeme durumunu tanıyamadık. Karşılığını bir kez seç.
              </Text>
            )}
            {(advanced ? statusValues : unmappedStatuses).map((v) => {
              const key =
                Object.keys(definition.statusMappings).find(
                  (k) => k.toLowerCase() === v.toLowerCase(),
                ) ?? v;
              return (
                <ImportChoice
                  key={v}
                  label={`Durum: ${v}`}
                  value={definition.statusMappings[key] ?? ""}
                  disabled={locked}
                  options={[
                    { value: "", label: "Karşılık seç", disabled: true },
                    ...statusOptions,
                  ]}
                  onChange={(value) =>
                    change({
                      ...definition,
                      statusMappings: {
                        ...definition.statusMappings,
                        [key]: value as SaleStatus,
                      },
                    })
                  }
                />
              );
            })}
          </>
        )
      )}
    </>
  );
}
const s = StyleSheet.create({
  body: { color: "#526D80", lineHeight: 22 },
  small: { color: "#647B92", fontSize: 12, lineHeight: 20 },
});
