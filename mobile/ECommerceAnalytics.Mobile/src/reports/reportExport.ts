import { monthName } from "../data";
import type { Report } from "../types";

export type PeriodDelta = {
  percent: number;
  positive: boolean;
  label: string;
  formatted: string;
};

/**
 * Seçili dönem için önceki dönemle (veya dönem içi son/önceki pencereyle) net satış % değişimini hesaplar.
 */
export function computePeriodDelta(
  report: Report,
  previousReport?: Report | null,
): PeriodDelta | null {
  if (previousReport && previousReport.summary.netSales > 0) {
    const prev = previousReport.summary.netSales;
    const pct = ((report.summary.netSales - prev) / prev) * 100;
    const rounded = Math.round(pct * 10) / 10;
    const sign = rounded > 0 ? "+" : "";
    const prevLabel =
      previousReport.period === "all"
        ? "Önceki döneme göre"
        : `${monthName(previousReport.period)} dönemine göre`;
    return {
      percent: rounded,
      positive: rounded >= 0,
      label: prevLabel,
      formatted: `${sign}%${Math.abs(rounded).toLocaleString("tr-TR", {
        minimumFractionDigits: 1,
        maximumFractionDigits: 1,
      })}`.replace("+%", "+%").replace(/^%/, rounded < 0 ? "-%" : "%"),
    };
  }

  // Önceki dönem raporu yoksa dönem içi son pencereyi bir önceki eşit pencereyle kıyasla.
  const days = report.daily;
  if (days.length < 14) return null;
  const windowSize = Math.min(30, Math.floor(days.length / 2));
  const recentSum = days
    .slice(days.length - windowSize)
    .reduce((acc, d) => acc + d.netSales, 0);
  const priorSum = days
    .slice(days.length - windowSize * 2, days.length - windowSize)
    .reduce((acc, d) => acc + d.netSales, 0);
  if (priorSum <= 0) return null;

  const pct = ((recentSum - priorSum) / priorSum) * 100;
  const rounded = Math.round(pct * 10) / 10;
  const absText = Math.abs(rounded).toLocaleString("tr-TR", {
    minimumFractionDigits: 1,
    maximumFractionDigits: 1,
  });
  return {
    percent: rounded,
    positive: rounded >= 0,
    label: `Önceki ${windowSize} güne göre`,
    formatted: `${rounded > 0 ? "+" : rounded < 0 ? "-" : ""}%${absText}`,
  };
}

function escapeCsvCell(value: string | number | null | undefined): string {
  const raw = value == null ? "" : String(value);
  // Excel CSV formula injection koruması (=, +, -, @ ile başlayan metinleri etkisizleştir).
  const safe = /^[=+\-@\t\r]/.test(raw) ? `'${raw}` : raw;
  if (safe.includes(";") || safe.includes('"') || safe.includes("\n")) {
    return `"${safe.replace(/"/g, '""')}"`;
  }
  return safe;
}

function formatNumber(n: number): string {
  return n.toFixed(2).replace(".", ",");
}

/**
 * Türkçe Excel uyumlu (UTF-8 BOM + noktalı virgül ayırıcılı) rapor CSV içeriği üretir.
 */
export function buildReportCsv(report: Report, periodTitle?: string): string {
  const title =
    periodTitle ??
    (report.period === "all" ? "Tüm dönem" : monthName(report.period));
  const m = report.summary;
  const lines: string[] = [
    ["Rapor", title].map(escapeCsvCell).join(";"),
    ["Para Birimi", report.currency].map(escapeCsvCell).join(";"),
    "",
    ["Metrik", "Değer"].map(escapeCsvCell).join(";"),
    ["Kasaya Giren Net Satış", formatNumber(m.netSales)].map(escapeCsvCell).join(";"),
    ["Toplam Satış", formatNumber(m.grossSales)].map(escapeCsvCell).join(";"),
    ["İptal / İade", formatNumber(m.credits)].map(escapeCsvCell).join(";"),
    ["Sipariş / Fatura Sayısı", m.invoiceCount].map(escapeCsvCell).join(";"),
    ["Müşteri Sayısı", m.customerCount].map(escapeCsvCell).join(";"),
    ["Satılan Ürün Adedi", m.unitsSold].map(escapeCsvCell).join(";"),
    ["Ortalama Sipariş", formatNumber(m.averageInvoice)].map(escapeCsvCell).join(";"),
    "",
    ["En Çok Satan Ürünler (İlk 25)", "SKU", "Satılan Adet", "Net Satış"]
      .map(escapeCsvCell)
      .join(";"),
    ...report.products.slice(0, 25).map((p) =>
      [p.name, p.sku, p.unitsSold, formatNumber(p.netSales)]
        .map(escapeCsvCell)
        .join(";"),
    ),
    "",
    ["Tarih", "Günlük Net Satış"].map(escapeCsvCell).join(";"),
    ...report.daily.map((d) =>
      [d.date, formatNumber(d.netSales)].map(escapeCsvCell).join(";"),
    ),
  ];

  return "\uFEFF" + lines.join("\r\n");
}

