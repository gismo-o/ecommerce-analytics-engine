import React, { useEffect, useRef, useState } from "react";
import {
  ActivityIndicator,
  Pressable,
  StyleSheet,
  Text,
  TextInput,
  View,
} from "react-native";
import {
  ApiError,
  type HepsiburadaConnectionState,
  type HepsiburadaSyncResult,
  type Store,
  type StoreClient,
} from "../client";

export function HepsiburadaConnectionCard({
  client,
  store,
  disabled,
  onSynced,
  onSessionExpired,
}: {
  client: StoreClient;
  store: Store;
  disabled: boolean;
  onSynced?: (result: HepsiburadaSyncResult) => void;
  onSessionExpired: () => void;
}) {
  const [state, setState] = useState<HepsiburadaConnectionState | null>(null);
  const [expanded, setExpanded] = useState(false);
  const [merchantId, setMerchantId] = useState("");
  const [serviceKey, setServiceKey] = useState("");
  const [userAgent, setUserAgent] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const mounted = useRef(true);

  useEffect(() => {
    mounted.current = true;
    void (async () => {
      try {
        const res = await client.hepsiburadaConnection(store);
        if (mounted.current) {
          setState(res);
          if (res.connection?.merchantId) setMerchantId(res.connection.merchantId);
        }
      } catch (e) {
        if (!mounted.current) return;
        if (e instanceof ApiError && e.status === 401) onSessionExpired();
      }
    })();
    return () => {
      mounted.current = false;
    };
  }, [client, store.id]);

  async function run(work: () => Promise<void>) {
    if (busy || disabled) return;
    setBusy(true);
    setError("");
    setMessage("");
    try {
      await work();
    } catch (e) {
      if (!mounted.current) return;
      if (e instanceof ApiError && e.status === 401) onSessionExpired();
      setError((e as Error).message);
    } finally {
      if (mounted.current) setBusy(false);
    }
  }

  if (state && !state.available && !state.connection) return null;

  const connected = state?.connection?.status === "connected";
  const locked = busy || disabled;

  return (
    <View style={s.card}>
      <View style={s.row}>
        <View style={s.avatar}>
          <Text style={s.avatarText}>H</Text>
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <View style={s.nameRow}>
            <Text style={s.name}>
              {connected ? "Hepsiburada'ya bağlı" : "Hepsiburada"}
            </Text>
            <View style={[s.pill, connected ? s.pillConnected : s.pillReady]}>
              <Text
                style={[
                  s.pillText,
                  connected ? s.pillConnectedText : s.pillReadyText,
                ]}
              >
                {connected ? state?.connection?.merchantId : "Aktif · OMS API"}
              </Text>
            </View>
          </View>
          <Text style={s.region}>Türkiye Pazaryeri · Hepsiburada Merchant API</Text>
          <Text style={s.desc}>
            {connected
              ? "Son 60 günün Hepsiburada sipariş ve iadelerini tek dokunuşla çekip raporlarına yansıt."
              : "Hepsiburada Satıcı Paneli → Entegrasyonlar ekranından aldığın Merchant ID ve Servis Anahtarı bilgilerini gir."}
          </Text>
        </View>
      </View>

      {busy ? <ActivityIndicator color="#087F72" /> : null}
      {error ? (
        <Text style={s.error} accessibilityRole="alert">
          {error}
        </Text>
      ) : null}
      {message ? (
        <Text style={s.success} accessibilityLiveRegion="polite">
          {message}
        </Text>
      ) : null}

      {connected ? (
        <View style={s.actionsRow}>
          <Pressable
            accessibilityRole="button"
            disabled={locked}
            onPress={() =>
              void run(async () => {
                const res = await client.syncHepsiburadaOrders(store, 60);
                if (!mounted.current) return;
                const net = res.netSales.toLocaleString("tr-TR", {
                  minimumFractionDigits: 2,
                  maximumFractionDigits: 2,
                });
                setMessage(
                  `${res.orders} sipariş (${res.lines} kalem) aktarıldı. Net satış: ${net} ${res.currency}.`,
                );
                onSynced?.(res);
              })
            }
            style={[s.primaryBtn, locked && { opacity: 0.5 }]}
          >
            <Text style={s.primaryBtnText}>Siparişleri getir (Son 60 gün)</Text>
          </Pressable>
          <Pressable
            accessibilityRole="button"
            disabled={locked}
            onPress={() =>
              void run(async () => {
                await client.disconnectHepsiburada(store);
                if (!mounted.current) return;
                setState({ available: true, connection: null });
                setServiceKey("");
                setExpanded(false);
                setMessage("Hepsiburada bağlantısı kaldırıldı.");
              })
            }
            style={[s.dangerBtn, locked && { opacity: 0.5 }]}
          >
            <Text style={s.dangerBtnText}>Bağlantıyı kes</Text>
          </Pressable>
        </View>
      ) : !expanded ? (
        <Pressable
          accessibilityRole="button"
          disabled={locked}
          onPress={() => setExpanded(true)}
          style={[s.primaryBtn, locked && { opacity: 0.5 }]}
        >
          <Text style={s.primaryBtnText}>Hepsiburada mağazanı bağla</Text>
        </Pressable>
      ) : (
        <View style={s.form}>
          <Text style={s.label}>Merchant ID</Text>
          <TextInput
            accessibilityLabel="Hepsiburada Merchant ID"
            value={merchantId}
            onChangeText={setMerchantId}
            editable={!locked}
            autoCapitalize="none"
            autoCorrect={false}
            placeholder="Örn: 12345678-abcd-..."
            placeholderTextColor="#8291A6"
            style={s.input}
          />
          <Text style={s.label}>Servis Anahtarı (Service Key)</Text>
          <TextInput
            accessibilityLabel="Hepsiburada Servis Anahtarı"
            value={serviceKey}
            onChangeText={setServiceKey}
            editable={!locked}
            secureTextEntry
            autoCapitalize="none"
            autoCorrect={false}
            placeholder="Servis Anahtarı"
            placeholderTextColor="#8291A6"
            style={s.input}
          />
          <Text style={s.label}>User-Agent (isteğe bağlı)</Text>
          <TextInput
            accessibilityLabel="Hepsiburada User-Agent"
            value={userAgent}
            onChangeText={setUserAgent}
            editable={!locked}
            autoCapitalize="none"
            autoCorrect={false}
            placeholder="Boş bırakılırsa otomatik oluşturulur"
            placeholderTextColor="#8291A6"
            style={s.input}
          />
          <Text style={s.hint}>
            Anahtarların sunucuda şifrelenerek saklanır ve hiçbir zaman tekrar
            gösterilmez.
          </Text>
          <View style={s.actionsRow}>
            <Pressable
              accessibilityRole="button"
              disabled={locked || !merchantId.trim() || !serviceKey.trim()}
              onPress={() =>
                void run(async () => {
                  const view = await client.connectHepsiburada(
                    store,
                    merchantId,
                    serviceKey,
                    userAgent || undefined,
                  );
                  if (!mounted.current) return;
                  setState({ available: true, connection: view });
                  setServiceKey("");
                  setExpanded(false);
                  setMessage("Hepsiburada mağazan bağlandı. Şimdi siparişlerini getirebilirsin.");
                })
              }
              style={[
                s.primaryBtn,
                (locked || !merchantId.trim() || !serviceKey.trim()) && {
                  opacity: 0.5,
                },
              ]}
            >
              <Text style={s.primaryBtnText}>Doğrula ve bağlan</Text>
            </Pressable>
            <Pressable
              accessibilityRole="button"
              disabled={locked}
              onPress={() => {
                setExpanded(false);
                setError("");
              }}
              style={s.secondaryBtn}
            >
              <Text style={s.secondaryBtnText}>Vazgeç</Text>
            </Pressable>
          </View>
        </View>
      )}
    </View>
  );
}

