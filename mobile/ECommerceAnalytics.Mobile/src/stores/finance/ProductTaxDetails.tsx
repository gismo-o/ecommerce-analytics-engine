import React, { useState } from "react";
import { Pressable, StyleSheet, Text, View } from "react-native";
import type { ProductTaxSummary } from "../../types";

export function ProductTaxDetails({ taxes, formatMoney }: {
  taxes: ProductTaxSummary;
  formatMoney: (value: number) => string;
}) {
  const [expanded, setExpanded] = useState(false);
  return (
    <View style={s.card}>
      <Pressable accessibilityRole="button" accessibilityState={{ expanded }} aria-expanded={expanded}
        onPress={() => setExpanded(!expanded)} style={s.button}>
        <Text style={s.heading}>Vergi ayrıntıları {expanded ? "−" : "+"}</Text>
        <Text style={s.caption}>Ürün satışı vergi hariçtir.</Text>
      </Pressable>
      {expanded ? <View style={s.details}>
        {[["Satışlardaki ürün vergisi", taxes.salesTax], ["İade edilen ürün vergisi", taxes.refundedTax], ["Kalan ürün vergisi", taxes.netTax]].map(([label, amount]) => (
          <View style={s.row} key={String(label)}>
            <Text style={s.label}>{label}</Text><Text style={s.value}>{formatMoney(Number(amount))}</Text>
          </View>
        ))}
        <Text style={s.caption}>Kargo vergisi bu tutarlara dahil değildir.</Text>
      </View> : null}
    </View>
  );
}
const s = StyleSheet.create({
  card: { backgroundColor: "#F2F8F6", borderRadius: 14, padding: 14 },
  button: { minHeight: 44, gap: 5, justifyContent: "center" },
  heading: { color: "#087F72", fontSize: 13, fontWeight: "700" },
  caption: { color: "#627B95", fontSize: 12, lineHeight: 20 },
  details: { gap: 12, paddingTop: 14 },
  row: { flexDirection: "row", justifyContent: "space-between", gap: 12 },
  label: { flex: 1, color: "#627B95", fontSize: 12, lineHeight: 20 },
  value: { color: "#14233C", fontSize: 12, fontWeight: "600", lineHeight: 20 },
});
