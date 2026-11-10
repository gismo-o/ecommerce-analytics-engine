import React from "react";
import { Text, View, StyleSheet } from "react-native";
import type { ImportSource } from "../../types";
export function ImportSourceNotice({ source, timeZone = "UTC" }: { source: ImportSource; timeZone?: string }) {
  const format = (value: string) => new Date(value).toLocaleString("tr-TR", { timeZone });
  return <View style={s.card}>
    <Text style={s.heading}>Shopify · Son 30 günlük siparişler</Text>
    <Text style={s.body}>{source.shopDomain} · {timeZone}</Text>
    <Text style={s.body}>{format(source.windowStart)} – {format(source.windowEnd)} (bitiş hariç)</Text>
    {source.fetchedAt ? <Text style={s.body}>Alınma zamanı: {format(source.fetchedAt)}</Text> : null}
    <Text style={s.body}>Bu dönem içinde oluşturulan siparişler ve onlara ait doğrulanmış ürün iadeleri kullanılır. Tüm mağaza geçmişi değildir; canlı olarak güncellenmez.</Text>
    <Text style={s.body}>İadeler sipariş tarihine yazılır. Kargo ve vergi ürün satışına katılmaz. İlk alışveriş geçmişi eksik olduğu için yeni müşteri ve geri dönüş analizi gösterilmez.</Text>
  </View>;
}
const s = StyleSheet.create({
  card: { backgroundColor: "#EDF7F4", borderRadius: 14, padding: 16, gap: 8 },
  heading: { color: "#14233C", fontWeight: "700", fontSize: 14 },
  body: { color: "#52756F", fontSize: 12, lineHeight: 20 },
});
