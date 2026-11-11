import React, { useEffect, useState } from "react";
import { StyleSheet, Text, View } from "react-native";
import { money } from "../../data";
import type { Report } from "../../types";
import { ApiError, type Preview, type Store, type StoreClient } from "../client";

type Props = {
  client: StoreClient;
  store: Store;
  preview: Preview;
  report: Report | null;
  onStale: (id: string) => void;
  onSessionExpired: () => void;
};

export function PreviewComparison({ client, store, preview, report, onSessionExpired, onStale }: Props) {
  const cached = report?.period === "all" && report.storeId === store.id &&
    report.currency === store.currency && report.snapshotVersion === preview.baseVersion ? report : null;
  const [loaded, setLoaded] = useState<Report | null>(null);
  const [message, setMessage] = useState("");
  useEffect(() => {
    if (cached) return;
    let active = true;
    client.report(store, "all").then(result => {
      if (!active) return;
      if (result.snapshotVersion === preview.baseVersion) setLoaded(result);
      else if (result.snapshotVersion !== undefined && result.snapshotVersion > preview.baseVersion) onStale(preview.id);
      else setMessage("Bu rapor sürümüyle karşılaştırma yapılamıyor.");
    }).catch(error => {
      if (!active) return;
      if (error instanceof ApiError && error.status === 401) onSessionExpired();
      else setMessage("Etkin rapor okunamadığı için karşılaştırma gösterilemiyor.");
    });
    return () => { active = false; };
  }, [client, store, preview.baseVersion, cached, onSessionExpired, onStale, preview.id]);

  const baseline = cached ?? loaded;
  if (!baseline) return <Text style={s.body}>{message || "Etkin raporla karşılaştırılıyor…"}</Text>;
  return <View style={s.panel}>
    <Text style={s.title}>{preview.source ? "Bu güncellemede kontrol edilen satışlar" : "Onaydan sonra ne değişecek?"}</Text>
    <Text style={s.body}>{preview.source ? "Kontrol edilen siparişlerde iadeler sonrası satış" : "Yeni raporda net satış"}: {money(preview.netSales, false, store.currency)}</Text>
    <Text style={s.body}>Mevcut raporun net satışı: {money(baseline.summary.netSales, false, store.currency)}</Text>
    <Text style={s.body}>Bu aktarımda ödeme alınan sipariş: {preview.paidOrders}</Text>
    <Text style={s.body}>{preview.source ? "Bu tutarı mevcut rapora ekleme. Aynı siparişler güncellenir, daha eski kayıtlar korunur. CSV verileri Shopify ile toplanmaz." : "Kapsanan tarihler farklı olabilir. Onaydan sonra rapor bu dosyanın tamamını gösterir."}</Text>
  </View>;
}
const s = StyleSheet.create({
  panel: { padding: 12, gap: 5, borderRadius: 10, backgroundColor: "#F1F8F5" },
  title: { color: "#14233C", fontWeight: "700" },
  body: { color: "#39586B", fontSize: 13, lineHeight: 20 },
});

