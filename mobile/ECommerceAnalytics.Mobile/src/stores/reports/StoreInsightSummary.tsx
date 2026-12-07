import React from "react";
import { StyleSheet, Text, View } from "react-native";
import Ionicons from "@expo/vector-icons/Ionicons";
import type { Report } from "../../types";

export function StoreInsightSummary({
  report,
  formatMoney,
}: {
  report: Report;
  formatMoney: (value: number, compact?: boolean) => string;
}) {
  const m = report.summary;
  const activeDays = Math.max(1, report.daily.length);
  const dailyAvg = m.netSales / activeDays;

  const bestDay = report.daily.reduce<(typeof report.daily)[number] | null>(
    (best, d) => (!best || d.netSales > best.netSales ? d : best),
    null,
  );
  const bestProduct = report.products[0] ?? null;
  const bestProductShare =
    bestProduct && m.netSales > 0
      ? Math.min(100, Math.round((bestProduct.netSales / m.netSales) * 100))
      : 0;

  const refundStatus =
    m.creditRate <= 5
      ? { label: "İade oranı iyi", bg: "#E4F5EE", color: "#0B6E5C", icon: "checkmark-circle-outline" as const }
      : m.creditRate <= 15
        ? { label: "İadeleri takip et", bg: "#FFF4E3", color: "#A86117", icon: "alert-circle-outline" as const }
        : { label: "İade oranı yüksek", bg: "#FDECEC", color: "#A73B32", icon: "warning-outline" as const };

  return (
    <View style={s.card}>
      <View style={s.header}>
        <Text style={s.title}>Bu dönemin özeti</Text>
        <View style={[s.badge, { backgroundColor: refundStatus.bg }]}>
          <Ionicons name={refundStatus.icon} size={13} color={refundStatus.color} />
          <Text style={[s.badgeText, { color: refundStatus.color }]}>
            {refundStatus.label} (%{m.creditRate.toLocaleString("tr-TR", { maximumFractionDigits: 1 })})
          </Text>
        </View>
      </View>

      <View style={s.rows}>
        <View style={s.row}>
          <View style={[s.iconBox, { backgroundColor: "#E8F5F1" }]}>
            <Ionicons name="today-outline" size={16} color="#087F72" />
          </View>
          <Text style={s.rowText}>
            Günde ortalama <Text style={s.strong}>{formatMoney(dailyAvg, true)}</Text> net satış yapıyorsun.
          </Text>
        </View>

        {bestDay && bestDay.netSales > 0 ? (
          <View style={s.row}>
            <View style={[s.iconBox, { backgroundColor: "#EDF1FF" }]}>
              <Ionicons name="trending-up-outline" size={16} color="#4A6CF7" />
            </View>
            <Text style={s.rowText}>
              En çok satış yapılan gün{" "}
              <Text style={s.strong}>{bestDay.date.split("-").reverse().join(".")}</Text>{" "}
              ({formatMoney(bestDay.netSales, true)}).
            </Text>
          </View>
        ) : null}

        {bestProduct && bestProduct.netSales > 0 ? (
          <View style={s.row}>
            <View style={[s.iconBox, { backgroundColor: "#FFF3E6" }]}>
              <Ionicons name="star-outline" size={16} color="#BD7B2F" />
            </View>
            <Text style={s.rowText} numberOfLines={2}>
              Yıldız ürün: <Text style={s.strong}>{bestProduct.name}</Text>
              {bestProductShare > 0 ? ` (toplam cironun %${bestProductShare}'i)` : ""}.
            </Text>
          </View>
        ) : null}
      </View>

      <Text style={s.footnote}>
        Net satış, toplam satıştan iadeler düşüldükten sonraki tutardır; kâr anlamına gelmez.
      </Text>
    </View>
  );
}

const s = StyleSheet.create({
  card: {
    backgroundColor: "#FFFFFF",
    borderRadius: 20,
    padding: 18,
    gap: 12,
    borderWidth: 1,
    borderColor: "#E8EDF4",
  },
  header: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    gap: 8,
    flexWrap: "wrap",
  },
  title: { fontSize: 16, fontWeight: "800", color: "#14233C" },
  badge: {
    flexDirection: "row",
    alignItems: "center",
    gap: 4,
    paddingHorizontal: 10,
    paddingVertical: 4,
    borderRadius: 999,
  },
  badgeText: { fontSize: 11, fontWeight: "700" },
  rows: { gap: 10 },
  row: { flexDirection: "row", alignItems: "center", gap: 10 },
  iconBox: {
    width: 30,
    height: 30,
    borderRadius: 9,
    alignItems: "center",
    justifyContent: "center",
  },
  rowText: { flex: 1, fontSize: 13, lineHeight: 19, color: "#32445A" },
  strong: { fontWeight: "800", color: "#14233C" },
  footnote: { fontSize: 11, color: "#718198", lineHeight: 16, paddingTop: 2 },
});
