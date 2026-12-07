import React, { useEffect, useRef, useState } from "react";
import {
  ActivityIndicator,
  AppState,
  Platform,
  Pressable,
  StyleSheet,
  Text,
  TextInput,
  View,
} from "react-native";
import {
  ApiError,
  type Store,
  type ImportJob,
  type StoreClient,
  type StoreConnectionState,
} from "../client";
import { connectionPresentation } from "./connectionPresentation";
import { AutomaticRefreshPanel } from "./AutomaticRefreshPanel";

function Action({
  label,
  disabled,
  onPress,
  danger = false,
}: {
  label: string;
  disabled: boolean;
  onPress: () => void;
  danger?: boolean;
}) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled }}
      disabled={disabled}
      onPress={onPress}
      style={[s.action, danger && s.danger, disabled && { opacity: 0.5 }]}
    >
      <Text style={[s.actionText, danger && { color: "#A73B32" }]}>
        {label}
      </Text>
    </Pressable>
  );
}
export function ShopifyConnectionCard({
  client,
  store,
  onAuthorize,
  onAvailabilityChange,
  onConnected,
  onPilotAvailability,
  onImportStarted,
  onStoreUpdated,
  onSessionExpired,
  onBusyChange,
  onManageConnection,
  compact = false,
  disabled,
}: {
  client: StoreClient;
  store: Store;
  onAuthorize: (url: string) => void;
  onAvailabilityChange?: (available: boolean) => void;
  onConnected?: () => void;
  onPilotAvailability?: (available: boolean) => void;
  onImportStarted?: (job: ImportJob) => void;
  onStoreUpdated?: (store: Store) => void;
  onSessionExpired: () => void;
  onBusyChange?: (busy: boolean) => void;
  onManageConnection?: () => void;
  compact?: boolean;
  disabled: boolean;
}) {
  const [state, setState] = useState<StoreConnectionState | null>(null);
  const [shop, setShop] = useState("");
  const [error, setError] = useState("");
  const [message, setMessage] = useState("");
  const [busy, setBusy] = useState(false);
  const [expanded, setExpanded] = useState(false);
  const [confirmDisconnect, setConfirmDisconnect] = useState(false);
  const mounted = useRef(true),
    running = useRef(false);
  const requestVersion = useRef(0);
  const callbacks = useRef({ onAuthorize, onSessionExpired, onImportStarted, onStoreUpdated, onBusyChange });
  callbacks.current = { onAuthorize, onSessionExpired, onImportStarted, onStoreUpdated, onBusyChange };
  function fail(e: unknown) {
    if (!mounted.current) return;
    setError(e instanceof ApiError ? e.message : "Shopify bağlantısına ulaşılamadı. Tekrar deneyebilirsin.");
    if (e instanceof ApiError && e.status === 401)
      callbacks.current.onSessionExpired();
  }
  async function load() {
    const request = ++requestVersion.current;
    const result = await client.shopifyConnection(store);
    if (!mounted.current || request !== requestVersion.current) return;
    setState(result);
    setShop(result.connection?.shopDomain ?? "");
  }
  useEffect(() => {
    mounted.current = true;
    void load().catch(fail);
    return () => {
      mounted.current = false;
      callbacks.current.onBusyChange?.(false);
    };
  }, [client, store.id, store.version]);
  useEffect(() => {
    if (!state?.automaticRefresh?.enabled) return;
    const timer = setInterval(() => {
      if (!running.current && (!AppState.currentState || AppState.currentState === "active")) void load().catch(fail);
    }, 30_000);
    return () => clearInterval(timer);
  }, [client, store.id, state?.automaticRefresh?.enabled]);
  async function act(work: () => Promise<void>, rethrow = false) {
    if (disabled || running.current) return;
    running.current = true;
    setBusy(true);
    callbacks.current.onBusyChange?.(true);
    setError("");
    setMessage("");
    try {
      await work();
    } catch (e) {
      if (rethrow) {
        if (e instanceof ApiError && e.status === 401) callbacks.current.onSessionExpired();
        throw e;
      }
      fail(e);
    } finally {
      running.current = false;
      if (mounted.current) { setBusy(false); callbacks.current.onBusyChange?.(false); }
    }
  }
  const connection = state?.connection,
    locked = disabled || busy;
  const pilotAvailable = !!state?.testPreviewAvailable && connection?.status === "connected" &&
    store.currency === connection.currency && store.timeZone === connection.timeZone;
  useEffect(() => onPilotAvailability?.(pilotAvailable), [pilotAvailable, onPilotAvailability]);
  useEffect(() => {
    if (state) onAvailabilityChange?.(!!state.available || !!state.connection);
    if (state?.connection?.status === "connected") onConnected?.();
  }, [state, onAvailabilityChange, onConnected]);
  const presentation = connectionPresentation(state);
  const connected = connection?.status === "connected";
  const mismatched = !!connection && (store.currency !== connection.currency || store.timeZone !== connection.timeZone);
  const canPrepare = !mismatched || store.version === 0;
  const automation = state?.automaticRefresh && !mismatched ? <AutomaticRefreshPanel timeZone={store.timeZone}
    state={state.automaticRefresh} disabled={locked}
    onLiveChange={async enabled => { await act(async () => { await client.setLiveUpdates(store, enabled); await load(); }, true); }}
    onChange={async enabled => { await act(async () => { await client.setAutomaticRefresh(store, enabled); await load(); }, true); }} /> : null;
  if (compact) return (
    <View style={s.card}>
      <Text style={s.heading}>Mağazanı otomatik takip et</Text>
      {!state && !error ? <ActivityIndicator accessibilityLabel="Güncelleme durumu yükleniyor" color="#087F72" /> : null}
      {error ? <Text accessibilityRole="alert" style={s.error}>{error}</Text> : null}
      {state?.available && connected && !mismatched ? automation : state ? <Text style={s.body}>
        {presentation.phase === "paused" ? "Shopify bağlantın duraklatıldı. Son başarılı raporun korunuyor."
          : connected && mismatched ? "Shopify ile raporunun para birimi veya saat dilimi farklı. Mağaza bağlantını kontrol et; son başarılı raporun korunuyor."
          : "Yeni satışları almak için Shopify bağlantını kontrol et. Son başarılı raporun korunuyor."}
      </Text> : null}
      {error ? <Action label="Güncelleme durumunu yenile" disabled={locked} onPress={() => void act(load)} /> : null}
      {onManageConnection ? <Action label="Mağaza bağlantısını yönet" disabled={locked} onPress={onManageConnection} /> : null}
    </View>
  );
  return (
    <View style={s.card}>
      <View style={s.headingRow}>
        <View style={s.badge}>
          <Text style={s.badgeText}>S</Text>
        </View>
        <View style={{ flex: 1, gap: 4 }}>
          <Text style={s.heading}>
            {presentation.title}
          </Text>
          <Text style={s.body}>
            {connection?.shopDomain ??
              "Mağaza adresinle başla, izni Shopify'da onayla."}
          </Text>
        </View>
      </View>
      {busy || !state && !error ? <ActivityIndicator accessibilityLabel="Shopify bağlantısı yükleniyor" color="#087F72" /> : null}
      {error ? (
        <Text style={s.error} accessibilityRole="alert">
          {error}
        </Text>
      ) : null}
      {message ? (
        <Text style={s.body} accessibilityLiveRegion="polite">
          {message}
        </Text>
      ) : null}
      {pilotAvailable ? (
        <Action label="Test siparişlerini önizle" disabled={locked} onPress={() => void act(async () => {
          const preview = await client.previewShopifyTestOrders(store);
          const amount = preview.netSales.toLocaleString("tr-TR", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
          if (mounted.current) setMessage(`Son 30 günün test siparişleri: ${preview.paidOrders} ödenmiş sipariş, ${preview.units} adet, ${amount} ${preview.currency} net ürün satışı.`);
        })} />
      ) : null}
      {!state && error ? (
        <Action
          label="Bağlantı bilgisini tekrar yükle"
          disabled={locked}
          onPress={() => void act(load)}
        />
      ) : null}
      {state?.available ? (
        <>
          <Text style={s.note}>
            {state.automaticRefresh?.enabled ? "Son 60 günün siparişleri otomatik kontrol ediliyor. Doğrulanan sonuçlar raporlarına yansır." : "Son 60 günün siparişlerini dosya yüklemeden al. Önce tutarları incele; onayına kadar mevcut raporların korunur."}
          </Text>
          {connection?.status === "connecting" ? (
            <View style={{ gap: 10 }}><Text style={s.body}>Shopify iznini tamamladıktan sonra bağlantı durumunu yenile.</Text>
              <Action label="Bağlantı durumunu yenile" disabled={locked} onPress={() => void act(load)} />
            </View>
          ) : null}
          {connection?.status === "reconnect_required" ? (
            <Text style={s.body}>
              Shopify erişimi yeniden onay gerektiriyor. Mağazanı tekrar
              bağlayabilirsin.
            </Text>
          ) : null}
          <Text style={s.label}>{state.automaticRefresh?.enabled ? "Kurulum tamamlandı · Yeni satışların otomatik takip ediliyor"
            : state.automaticRefresh?.canEnable ? "Son adım · Otomatik takibi aç"
            : connected ? "2. adım · İlk raporunu hazırla ve kontrol et" : "1. adım · Mağazanı bağla"}</Text>
          {!connected && presentation.phase !== "connecting" ? (
            Platform.OS === "web" ? (
              <>
                <Text style={s.label}>Shopify mağaza adresi</Text>
                <TextInput
                  accessibilityLabel="Shopify mağaza adresi"
                  value={shop}
                  onChangeText={setShop}
                  editable={!locked}
                  autoCapitalize="none"
                  autoCorrect={false}
                  keyboardType="url"
                  placeholder="ornek.myshopify.com"
                  style={s.input}
                />
                <Text style={s.body}>
                  Shopify hesabında izin vererek bağlanırsın. Mağaza parolan uygulamamızla paylaşılmaz.
                </Text>
                <Action
                  label="Shopify ile bağlan"
                  disabled={locked || !shop.trim()}
                  onPress={() =>
                    void act(async () => {
                      const url = await client.startShopify(store, shop);
                      if (mounted.current) callbacks.current.onAuthorize(url);
                    })
                  }
                />
              </>
            ) : (
              <Text style={s.body}>
                Bağlantıyı web panelinde giriş yaparak kurabilirsin.
                Telefonundaki aynı hesap da bu mağazaya erişir.
              </Text>
            )
          ) : connected && connection ? (
            <>
              {connection.shopName ? (
                <Text style={s.label}>{connection.shopName}</Text>
              ) : null}
              <Text style={s.body}>
                {connection.currency} · {connection.timeZone}
              </Text>
              {connection.orderSyncSupported ? (
                !canPrepare ? <Text style={s.error}>Aktarım için para birimi ve saat dilimi aynı olmalı. Veri içeren mağazanın ayarları değiştirilemez.</Text>
                : !state.automaticRefresh?.enabled ? <View style={{ gap: 10 }}>
                  {mismatched ? <Text style={s.body}>Hazırladığında boş mağazanın para birimi ve saat dilimi Shopify'dan alınacak: {connection.currency} · {connection.timeZone}.</Text> : null}
                  <Text style={s.body}>Siparişlerini hazırlayalım. Tutarları kontrol edip onayladıktan sonra raporların oluşur. Ardından otomatik takibi açabilirsin.</Text>
                  <Action label={store.version === 0 ? "İlk raporumu hazırla" : "Siparişleri getir"} disabled={locked} onPress={() => void act(async () => {
                    const result = await client.prepareShopifyReport(store);
                    if (mounted.current) {
                      callbacks.current.onStoreUpdated?.(result.store);
                      callbacks.current.onImportStarted?.(result.job);
                      setMessage("Siparişler sunucuda hazırlanıyor. Sonucu hazır olduğunda inceleyip onaylayabilirsin.");
                    }
                  })} />
                </View> : null
              ) : <Text style={s.body}>Sipariş aktarımı sunucuda henüz açılmadı.</Text>}
              {automation}
            </>
          ) : null}
        </>
      ) : state ? (
        <View style={{ gap: 12 }}>
          <Text style={s.body}>{presentation.phase === "paused"
            ? "Bağlantı hizmeti şu anda duraklatıldı. Kaydedilmiş bağlantın ve raporların korunuyor."
            : "Shopify bağlantı hizmeti şu anda hazır değil. Kullanıma açıldığında mağaza adresinle bağlanabilirsin."}</Text>
          {!connection || connection.status === "disconnected" ? <Action label="Shopify ile bağlan" disabled={true} onPress={() => {}} /> : null}
          <Action label="Bağlantı durumunu yenile" disabled={locked} onPress={() => void act(load)} />
        </View>
      ) : null}
      {connection ? (
        <>
          <Pressable
            accessibilityRole="button"
            accessibilityState={{ expanded }}
            aria-expanded={expanded}
            onPress={() => setExpanded(!expanded)}
            style={s.linkArea}
          >
            <Text style={s.link}>Bağlantı ayarları {expanded ? "−" : "+"}</Text>
          </Pressable>
          {expanded ? (
            <>
              {connection.verifiedAt ? (
                <Text style={s.body}>
                  Son doğrulama:{" "}
                  {new Date(connection.verifiedAt).toLocaleString("tr-TR")}
                </Text>
              ) : null}
              {state?.available ? (
                <Action
                  label={
                    connected
                      ? "Bağlantıyı kontrol et"
                      : "Bağlantı bilgisini yenile"
                  }
                  disabled={locked}
                  onPress={() =>
                    void act(async () => {
                      try {
                        if (connected) await client.verifyShopify(store);
                        await load();
                        if (mounted.current && connected)
                          setMessage("Shopify bağlantın doğrulandı.");
                      } catch (e) {
                        await load();
                        throw e;
                      }
                    })
                  }
                />
              ) : null}
              {connection.status !== "disconnected" ? (
                confirmDisconnect ? (
                  <View style={s.confirm}>
                    <Text style={s.label}>
                      Bu mağazanın bağlantısı kesilsin mi?
                    </Text>
                    <Text style={s.body}>
                      Sunucudaki erişim bilgileri silinir. Raporların kalır.
                      Shopify'daki izni tamamen kaldırmak için Shopify
                      yönetiminden uygulamayı da kaldırmalısın.
                    </Text>
                    <Action
                      label="Evet, bağlantıyı kes"
                      danger
                      disabled={locked}
                      onPress={() =>
                        void act(async () => {
                          await client.disconnectShopify(store);
                          await load();
                          if (mounted.current) {
                            setConfirmDisconnect(false);
                            setMessage(
                              "Erişim bilgileri silindi. Raporların korundu.",
                            );
                          }
                        })
                      }
                    />
                    <Action
                      label="Vazgeç"
                      disabled={locked}
                      onPress={() => setConfirmDisconnect(false)}
                    />
                  </View>
                ) : (
                  <Action
                    label="Bağlantıyı kes"
                    danger
                    disabled={locked}
                    onPress={() => setConfirmDisconnect(true)}
                  />
                )
              ) : null}
            </>
          ) : null}
        </>
      ) : null}
    </View>
  );
}
const s = StyleSheet.create({
  card: {
    borderWidth: 1,
    borderColor: "#E0E8F0",
    backgroundColor: "white",
    padding: 22,
    borderRadius: 22,
    gap: 14,
  },
  headingRow: { flexDirection: "row", gap: 14, alignItems: "center" },
  heading: { color: "#14233C", fontSize: 19, fontWeight: "700" },
  badge: {
    width: 44,
    height: 44,
    borderRadius: 14,
    backgroundColor: "#DFF4EC",
    alignItems: "center",
    justifyContent: "center",
  },
  badgeText: { color: "#087F72", fontWeight: "800", fontSize: 24 },
  body: { color: "#627B95", fontSize: 13, lineHeight: 22 },
  label: { color: "#14233C", fontWeight: "600", lineHeight: 22 },
  note: {
    color: "#56738D",
    fontSize: 12,
    lineHeight: 21,
    backgroundColor: "#F3F8F7",
    padding: 14,
    borderRadius: 12,
  },
  input: {
    borderWidth: 1,
    borderColor: "#DCE5EE",
    backgroundColor: "#FAFCFE",
    padding: 14,
    borderRadius: 12,
    minHeight: 50,
    color: "#14233C",
  },
  action: {
    minHeight: 48,
    padding: 14,
    borderRadius: 12,
    backgroundColor: "#087F72",
    justifyContent: "center",
    alignItems: "center",
  },
  actionText: { color: "white", fontWeight: "700" },
  danger: { backgroundColor: "#FBEDE9" },
  error: { color: "#B33D2D", lineHeight: 22 },
  link: { color: "#087F72", fontWeight: "600" },
  linkArea: { paddingVertical: 12, minHeight: 44 },
  confirm: {
    gap: 12,
    borderTopWidth: 1,
    borderColor: "#E5ECF3",
    paddingTop: 16,
  },
});

