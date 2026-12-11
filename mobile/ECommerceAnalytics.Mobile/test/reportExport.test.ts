import test from "node:test";
import assert from "node:assert/strict";
import { buildReportCsv, computePeriodDelta } from "../src/reports/reportExport";
import type { Report } from "../src/types";

function makeReport(period: string, netSales: number, dailyValues: number[] = []): Report {
  return {
    period,
    startDate: "2026-11-01",
    endDate: "2026-11-30",
    rulesVersion: "v1",
    dateBasis: "store",
    currency: "TRY",
    summary: {
      netSales,
      grossSales: netSales + 50,
      credits: 50,
      creditRate: 5,
      invoiceCount: 10,
      customerCount: 8,
      unitsSold: 25,
      averageInvoice: netSales / 10,
      anonymousSaleLines: 0,
    },
    daily: dailyValues.map((v, i) => ({
      date: `2026-11-${String(i + 1).padStart(2, "0")}`,
      netSales: v,
      grossSales: v,
    })),
    products: [
      {
        sku: "SKU-1",
        name: "=CMD() Tehlikeli Ürün",
        unitsSold: 5,
        creditedUnits: 0,
        netSales: 500,
      },
    ],
    customers: [],
    segments: [],
    cohorts: [],
    countries: [],
  };
}

test("computePeriodDelta compares explicit previous month report accurately", () => {
  const prev = makeReport("2026-10", 1000);
  const curr = makeReport("2026-11", 1250);
  const delta = computePeriodDelta(curr, prev);
  assert.ok(delta);
  assert.equal(delta.positive, true);
  assert.equal(delta.percent, 25);
  assert.match(delta.formatted, /^\+%25/);
  assert.match(delta.label, /Ekim 2026/);
});

test("computePeriodDelta falls back to recent vs prior daily window when no previous report", () => {
  // 14 gün: ilk 7 gün 100'er (700), son 7 gün 80'er (560) -> -%20
  const days = [...Array(7).fill(100), ...Array(7).fill(80)];
  const report = makeReport("all", 1260, days);
  const delta = computePeriodDelta(report, null);
  assert.ok(delta);
  assert.equal(delta.positive, false);
  assert.equal(delta.percent, -20);
  assert.match(delta.formatted, /^-%20/);
  assert.match(delta.label, /Önceki 7 güne göre/);
});

test("buildReportCsv includes UTF-8 BOM, Turkish headers and neutralizes formula injection", () => {
  const report = makeReport("2026-11", 1500, [500, 1000]);
  const csv = buildReportCsv(report, "Kasım 2026");
  assert.ok(csv.startsWith("\uFEFF"), "Excel için UTF-8 BOM bulunmalı");
  assert.ok(csv.includes("Kasaya Giren Net Satış;1500,00"));
  assert.ok(csv.includes("'=CMD() Tehlikeli Ürün"), "Formula injection tek tırnakla etkisizleştirilmeli");
});