export function downloadReportCsv(report: Report, periodTitle?: string): boolean {
  if (typeof window === "undefined" || typeof document === "undefined") return false;
  const csv = buildReportCsv(report, periodTitle);
  const blob = new Blob([csv], { type: "text/csv;charset=utf-8;" });
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement("a");
  anchor.href = url;
  anchor.download = `commerce-rapor-${report.period}.csv`;
  document.body.appendChild(anchor);
  anchor.click();
  document.body.removeChild(anchor);
  setTimeout(() => URL.revokeObjectURL(url), 1000);
  return true;
}

export function printReportSummary(report: Report, periodTitle?: string): boolean {
  if (typeof window === "undefined") return false;
  const title =
    periodTitle ??
    (report.period === "all" ? "Tüm dönem" : monthName(report.period));
  const m = report.summary;
  const fmt = (n: number) =>
    `${n.toLocaleString("tr-TR", { minimumFractionDigits: 2, maximumFractionDigits: 2 })} ${report.currency}`;
  const esc = (s: string) =>
    s.replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;");

  const rowsHtml = report.products
    .slice(0, 15)
    .map(
      (p, idx) =>
        `<tr><td>${idx + 1}</td><td>${esc(p.name)}</td><td>${p.unitsSold.toLocaleString("tr-TR")}</td><td style="text-align:right">${esc(fmt(p.netSales))}</td></tr>`,
    )
    .join("");

  const html = `<!doctype html><html lang="tr"><head><meta charset="utf-8"><title>Commerce Analytics — ${esc(title)}</title>
  <style>
    body{font-family:system-ui,-apple-system,Segoe UI,sans-serif;color:#14233C;padding:28px;max-width:760px;margin:0 auto;}
    h1{margin:0 0 4px;font-size:22px;} .sub{color:#5A6D82;margin:0 0 20px;font-size:13px;}
    .grid{display:grid;grid-template-columns:repeat(3,1fr);gap:12px;margin-bottom:22px;}
    .box{border:1px solid #DFE7F0;border-radius:10px;padding:12px;} .lbl{font-size:11px;color:#5A6D82;text-transform:uppercase;}
    .val{font-size:18px;font-weight:700;margin-top:4px;}
    table{width:100%;border-collapse:collapse;font-size:13px;} th,td{padding:8px 6px;border-bottom:1px solid #E8EDF4;text-align:left;}
    th{color:#5A6D82;font-size:11px;text-transform:uppercase;}
    @media print{body{padding:0;}}
  </style></head><body>
  <h1>Commerce Analytics — Satış Özeti</h1>
  <p class="sub">Dönem: ${esc(title)} · Para birimi: ${esc(report.currency)}</p>
  <div class="grid">
    <div class="box"><div class="lbl">Net Satış</div><div class="val">${esc(fmt(m.netSales))}</div></div>
    <div class="box"><div class="lbl">Toplam Satış</div><div class="val">${esc(fmt(m.grossSales))}</div></div>
    <div class="box"><div class="lbl">İptal / İade</div><div class="val">${esc(fmt(m.credits))}</div></div>
    <div class="box"><div class="lbl">Sipariş / Fatura</div><div class="val">${m.invoiceCount.toLocaleString("tr-TR")}</div></div>
    <div class="box"><div class="lbl">Müşteri</div><div class="val">${m.customerCount.toLocaleString("tr-TR")}</div></div>
    <div class="box"><div class="lbl">Ortalama Tutar</div><div class="val">${esc(fmt(m.averageInvoice))}</div></div>
  </div>
  <h2 style="font-size:15px;margin:0 0 8px;">En Çok Kazandıran Ürünler (İlk 15)</h2>
  <table><thead><tr><th>#</th><th>Ürün</th><th>Adet</th><th style="text-align:right">Net Satış</th></tr></thead><tbody>${rowsHtml}</tbody></table>
  </body></html>`;

  const popup = window.open("", "_blank", "width=840,height=720");
  if (!popup) {
    window.print();
    return true;
  }
  popup.document.open();
  popup.document.write(html);
  popup.document.close();
  popup.focus();
  setTimeout(() => popup.print(), 200);
  return true;
}
