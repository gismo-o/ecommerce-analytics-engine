import React, { useState } from "react";
import { Text, View, Pressable, StyleSheet } from "react-native";
import { storeTime } from "../storeTime";
import type { ImportSource } from "../../types";

function platformTitle(kind: string) {
  if (kind === "trendyol") return "Trendyol";
  if (kind === "woocommerce") return "WooCommerce";
  if (kind === "ikas") return "ikas";
  if (kind === "hepsiburada") return "Hepsiburada";
  if (kind === "etsy") return "Etsy";
  return "Shopify";
}

export function ImportSourceNotice({ source, timeZone = "UTC" }: { source: ImportSource; timeZone?: string }) {
  const [expanded, setExpanded] = useState(false);
  const history = source.historyStart != null;
  const platform = platformTitle(source.kind);
  const isShopify = source.kind === "shopify";
  return <View style={s.card}>
    <Text style={s.heading}>
      {history ? `${platform} · Kaydedilen satış geçmişin` : `${platform} · Aktarılan siparişler`}
    </Text>
    <Text style={s.body}>{source.shopDomain}</Text>
    <Text style={s.body}>Son güncelleme: {storeTime(source.fetchedAt, timeZone) || "Henüz tamamlanmadı"}</Text>
    <Text style={s.body}>{isShopify
      ? (history
        ? `Geçmiş başlangıcı: ${storeTime(source.historyStart!, timeZone)}. Kaydedilen eski satışların korunur.`
        : "Onayladığında siparişler bu Shopify mağazasının kayıtlı geçmişiyle birleştirilir. Aynı sipariş iki kez eklenmez.")
      : `${platform} API üzerinden çekilen son dönem siparişlerin raporlarına yansıtıldı.`}</Text>
    <Pressable accessibilityRole="button" accessibilityState={{ expanded }} onPress={() => setExpanded(!expanded)} style={s.button}>
      <Text style={s.link}>{expanded ? "Hesaplama ayrıntılarını kapat" : "Nasıl hesaplanıyor?"}</Text>
    </Pressable>
    {expanded && <>
      <Text style={s.body}>Son kontrol aralığı: {storeTime(source.windowStart, timeZone)} – {storeTime(source.windowEnd, timeZone)}.</Text>
      <Text style={s.body}>İadeler sipariş tarihine yazılır. Bu tutar kâr veya nakit akışı değildir.</Text>
      <Text style={s.body}>Mağazanın tüm geçmişi alınmadığı için yeni müşteri ve geri dönüş (cohort) analizi gösterilmez.</Text>
    </>}
  </View>;
}
const s = StyleSheet.create({
  card: { backgroundColor: "#EDF7F4", borderRadius: 14, padding: 16, gap: 8 },
  heading: { color: "#14233C", fontWeight: "700", fontSize: 14 },
  body: { color: "#395F59", fontSize: 13, lineHeight: 21 },
  button: { minHeight: 44, justifyContent: "center" },
  link: { color: "#087F72", fontWeight: "700", fontSize: 13 },
});
