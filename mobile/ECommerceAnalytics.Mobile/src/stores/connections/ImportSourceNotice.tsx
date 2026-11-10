import React from "react";
import { Text, View, StyleSheet } from "react-native";
import { storeTime } from "../storeTime";
import type { ImportSource } from "../../types";
export function ImportSourceNotice({ source, timeZone = "UTC" }: { source: ImportSource; timeZone?: string }) {
  const fetched = storeTime(source.fetchedAt, timeZone);
  return <View style={s.card}>
    <Text style={s.heading}>Shopify · Son 30 günlük siparişler</Text>
    <Text style={s.body}>{source.shopDomain} · {timeZone}</Text>
    <Text style={s.body}>Aktarım aralığı: {storeTime(source.windowStart, timeZone)} – {storeTime(source.windowEnd, timeZone)} (bitiş hariç)</Text>
    {fetched ? <Text style={s.body}>Shopify’dan alınma: {fetched}</Text> : null}
    <Text style={s.body}>Rapor, aktarım aralığında oluşturulan siparişleri ve bu siparişlerin doğrulanmış ürün iadelerini kapsar.</Text>
    <Text style={s.body}>İadeler sipariş tarihine yazılır. Kargo ve vergi ürün satışına katılmaz. İlk alışveriş geçmişi eksik olduğu için yeni müşteri ve geri dönüş analizi gösterilmez.</Text>
  </View>;
}
const s = StyleSheet.create({
  card: { backgroundColor: "#EDF7F4", borderRadius: 14, padding: 16, gap: 8 },
  heading: { color: "#14233C", fontWeight: "700", fontSize: 14 },
  body: { color: "#52756F", fontSize: 12, lineHeight: 20 },
});
