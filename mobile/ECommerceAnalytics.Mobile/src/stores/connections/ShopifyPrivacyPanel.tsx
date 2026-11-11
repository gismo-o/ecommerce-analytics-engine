import React, { useEffect, useRef, useState } from "react";
import { AppState, Pressable, Text, TextInput, View } from "react-native";
import { savePackage } from "./privacyFiles";
import { ApiError, type PrivacyRequest, type Store, type StoreClient } from "../client";

const kinds: Record<string, string> = { data_request: "Müşteri veri dosyası", customer_redact: "Müşteri verilerini silme", shop_redact: "Shopify verilerini silme", uninstalled: "Shopify bağlantısı kaldırıldı" };
const states: Record<string, string> = { queued: "İşleniyor", retry: "Yeniden deneniyor", ready: "Dosyan hazır", review: "Kontrolün gerekiyor", completed: "Tamamlandı", superseded: "Güncel bağlantın korundu" };
export function ShopifyPrivacyPanel({ client, store, onSessionExpired, onDataChanged }: { client: StoreClient; store: Store; onSessionExpired: () => void; onDataChanged?: () => Promise<void> }) {
  const callbacks = useRef({ onSessionExpired, onDataChanged }); callbacks.current = { onSessionExpired, onDataChanged };
  const [rows, setRows] = useState<PrivacyRequest[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [password, setPassword] = useState("");
  const [downloaded, setDownloaded] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [loadError, setLoadError] = useState(false);
  const [revision, setRevision] = useState(0);
  const [message, setMessage] = useState("");
  const [eraseConfirmed, setEraseConfirmed] = useState(false);
  useEffect(() => {
    const listener = AppState.addEventListener("change", state => { if (state !== "active") { setPassword(""); setSelected(null); } });
    return () => listener.remove();
  }, []);
  useEffect(() => {
    let disposed = false;
    const refresh = async () => {
      if (AppState.currentState !== "active" && AppState.currentState !== null) return;
      try {
        const result = await client.privacyRequests(store);
        if (!disposed) {
          setRows(result); setLoadError(false);
          await callbacks.current.onDataChanged?.();
        }
      }
      catch (error) { if (!disposed) { setLoadError(true); if (error instanceof ApiError && error.status === 401) onSessionExpired(); } }
    };
    void refresh(); const timer = setInterval(() => void refresh(), 30000);
    return () => { disposed = true; clearInterval(timer); };
  }, [client, store.id, revision]);
  async function act(row: PrivacyRequest, action: string) {
    setBusy(true); setMessage("");
    try {
      if (action === "export") { await savePackage(row.id, await client.privacyExport(store, row.id, password)); setDownloaded(row.id); setMessage("Dosyayı güvenli bir yerde sakla. Aldığını kontrol ettikten sonra talebi tamamla. Müşteriye iletme sorumluluğu sende."); }
      else { await client.privacyComplete(store, row.id, password, action); setMessage("İşlem tamamlandı."); setSelected(null); setRevision(n => n + 1); }
      setRows(await client.privacyRequests(store));
    } catch (error) { if (error instanceof ApiError && error.status === 401) onSessionExpired(); else setMessage(error instanceof Error ? error.message : "İşlem tamamlanamadı. Tekrar dene."); }
    finally { setPassword(""); setEraseConfirmed(false); setBusy(false); }
  }
  if (rows.length === 0 && !loadError) return null;
  return <View style={{ padding: 20, gap: 16, borderRadius: 20, backgroundColor: "white", borderWidth: 1, borderColor: "#DFE7F0" }}>
    <Text accessibilityRole="header" style={{ fontSize: 18, fontWeight: "700", color: "#17263D" }}>Gizlilik talepleri</Text>
    <Text>Shopify’dan gelen müşteri taleplerini burada takip edebilirsin. Dosya bekleyen veya kontrol isteyen talepleri belirtilen tarihe kadar tamamla.</Text>
    {loadError && <View><Text accessibilityRole="alert">Gizlilik talepleri şu anda yüklenemiyor.</Text><Pressable accessibilityRole="button" onPress={() => setRevision(n => n + 1)}><Text style={{ color: "#087F72", paddingVertical: 12 }}>Talepleri yeniden yükle</Text></Pressable></View>}
    {rows.length === 50 && <Text>Öncelikle son tarihi en yakın açık talepler gösteriliyor. Tamamladıkça kalan talepler açılır.</Text>}
    {rows.map(row => <View key={row.id} style={{ gap: 10, paddingVertical: 10 }}>
      <Text style={{ fontWeight: "700" }}>{kinds[row.kind] ?? "Gizlilik talebi"} · {row.resolution === "shop_erased" ? "Mağaza verileri silindi" : states[row.status] ?? "Kontrol bekliyor"}</Text>
      {!["completed", "superseded"].includes(row.status) && <Text>Son tarih: {new Date(row.dueAt).toLocaleDateString("tr-TR")}</Text>}
      {row.status === "review" && <Text>Kaynağı otomatik doğrulayamadık. Veri dosyası için ilgili Shopify mağazasını yeniden bağlayıp doğrula. Diğer taleplerde destek ile görüş.</Text>}
      {(row.status === "ready" || row.status === "review" && ["data_request", "shop_redact"].includes(row.kind)) && <Pressable accessibilityRole="button" disabled={busy} onPress={() => { setSelected(selected === row.id ? null : row.id); setPassword(""); setEraseConfirmed(false); }}><Text style={{ color: "#087F72", paddingVertical: 12 }}>Talebi aç</Text></Pressable>}
      {selected === row.id && <View style={{ gap: 12 }}>
        <Text>Güvenliğin için hesap parolanı yeniden gir.</Text>
        <TextInput accessibilityLabel="Gizlilik işlemi için hesap parolan" secureTextEntry maxLength={128} value={password} onChangeText={setPassword} autoCapitalize="none" autoCorrect={false} style={{ padding: 14, borderWidth: 1, borderColor: "#8291A6", borderRadius: 10 }} />
        {row.kind === "data_request" && row.status === "ready" && <Pressable accessibilityRole="button" disabled={busy || !password} onPress={() => void act(row, "export")}><Text style={{ color: "#087F72", paddingVertical: 12 }}>Müşterinin veri dosyasını indir</Text></Pressable>}
        {row.kind === "data_request" && row.status === "review" && <Pressable accessibilityRole="button" disabled={busy || !password} onPress={() => void act(row, "verify")}><Text style={{ color: "#087F72", paddingVertical: 12 }}>Bağlantıyı doğrula</Text></Pressable>}
        {downloaded === row.id && row.status === "ready" && <Pressable accessibilityRole="button" disabled={busy || !password} onPress={() => void act(row, "delivered")}><Text style={{ color: "#087F72", paddingVertical: 12 }}>Dosyayı aldım, talebi tamamla</Text></Pressable>}
        {row.kind === "shop_redact" && row.status === "review" && <>
          <Pressable accessibilityRole="checkbox" accessibilityState={{ checked: eraseConfirmed }} disabled={busy} onPress={() => setEraseConfirmed(!eraseConfirmed)}><Text> {eraseConfirmed ? "☑" : "☐"} Bu Shopify kaynağının tüm geçmişi ve rapor kopyaları kalıcı silinsin. CSV dosyalarım korunacak.</Text></Pressable>
          <Pressable accessibilityRole="button" disabled={busy || !password || !eraseConfirmed} onPress={() => void act(row, "erase")}><Text style={{ color: "#A02222", paddingVertical: 12 }}>Shopify verilerini kalıcı sil</Text></Pressable>
        </>}
      </View>}
    </View>)}
    {!!message && <Text accessibilityRole="alert">{message}</Text>}
  </View>;
}
