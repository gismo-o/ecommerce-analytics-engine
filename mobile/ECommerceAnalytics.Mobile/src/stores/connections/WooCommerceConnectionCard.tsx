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
  type Store,
  type StoreClient,
  type WooCommerceConnectionState,
  type WooCommerceSyncResult,
} from "../client";

export function WooCommerceConnectionCard({
  client,
  store,
  disabled,
  onSynced,
  onSessionExpired,
}: {
  client: StoreClient;
  store: Store;
  disabled: boolean;
  onSynced?: (result: WooCommerceSyncResult) => void;
  onSessionExpired: () => void;
}) {
  const [state, setState] = useState<WooCommerceConnectionState | null>(null);
  const [expanded, setExpanded] = useState(false);
  const [storeUrl, setStoreUrl] = useState("");
  const [consumerKey, setConsumerKey] = useState("");
  const [consumerSecret, setConsumerSecret] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const mounted = useRef(true);

  useEffect(() => {
    mounted.current = true;
    void (async () => {
      try {
        const res = await client.wooCommerceConnection(store);
        if (mounted.current) {
          setState(res);
          if (res.connection?.storeUrl) setStoreUrl(res.connection.storeUrl);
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
          <Text style={s.avatarText}>W</Text>
        </View>
        <View style={{ flex: 1, gap: 2 }}>
          <View style={s.nameRow}>
            <Text style={s.name}>
              {connected ? "WooCommerce'a bağlı" : "WooCommerce"}
            </Text>
            <View style={[s.pill, connected ? s.pillConnected : s.pillReady]}>
              <Text
                style={[
                  s.pillText,
                  connected ? s.pillConnectedText : s.pillReadyText,
                ]}
              >
                {connected ? state?.connection?.storeUrl : "Aktif · REST API"}
              </Text>
            </View>
          </View>
          <Text style={s.region}>Türkiye & Global · WooCommerce REST API v3</Text>
          <Text style={s.desc}>
            {connected
              ? "Son 60 günün WooCommerce sipariş ve iadelerini tek dokunuşla çekip raporlarına yansıt."
              : "WooCommerce → Ayarlar → Gelişmiş → REST API ekranından oluşturduğun okuma anahtarlarıyla mağazanı bağla."}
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
                const res = await client.syncWooCommerceOrders(store, 60);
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
                await client.disconnectWooCommerce(store);
                if (!mounted.current) return;
                setState({ available: true, connection: null });
                setConsumerKey("");
                setConsumerSecret("");
                setExpanded(false);
                setMessage("WooCommerce bağlantısı kaldırıldı.");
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
          <Text style={s.primaryBtnText}>WooCommerce mağazanı bağla</Text>
        </Pressable>
      ) : (
        <View style={s.form}>
          <Text style={s.label}>Mağaza adresi (HTTPS)</Text>
          <TextInput
            accessibilityLabel="WooCommerce mağaza adresi"
            value={storeUrl}
            onChangeText={setStoreUrl}
            editable={!locked}
            autoCapitalize="none"
            autoCorrect={false}
            keyboardType="url"
            placeholder="https://magazam.com"
            placeholderTextColor="#8291A6"
            style={s.input}
          />
          <Text style={s.label}>Consumer Key (ck_...)</Text>
          <TextInput
            accessibilityLabel="WooCommerce Consumer Key"
            value={consumerKey}
            onChangeText={setConsumerKey}
            editable={!locked}
            autoCapitalize="none"
            autoCorrect={false}
            placeholder="ck_..."
            placeholderTextColor="#8291A6"
            style={s.input}
          />
          <Text style={s.label}>Consumer Secret (cs_...)</Text>
          <TextInput
            accessibilityLabel="WooCommerce Consumer Secret"
            value={consumerSecret}
            onChangeText={setConsumerSecret}
            editable={!locked}
            secureTextEntry
            autoCapitalize="none"
            autoCorrect={false}
            placeholder="cs_..."
            placeholderTextColor="#8291A6"
            style={s.input}
          />
          <Text style={s.hint}>
            Yalnızca okuma (Read) yetkili anahtar yeterlidir. Anahtarların
            sunucuda şifrelenerek saklanır.
          </Text>
          <View style={s.actionsRow}>
            <Pressable
              accessibilityRole="button"
              disabled={locked || !storeUrl.trim() || !consumerKey.trim() || !consumerSecret.trim()}
              onPress={() =>
                void run(async () => {
                  const view = await client.connectWooCommerce(
                    store,
                    storeUrl,
                    consumerKey,
                    consumerSecret,
                  );
                  if (!mounted.current) return;
                  setState({ available: true, connection: view });
                  setConsumerKey("");
                  setConsumerSecret("");
                  setExpanded(false);
                  setMessage("WooCommerce mağazan bağlandı. Şimdi siparişlerini getirebilirsin.");
                })
              }
              style={[
                s.primaryBtn,
                (locked || !storeUrl.trim() || !consumerKey.trim() || !consumerSecret.trim()) && {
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
    backgroundColor: "#F3ECFF",
    alignItems: "center",
    justifyContent: "center",
  },
  avatarText: { fontSize: 16, fontWeight: "900", color: "#6B3FA0" },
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
  pillReady: { backgroundColor: "#F3ECFF" },
  pillReadyText: { color: "#6B3FA0" },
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
