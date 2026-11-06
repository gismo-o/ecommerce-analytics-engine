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

test("tanınan dosya için biçimler hazırdır ve kullanıcıdan eşleme istenmez", async () => {
  const { prepareImport, mappingProblems } =
    await import("../src/stores/importing/types");
  const i = completeInspection();
  const plan = prepareImport(i, []);
  assert.equal(plan.numberResolved, true);
  assert.equal(plan.dateResolved, true);
  assert.equal(plan.profileChoiceRequired, false);
  assert.deepEqual(mappingProblems(plan.definition, i), []);
});
test("belirsiz gün ve ay sırası yeni dosyada seçimsiz geçilemez; onaylı düzen yeniden kullanılabilir", async () => {
  const { prepareImport } = await import("../src/stores/importing/types");
  const i = completeInspection();
  i.formats = {
    ...i.formats!,
    dateFormat: null,
    dateCandidates: ["dd/MM/yyyy", "MM/dd/yyyy"],
  };
  assert.equal(prepareImport(i, []).dateResolved, false);
  const d = { ...initialMapping(i), dateFormat: "dd/MM/yyyy" };
  assert.equal(prepareImport(i, [profile("known", d)]).profileId, "known");
});
test("aynı başlıklarda farklı fiyat eşlemeleri varsa ilk profil sessizce seçilmez", async () => {
  const { prepareImport } = await import("../src/stores/importing/types");
  const i = completeInspection();
  i.headers.push("other_price");
  const d = initialMapping(i),
    alternative = {
      ...d,
      columns: { ...d.columns, unit_price: "other_price" },
    };
  const profiles = [profile("first", d), profile("second", alternative)];
  assert.equal(prepareImport(i, profiles).profileChoiceRequired, true);
  assert.equal(
    prepareImport(i, profiles, "second").definition.columns.unit_price,
    "other_price",
  );
});
test("sayı biçimi değiştiğinde eski dosya düzeni yerine dosyanın tamamından bulunan biçim kullanılır", async () => {
  const { prepareImport } = await import("../src/stores/importing/types");
  const i = completeInspection(),
    old = profile("old", initialMapping(i));
  i.formats = {
    ...i.formats!,
    numberFormat: "tr-TR",
    numberCandidates: ["tr-TR"],
  };
  const plan = prepareImport(i, [old]);
  assert.equal(plan.profileId, "");
  assert.equal(plan.definition.numberFormat, "tr-TR");
});
test("tekrarlayan satır hataları alan başına tek özet olur ve satırlar iki kez sayılmaz", async () => {
  const { groupCsvErrors } = await import("../src/stores/importing/types");
  const errors = Array.from({ length: 8 }, (_, n) => [
    { row: n + 2, field: "ordered_at", message: "Tarih okunamadı" },
    { row: n + 2, field: "ordered_at", message: "Yıl geçersiz" },
  ]).flat();
  const groups = groupCsvErrors(errors);
  assert.equal(groups.length, 1);
  assert.equal(groups[0].rows.length, 8);
  assert.equal(groups[0].messages.length, 2);
});
test("yayımlama isteği yalnızca hatırlama tercihini taşır; eşleme sunucudaki önizlemeden alınır", async () => {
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
  await c.confirm({ id: "store" } as Store, "preview", true);
  assert.deepEqual(received, { rememberMapping: true });
  await c.confirm({ id: "store" } as Store, "preview");
  assert.deepEqual(received, { rememberMapping: false });
});
function completeInspection(): CsvInspection {
  const headers = [
    "order_number",
    "line_number",
    "ordered_at",
    "customer_code",
    "sku",
    "product_name",
    "quantity",
    "unit_price",
    "discount_amount",
    "status",
    "refund_amount",
  ];
  return {
    headers,
    samples: [],
    rowCount: 8,
    delimiter: "comma",
    suggestedColumns: Object.fromEntries(headers.map((h) => [h, h])),
    columnValues: { status: ["paid", "pending", "cancelled"] },
    formats: {
      numberCandidates: ["invariant"],
      dateCandidates: ["iso"],
      numberFormat: "invariant",
      dateFormat: "iso",
    },
  };
}
function profile(id: string, definition: ReturnType<typeof initialMapping>) {
  return { id, name: id, definition, createdAt: "2026-11-06T00:00:00Z" };
}
