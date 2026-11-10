import test from "node:test";
import assert from "node:assert/strict";
import { storeTime } from "../src/stores/storeTime";

test("mağaza saati tarih değişimini ve yaz saatini izler", () => {
  assert.match(storeTime("2026-11-10T22:30:00Z", "Europe/Istanbul")!, /11\.11\.2026.*01:30/);
  assert.match(storeTime("2026-07-11T10:00:00+03:00", "Europe/London")!, /11\.07\.2026.*08:00/);
});

test("belirsiz veya eksik yayımlanma saati gösterilmez", () => {
  for (const value of [null, undefined, "", "geçersiz", "2026-11-10T12:00:00"])
    assert.equal(storeTime(value, "Europe/Istanbul"), null);
});
