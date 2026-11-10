import test from "node:test";
import assert from "node:assert/strict";
import snapshots from "../src/data/snapshots.json";
import { normalizeApiUrl, validateReport } from "../src/data";

test("bundled reports preserve the GBP source and gross-minus-credit identity", () => {
  assert.equal(snapshots.metadata.sourceRows, 541909);
  assert.equal(snapshots.metadata.currency, "GBP");
  const classified = Object.values(snapshots.metadata.classifications).reduce(
    (sum, n) => sum + n,
    0,
  );
  assert.equal(classified, 541909);
  for (const [period, report] of Object.entries(snapshots.reports)) {
    validateReport(report, period);
    assert.ok(
      Math.abs(
        report.summary.grossSales -
          report.summary.credits -
          report.summary.netSales,
      ) < 0.005,
    );
    assert.ok(
      Math.abs(
        report.daily.reduce((sum, d) => sum + d.netSales, 0) -
          report.summary.netSales,
      ) < 0.005,
    );
  }
});

test("December is partial and dates remain in the historical source period", () => {
  assert.equal(snapshots.reports["2011-12"].endDate, "2011-12-10");
  assert.equal(snapshots.reports["2011-12"].daily.length, 9);
  assert.equal(snapshots.reports.all.daily[0].date, "2010-12-01");
});

test("cohort future cells stay unavailable instead of becoming zero", () => {
  const december = snapshots.reports.all.cohorts.find(
    (c) => c.month === "2011-12-01",
  );
  assert.ok(december);
  assert.equal(december.cells[0]?.rate, 100);
  assert.equal(december.cells[1], null);
});

test("private development URLs and HTTPS work; public HTTP and embedded credentials do not", () => {
  assert.equal(
    normalizeApiUrl(" http://192.168.1.10:5156/ "),
    "http://192.168.1.10:5156",
  );
  assert.equal(
    normalizeApiUrl("https://api.example.com"),
    "https://api.example.com",
  );
  for (const url of [
    "http://example.com",
    "https://user:pass@example.com",
    "https://example.com/path",
    "https://example.com?key=secret",
  ])
    assert.throws(() => normalizeApiUrl(url));
});

test("a TRY, wrong-period or malformed response is rejected rather than labelled as a retail report", () => {
  assert.throws(() =>
    validateReport({ ...snapshots.reports.all, currency: "TRY" }, "all"),
  );
  assert.throws(() => validateReport(snapshots.reports.all, "2011-01"));
  assert.throws(() => validateReport(null, "all"));
});
