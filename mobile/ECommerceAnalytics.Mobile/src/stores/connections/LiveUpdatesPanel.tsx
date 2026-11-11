import React, { useEffect, useRef, useState } from "react";
import { Pressable, StyleSheet, Text, View } from "react-native";
import { storeTime } from "../storeTime";
import type { LiveUpdatesState } from "../client";

export function LiveUpdatesPanel({ state, disabled, timeZone, onChange }: {
  state: LiveUpdatesState;
  disabled: boolean;
  timeZone: string;
  onChange: (enabled: boolean) => Promise<void>;
}) {
  const [confirm, setConfirm] = useState(false);
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);
  const running = useRef(false);
  useEffect(() => { setError(""); setConfirm(false); }, [state.enabled, state.available]);
  async function change(enabled: boolean) {
    if (disabled || running.current) return;
    running.current = true; setBusy(true); setError("");
    try { await onChange(enabled); setConfirm(false); }
    catch (e) { setError((e as Error).message); }
    finally { running.current = false; setBusy(false); }
  }
  if (!state.available) return null;
  function action(label: string, work: () => void) {
    return <Pressable accessibilityRole="button" accessibilityState={{ disabled: disabled || busy }} disabled={disabled || busy}
      onPress={work} style={s.button}><Text style={s.link}>{label}</Text></Pressable>;
  }
  return <View style={s.panel}>
    <Text style={s.title}>Hızlı güncelleme {state.enabled ? "açık" : "kapalı"}</Text>
    {state.enabled ? <>
      <Text style={s.body}>{state.pending ? "Yeni bir değişiklik bildirildi. Satışların doğrulanıp güncellenecek." : "Sipariş değişiklikleri bildirildiğinde birkaç dakika içinde kontrol edilir. Saatlik kontrol de devam eder."}</Text>
      {state.lastReceivedAt ? <Text style={s.body}>Son bildirim: {storeTime(state.lastReceivedAt, timeZone)}</Text> : <Text style={s.body}>İlk sipariş bildirimi bekleniyor.</Text>}
      {state.lastAppliedAt ? <Text style={s.body}>Son başarılı kontrol: {storeTime(state.lastAppliedAt, timeZone)}</Text> : null}
      {action("Hızlı güncellemeyi kapat", () => void change(false))}
    </> : confirm ? <>
      <Text style={s.body}>Açarsan sipariş veya iade değiştiğinde Shopify kayıtların yeniden kontrol edilir. Aynı sipariş iki kez eklenmez. Mevcut 60 günlük erişim sınırı değişmez. Saatlik otomatik kontrol devam eder.</Text>
      {action("Onayla ve hızlı güncellemeyi aç", () => void change(true))}
      {action("Vazgeç", () => setConfirm(false))}
    </> : <>
      <Text style={s.body}>Yeni satış ve iadeler için saatlik kontrolü beklemek istemiyorsan açabilirsin.</Text>
      {action("Hızlı güncellemeyi aç", () => setConfirm(true))}
    </>}
    {error ? <Text style={s.error} accessibilityRole="alert">{error}</Text> : null}
  </View>;
}
const s = StyleSheet.create({
  panel: { borderTopWidth: 1, borderTopColor: "#CDE6DC", paddingTop: 14, marginTop: 8, gap: 8 },
  title: { color: "#14233C", fontWeight: "700", fontSize: 15 },
  body: { color: "#486078", fontSize: 13, lineHeight: 22 },
  button: { minHeight: 44, paddingVertical: 10, justifyContent: "center" },
  link: { color: "#087F72", fontWeight: "700", lineHeight: 22 },
  error: { color: "#B33D2D", lineHeight: 22 },
});
