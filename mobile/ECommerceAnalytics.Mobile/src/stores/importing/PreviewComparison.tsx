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
    <Text style={s.title}>Onaydan sonra ne değişecek?</Text>
    <Text style={s.body}>Net satış: {money(baseline.summary.netSales, false, store.currency)} → {money(preview.netSales, false, store.currency)}</Text>
    <Text style={s.body}>Ödenmiş sipariş: {baseline.summary.invoiceCount} → {preview.paidOrders}</Text>
    <Text style={s.body}>İlk değer etkin raporunun tamamı, ikincisi bu aktarımın toplamı. Kapsadıkları tarihler farklı olabilir.</Text>
  </View>;
}
const s = StyleSheet.create({
  panel: { padding: 12, gap: 5, borderRadius: 10, backgroundColor: "#F1F8F5" },
  title: { color: "#14233C", fontWeight: "700" },
  body: { color: "#39586B", fontSize: 13, lineHeight: 20 },
});
