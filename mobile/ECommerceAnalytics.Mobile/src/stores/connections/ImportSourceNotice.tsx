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
  const updated = storeTime(source.fetchedAt, timeZone) || "Henüz tamamlanmadı";

  return (
    <View style={s.card}>
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ expanded }}
        onPress={() => setExpanded(!expanded)}
        style={s.bar}
      >
        <View style={s.dot} />
        <Text style={s.barText} numberOfLines={1}>
          <Text style={s.platform}>{platform}</Text> · Son güncelleme: {updated}
        </Text>
        <Text style={s.toggle}>{expanded ? "Gizle ▲" : "Ayrıntı ▼"}</Text>
      </Pressable>
      {expanded && (
        <View style={s.details}>
          <Text style={s.body}>Kaynak: {source.shopDomain}</Text>
          {history ? (
            <Text style={s.body}>
              Geçmiş başlangıcı: {storeTime(source.historyStart!, timeZone)}. Kaydedilen eski satışların korunur.
            </Text>
          ) : null}
          <Text style={s.body}>
            Son kontrol aralığı: {storeTime(source.windowStart, timeZone)} – {storeTime(source.windowEnd, timeZone)}.
          </Text>
          <Text style={s.body}>
            İadeler sipariş tarihine yazılır; net satış tutarı kâr veya nakit akışı değildir.
          </Text>
        </View>
      )}
    </View>
  );
}

const s = StyleSheet.create({
  card: {
    backgroundColor: "#EDF7F4",
    borderRadius: 14,
    borderWidth: 1,
    borderColor: "#D4ECE5",
    paddingHorizontal: 14,
    paddingVertical: 10,
    gap: 8,
  },
  bar: { flexDirection: "row", alignItems: "center", gap: 8, minHeight: 28 },
  dot: { width: 8, height: 8, borderRadius: 4, backgroundColor: "#087F72" },
  barText: { flex: 1, fontSize: 12, color: "#2C524C" },
  platform: { fontWeight: "800", color: "#14233C" },
  toggle: { fontSize: 12, fontWeight: "700", color: "#087F72" },
  details: { gap: 4, paddingTop: 6, borderTopWidth: 1, borderTopColor: "#D4ECE5" },
  body: { color: "#395F59", fontSize: 12, lineHeight: 18 },
});
