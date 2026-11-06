import test from "node:test";
import assert from "node:assert/strict";
import { fromByteArray } from "base64-js";
import { StoreClient, type Store } from "../src/stores/client";
import {
  compatibleProfile,
  initialMapping,
  mappingProblems,
  suggestStatuses,
  type CsvInspection,
} from "../src/stores/importing/types";
const inspection: CsvInspection = {
  headers: ["Sipariş no", "Tarih", "SKU", "Ürün", "Adet", "Fiyat", "Durum"],
  samples: [],
  rowCount: 2,
  delimiter: "semicolon",
  suggestedColumns: {
    order_number: "Sipariş no",
    ordered_at: "Tarih",
    sku: "SKU",
    product_name: "Ürün",
    quantity: "Adet",
    unit_price: "Fiyat",
    status: "Durum",
  },
  columnValues: { Durum: ["Ödendi", "İptal"] },
};
test("eksik tutarlar ve satır numarası açık onay ister", () => {
  const d = initialMapping(inspection);
  assert.deepEqual(mappingProblems(d, inspection), [
    "Satır numarası seçimi",
    "İndirim seçimi",
    "İade seçimi",
  ]);
  assert.deepEqual(
    mappingProblems(
      {
        ...d,
        generateLineNumbers: true,
        assumeZeroDiscounts: true,
        assumeZeroRefunds: true,
      },
      inspection,
    ),
    [],
  );
  assert.equal(d.defaultStatus, null);
});
test("profil başlık sırasından bağımsızdır ve başka şema için seçilemez", () => {
  const d = initialMapping(inspection);
  assert.equal(
    compatibleProfile(d, {
      ...inspection,
      headers: [...inspection.headers].reverse(),
    }),
    true,
  );
  assert.equal(
    compatibleProfile(d, { ...inspection, delimiter: "comma" }),
    false,
  );
  assert.equal(
    compatibleProfile(d, {
      ...inspection,
      headers: inspection.headers.slice(1),
    }),
    false,
  );
});
test("bilinmeyen durum otomatik ödenmiş sayılmaz ve prototip alanları kabul edilmez", () => {
  assert.deepEqual(
    suggestStatuses([
      "PAID",
      "Paid",
      "Bekliyor",
      "İptal",
      "other",
      "__proto__",
    ]),
    { PAID: "paid", Bekliyor: "pending", İptal: "cancelled" },
  );
  const i = { ...inspection, columnValues: { Durum: ["teslim edildi"] } };
  assert.ok(
    mappingProblems(initialMapping(i), i).includes(
      "Dosyadaki durumların karşılıkları",
    ),
  );
});
test("CSV ham baytları JSON aktarımında bozulmaz ve büyük içerik kodlanır", async () => {
  const bytes = Uint8Array.from({ length: 200_000 }, (_, i) => i % 256);
  const d = initialMapping(inspection);
  let received: unknown;
  const vault = {
    read: async () => null,
    write: async () => {},
    clear: async () => {},
  };
  const c = new StoreClient(
    "https://api.example.test",
    false,
    vault,
    async (_url, init) => {
      received = JSON.parse(init!.body as string);
      return new Response("{}", {
        headers: { "Content-Type": "application/json" },
      });
    },
  );
  await c.previewMapped({ id: "store-a" } as Store, bytes, d);
  assert.equal(
    (received as { contentBase64: string }).contentBase64,
    fromByteArray(bytes),
  );
  assert.deepEqual(
    Buffer.from(
      (received as { contentBase64: string }).contentBase64,
      "base64",
    ),
    Buffer.from(bytes),
  );
});
