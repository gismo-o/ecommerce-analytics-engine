import { LiveUpdatesPanel } from "./LiveUpdatesPanel";
import React, { useEffect, useRef, useState } from "react";
import { Pressable, StyleSheet, Text, View } from "react-native";
import { storeTime } from "../storeTime";
import type { AutomaticRefreshState } from "../client";

export function AutomaticRefreshPanel({ state, timeZone, disabled, onChange, onLiveChange }: {
  state: AutomaticRefreshState;
  timeZone: string;
  disabled: boolean;
  onChange: (enabled: boolean) => Promise<void>;
  onLiveChange?: (enabled: boolean) => Promise<void>;
}) {
  const [confirm, setConfirm] = useState(false);
  const [error, setError] = useState("");
  const running = useRef(false);
  useEffect(() => { setError(""); setConfirm(false); }, [state.enabled]);
  async function change(enabled: boolean) {
    if (disabled || running.current) return;
    running.current = true;
    setError("");
    try { await onChange(enabled); setConfirm(false); }
    catch (e) { setError((e as Error).message); }
    finally { running.current = false; }
  }
  function action(label: string, work: () => void) {
    return <Pressable accessibilityRole="button" accessibilityState={{ disabled }} disabled={disabled}
      onPress={work} style={[s.button, disabled && { opacity: 0.5 }]}><Text style={s.link}>{label}</Text></Pressable>;
  }
  const next = storeTime(state.nextRunAt, timeZone);
  const last = storeTime(state.lastSucceededAt, timeZone);
  return <View style={s.panel}>
    <Text style={s.title}>Otomatik güncelleme {state.enabled ? "açık" : "kapalı"}</Text>
    {state.enabled ? <>
      <Text style={s.body}>Son 60 gündeki siparişler yaklaşık saatte bir kontrol edilir. Kaydedilen eski satışlar korunur. Uygulamayı açık tutman gerekmez.</Text>
      <Text style={s.body}>{state.activeJobId ? "Yeni siparişler kontrol ediliyor. Son başarılı raporların kullanılabilir." : next ? `Sonraki kontrol: ${next} (${timeZone})` : "Sonraki kontrol hazırlanıyor."}</Text>
      {action("Otomatik güncellemeyi kapat", () => void change(false))}
    </> : state.canEnable ? <>
      <Text style={s.body}>Her seferinde sipariş alıp onaylaman gerekmesin. Açarsan doğrulanan raporlar sunucuda yenilenir.</Text>
      {confirm ? <>
        <Text style={s.body}>Siparişlerin kayıtlı Shopify geçmişiyle birleştirilir; aynı sipariş iki kez eklenmez. Henüz alınmamış geçmiş tamamlanmış sayılmaz. Mevcut izinle 60 günden eski siparişlerdeki yeni değişiklikler kontrol edilemez. Hatalı aktarım raporlarını değiştirmez. Başka dosya veya elle aktarım yayımlarsan otomatik güncelleme durur.</Text>
        {action("Onayla ve otomatiği aç", () => void change(true))}
        {action("Vazgeç", () => setConfirm(false))}
      </> : action("Raporları otomatik güncelle", () => setConfirm(true))}
    </> : <Text style={s.body}>Önce Shopify'dan ilk raporunu alıp onayla. Sonra otomatik güncellemeyi açabilirsin.</Text>}
    {last ? <Text style={s.body}>Son otomatik güncelleme: {last} ({timeZone})</Text> : null}
    {state.enabled && state.liveUpdates && onLiveChange ? <LiveUpdatesPanel state={state.liveUpdates} disabled={disabled} timeZone={timeZone} onChange={onLiveChange} /> : null}
    {state.message ? <Text style={s.body}>{state.message}</Text> : null}
    {error ? <Text style={s.error} accessibilityRole="alert">{error}</Text> : null}
  </View>;
}
const s = StyleSheet.create({
  panel: { gap: 8, padding: 14, borderRadius: 14, backgroundColor: "#F1F8F5" },
  title: { color: "#14233C", fontWeight: "700", fontSize: 15 },
  body: { color: "#56738D", fontSize: 13, lineHeight: 22 },
  button: { minHeight: 44, paddingVertical: 12, justifyContent: "center" },
  link: { color: "#087F72", fontWeight: "700", lineHeight: 22 },
  error: { color: "#B33D2D", lineHeight: 22 },
});