const s = StyleSheet.create({
  card: {
    backgroundColor: "#FFFFFF",
    borderRadius: 18,
    borderWidth: 1,
    borderColor: "#E4ECEE",
    padding: 16,
    gap: 12,
  },
  row: { flexDirection: "row", alignItems: "flex-start", gap: 12 },
  avatar: {
    width: 38,
    height: 38,
    borderRadius: 11,
    backgroundColor: "#FFF0E8",
    alignItems: "center",
    justifyContent: "center",
  },
  avatarText: { fontSize: 16, fontWeight: "900", color: "#D94E00" },
  nameRow: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    gap: 8,
    flexWrap: "wrap",
  },
  name: { fontSize: 15, fontWeight: "800", color: "#12232B" },
  region: { fontSize: 12, fontWeight: "600", color: "#60747D" },
  desc: { fontSize: 13, lineHeight: 18, color: "#4D6068", marginTop: 4 },
  pill: { borderRadius: 999, paddingHorizontal: 9, paddingVertical: 3 },
  pillReady: { backgroundColor: "#FFF0E8" },
  pillReadyText: { color: "#C24500" },
  pillConnected: { backgroundColor: "#E4F2EE" },
  pillConnectedText: { color: "#0B665C" },
  pillText: { fontSize: 11, fontWeight: "700" },
  form: { gap: 8 },
  label: { fontSize: 12, fontWeight: "700", color: "#1F343D" },
  input: {
    borderWidth: 1,
    borderColor: "#D6E2E5",
    borderRadius: 10,
    paddingHorizontal: 12,
    paddingVertical: 10,
    fontSize: 14,
    color: "#12232B",
    backgroundColor: "#FAFCFC",
  },
  hint: { fontSize: 12, color: "#60747D", lineHeight: 17 },
  actionsRow: { flexDirection: "row", flexWrap: "wrap", gap: 8 },
  primaryBtn: {
    backgroundColor: "#087F72",
    borderRadius: 12,
    paddingHorizontal: 16,
    paddingVertical: 11,
    alignItems: "center",
  },
  primaryBtnText: { color: "#FFFFFF", fontWeight: "700", fontSize: 14 },
  secondaryBtn: {
    backgroundColor: "#EEF3F5",
    borderRadius: 12,
    paddingHorizontal: 14,
    paddingVertical: 11,
    alignItems: "center",
  },
  secondaryBtnText: { color: "#344954", fontWeight: "700", fontSize: 14 },
  dangerBtn: {
    backgroundColor: "#FDECEC",
    borderRadius: 12,
    paddingHorizontal: 14,
    paddingVertical: 11,
    alignItems: "center",
  },
  dangerBtnText: { color: "#A73B32", fontWeight: "700", fontSize: 14 },
  error: { fontSize: 13, color: "#A73B32", fontWeight: "600" },
  success: { fontSize: 13, color: "#0B665C", fontWeight: "600" },
});
