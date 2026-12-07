import { StoreSetupForm } from "./onboarding/StoreSetupForm";
import { ProductTaxDetails } from "./finance/ProductTaxDetails";
import { storeTime } from "./storeTime";
import { ImportSourceNotice } from "./connections/ImportSourceNotice";
import React, { useEffect, useRef, useState } from "react";
import {
  ActivityIndicator,
  AppState,
  Platform,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
} from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import * as DocumentPicker from "expo-document-picker";
import { File, Paths } from "expo-file-system";
import * as Sharing from "expo-sharing";
import {
  ApiError,
  StoreClient,
  type Preview,
  type ShopifyTestReport,
  type Store,
  type ImportJob,
  jobPreview,
} from "./client";
import { sessionVault } from "./vault";
import { money, monthName } from "../data";
import type { Report } from "../types";
import { AccountAccess } from "../accounts/AccountAccess";
import { SubscriptionCard } from "../accounts/SubscriptionCard";
import { sampleSales, salesTemplate as template } from "./template";
import { CsvMappingEditor } from "./importing/CsvMappingEditor";
import { ImportCheck } from "./importing/ImportControls";
import { ImportJobsPanel } from "./importing/ImportJobsPanel";
import { PreviewComparison } from "./importing/PreviewComparison";
import { ImportErrors } from "./importing/ImportErrors";
import { ShopifyPrivacyPanel } from "./connections/ShopifyPrivacyPanel";
import { ShopifyConnectionCard } from "./connections/ShopifyConnectionCard";
import { TrendyolConnectionCard } from "./connections/TrendyolConnectionCard";
import { WooCommerceConnectionCard } from "./connections/WooCommerceConnectionCard";
import { IkasConnectionCard } from "./connections/IkasConnectionCard";
import { HepsiburadaConnectionCard } from "./connections/HepsiburadaConnectionCard";
import { EtsyConnectionCard } from "./connections/EtsyConnectionCard";
import {
  StoreIntegrationsHub,
  type IntegrationPlatform,
} from "./connections/StoreIntegrationsHub";
import type { MappingMemory } from "./importing/types";

function Button({
  label,
  action,
  disabled = false,
  secondary = false,
}: {
  label: string;
  action: () => void;
  disabled?: boolean;
  secondary?: boolean;
}) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ disabled }}
      disabled={disabled}
      onPress={action}
      style={[
        s.button,
        secondary && s.secondary,
        disabled && { opacity: 0.45 },
      ]}
    >
      <Text style={[s.buttonText, secondary && { color: "#087F72" }]}>
        {label}
      </Text>
    </Pressable>
  );
}
function Field({
  label,
  ...props
}: React.ComponentProps<typeof TextInput> & { label: string }) {
  return (
    <View style={{ gap: 8 }}>
      <Text style={s.label}>{label}</Text>
      <TextInput
        {...props}
        accessibilityLabel={label}
        style={s.input}
        placeholderTextColor="#8291A6"
      />
    </View>
  );
}
async function saveTemplate() {
  if (Platform.OS === "web") {
    const url = URL.createObjectURL(
      new Blob([template], { type: "text/csv;charset=utf-8" }),
    );
    const a = document.createElement("a");
    a.href = url;
    a.download = "sales-template.csv";
    a.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
  } else {
    const file = new File(Paths.cache, "sales-template.csv");
    file.write(template);
    if (await Sharing.isAvailableAsync())
      await Sharing.shareAsync(file.uri, {
        mimeType: "text/csv",
        UTI: "public.comma-separated-values-text",
      });
    else
      throw new Error(
        "Bu cihazda paylaşım açılamadı. Aşağıdaki şablon metnini kullanabilirsiniz.",
      );
  }
}
export function StoreWorkspace({
  onClose,
  renderReport,
  onOpenAccountLink,
  initialStoreId,
}: {
  onClose: () => void;
  initialStoreId?: string | null;
  onOpenAccountLink: (link: string, apiBase: string) => void;
  renderReport: (r: Report) => React.ReactNode;
}) {
  const defaultBase =
    process.env.EXPO_PUBLIC_STORE_API_URL ??
    (Platform.OS === "web" && __DEV__ ? "http://localhost:5156" : "");
  const [base, setBase] = useState(defaultBase);
  const [address, setAddress] = useState(defaultBase);
  const [settings, setSettings] = useState(false);
  const [client, setClient] = useState<StoreClient | null>(null);
  const [account, setAccount] = useState<{ id: string; email: string } | null>(
    null,
  );
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const [error, setError] = useState("");
  const [stores, setStores] = useState<Store[]>([]);
  const [creating, setCreating] = useState(false);
  const [store, setStore] = useState<Store | null>(null);
  const [connectionBusy, setConnectionBusy] = useState(false);
  useEffect(() => setConnectionBusy(false), [client, account?.id, store?.id]);
  const [report, setReport] = useState<Report | null>(null);
  const [shopifyAvailable, setShopifyAvailable] = useState<boolean | null>(null);
  const [selectedPlatform, setSelectedPlatform] = useState<IntegrationPlatform>("trendyol");
  const choosePlatform = React.useCallback(
    (platform: IntegrationPlatform) => {
      setSelectedPlatform(platform);
      if (Platform.OS === "web" && store?.id) {
        try { window.localStorage.setItem(`commerce.platform.${store.id}`, platform); } catch {}
      }
    },
    [store?.id],
  );
  useEffect(() => {
    if (Platform.OS !== "web" || !store?.id) return;
    try {
      const saved = window.localStorage.getItem(`commerce.platform.${store.id}`) as IntegrationPlatform | null;
      if (saved && ["trendyol", "hepsiburada", "ikas", "woocommerce", "shopify", "etsy", "csv"].includes(saved)) {
        setSelectedPlatform(saved);
      }
    } catch {}
  }, [store?.id]);
  const [deleteAccountOpen, setDeleteAccountOpen] = useState(false);
  const [deletePassword, setDeletePassword] = useState("");
  const [pilotAvailable, setPilotAvailable] = useState(false);
  const [pilotReport, setPilotReport] = useState<ShopifyTestReport | null>(null);
  useEffect(() => {
    setShopifyAvailable(null);
    setPilotAvailable(false);
    setPilotReport(null);
  }, [client, account?.id, store?.id]);
  const [period, setPeriod] = useState("all");
  const [dataTab, setDataTab] = useState(false);
  const [preview, setPreview] = useState<Preview | null>(null);
  const [blockedPreview, setBlockedPreview] = useState<{ id: string; reason: string } | null>(null);
  const markStale = React.useCallback((id: string) => {
    setBlockedPreview({ id, reason: "Etkin rapor değişti." });
  }, []);
  useEffect(() => {
    if (!preview) return;
    const deadline = Date.parse(preview.expiresAt);
    const check = () => {
      if (!(Date.now() < deadline))
        setBlockedPreview({ id: preview.id, reason: "Önizlemenin süresi doldu." });
    };
    check();
    const timeout = setTimeout(check, Math.max(0, deadline - Date.now()));
    const subscription = AppState.addEventListener("change", state => { if (state === "active") check(); });
    return () => { clearTimeout(timeout); subscription.remove(); };
  }, [preview]);
  const previewProblem = preview && store && (
    store.version > preview.baseVersion ? "Etkin rapor değişti." :
    blockedPreview?.id === preview.id ? blockedPreview.reason : ""
  );
  const [fileName, setFileName] = useState("");
  const [watchJobId, setWatchJobId] = useState<string | null>(null);
  const [jobsRevision, setJobsRevision] = useState(0);
  const [mappingMemory, setMappingMemory] = useState<MappingMemory | null>(
    null,
  );
  const [accountExpanded, setAccountExpanded] = useState(false);
  const [storeSettings, setStoreSettings] = useState(false);
  const [pendingFile, setPendingFile] = useState<{
    id: number;
    bytes: Uint8Array;
    name: string;
  } | null>(null);
  const fileSequence = useRef(0);
  const [rowErrors, setRowErrors] = useState<ApiError["errors"]>([]);
  const [acknowledged, setAcknowledged] = useState(false);
  const [deleting, setDeleting] = useState(false);
  const visibleContext = useRef({
    client,
    storeId: store?.id,
    accountId: account?.id,
    previewId: preview?.jobId,
    hasFile: !!pendingFile,
  });
  visibleContext.current = {
    client,
    storeId: store?.id,
    accountId: account?.id,
    previewId: preview?.jobId,
    hasFile: !!pendingFile,
  };
  const generation = useRef(0);
  const running = useRef(false);
  useEffect(() => {
    const current = ++generation.current;
    setAccount(null);
    setStore(null);
    setStores([]);
    setReport(null);
    setPreview(null);
    setMappingMemory(null);
    setPendingFile(null);
    setError("");
    setMessage("");
    if (!base) {
      setClient(null);
      return;
    }
    let c: StoreClient;
    try {
      c = new StoreClient(base, Platform.OS === "web", sessionVault);
      setClient(c);
    } catch (e) {
      setClient(null);
      setError((e as Error).message);
      return;
    }
    setBusy(true);
    c.restore()
      .then(async (user) => {
        if (current !== generation.current) return;
        if (user) {
          const list = await c.stores();
          if (current === generation.current) {
            setAccount(user);
            setStores(list);
            const returned = list.find((item) => item.id === initialStoreId);
            if (returned) {
              setStore(returned);
              setSelectedPlatform("shopify");
              setDataTab(true);
            }
          }
        }
      })
      .catch((e) => {
        if (current === generation.current) setError(e.message);
      })
      .finally(() => {
        if (current === generation.current) setBusy(false);
      });
    return () => {
      ++generation.current;
    };
  }, [base, initialStoreId]);
  async function act(work: () => Promise<void>) {
    if (busy || running.current) return;
    running.current = true;
    setBusy(true);
    setError("");
    setMessage("");
    try {
      await work();
    } catch (e) {
      setError((e as Error).message);
      if (e instanceof ApiError) {
        setRowErrors(e.errors);
        if (preview && e.status === 410 && ["input_expired", "preview_expired"].includes(e.code)) {
          setBlockedPreview({ id: preview.id, reason: "Önizlemenin süresi doldu." });
          setAcknowledged(false);
        } else if ([409, 410].includes(e.status)) {
          setPreview(null);
          setMappingMemory(null);
          setPendingFile(null);
          setAcknowledged(false);
        }
        if (e.status === 401) {
          setAccount(null);
          setStores([]);
          setStore(null);
          setReport(null);
          setPreview(null);
          setMappingMemory(null);
          setPendingFile(null);
        }
      }
    } finally {
      running.current = false;
      setBusy(false);
    }
  }
  async function openStore(selected: Store, selectedPeriod = "all") {
    setStore(selected);
    setReport(null);
    setPreview(null);
    setMappingMemory(null);
    setPendingFile(null);
    setRowErrors([]);
    setAcknowledged(false);
    setDeleting(false);
    setStoreSettings(false);
    setWatchJobId(null);
    setPeriod(selectedPeriod);
    if (selected.activeImportId) {
      setDataTab(false);
      setReport(await client!.report(selected, selectedPeriod));
    } else setDataTab(true);
  }
  async function pickCsv() {
    if (!store || !account || !client) return;
    const isCurrent = () => visibleContext.current.storeId === store.id &&
      visibleContext.current.accountId === account.id && visibleContext.current.client === client;
    const result = await DocumentPicker.getDocumentAsync({
      type: [
        "text/csv",
        "text/comma-separated-values",
        "application/csv",
        "application/vnd.ms-excel",
        "text/plain",
      ],
      copyToCacheDirectory: true,
      multiple: false,
      base64: false,
    });
    if (result.canceled || !result.assets.length) return;
    const asset = result.assets[0];
    let copy: File | null = null;
    try {
      if (Platform.OS !== "web") copy = new File(asset.uri);
      if (!isCurrent()) return;
      if (!asset.name.toLowerCase().endsWith(".csv"))
        throw new Error("UTF-8 biçiminde bir .csv dosyası seçin.");
      if ((asset.size ?? 0) > 2 * 1024 * 1024)
        throw new Error("Dosya en fazla 2 MB olabilir.");
      let bytes: Uint8Array;
      if (Platform.OS === "web" && asset.file)
        bytes = new Uint8Array(await asset.file.arrayBuffer());
      else if (copy) {
        if (copy.size > 2 * 1024 * 1024)
          throw new Error("Dosya en fazla 2 MB olabilir.");
        bytes = await copy.bytes();
      } else throw new Error("Dosya okunamadı. Dosyayı tekrar seç.");
      if (bytes.length > 2 * 1024 * 1024)
        throw new Error("Dosya en fazla 2 MB olabilir.");
      if (!bytes.length) throw new Error("Seçtiğin dosya boş. Satış satırları içeren bir CSV seç.");
      if (!isCurrent()) return;
      if (preview?.jobId) {
        const previous = await client.cancelImport(store, preview.jobId);
        if (!isCurrent()) return;
        if (previous.status === "succeeded") setWatchJobId(previous.id);
        setJobsRevision(n => n + 1);
      }
      setPreview(null);
      setMappingMemory(null);
      setRowErrors([]);
      setAcknowledged(false);
      setFileName(asset.name);
      setPendingFile({ id: ++fileSequence.current, bytes, name: asset.name });
    } finally {
      if (Platform.OS === "web" && asset.uri.startsWith("blob:")) URL.revokeObjectURL(asset.uri);
      // Yalnızca dosya seçicinin önbellekte oluşturduğu kopyayı sil.
      if (
        copy &&
        copy.uri.startsWith(Paths.cache.uri.replace(/\/?$/, "/")) &&
        copy.exists
      )
        copy.delete();
    }
  }
  async function privacyChanged() {
    if (!client || !store || !account) return;
    const c = client, id = store.id, owner = account.id;
    const valid = () => visibleContext.current.client === c && visibleContext.current.storeId === id && visibleContext.current.accountId === owner;
    const list = await c.stores(); if (!valid()) return;
    const updated = list.find(item => item.id === id); if (!updated || updated.version === store.version) return;
    setReport(null); setPreview(null); setAcknowledged(false); setStores(list); setStore(updated);
    setMessage(updated.activeImportId ? "Mağazanın verileri güncellendi. Güncel raporun hazır." : "Etkin rapor temizlendi. Kalan siparişlerinle yeni bir aktarım hazırlayabilirsin.");
    if (!updated.activeImportId) setDataTab(true);
    else { const next = await c.report(updated, period); if (valid()) setReport(next); }
    setJobsRevision(n => n + 1);
  }
  async function importPublished(job: ImportJob) {
    if (!client || !store || !account || !job.result) return;
    const c = client,
      storeId = store.id,
      accountId = account.id;
    const valid = () =>
      visibleContext.current.client === c &&
      visibleContext.current.storeId === storeId &&
      visibleContext.current.accountId === accountId;
    const list = await c.stores();
    if (!valid()) return;
    const updated = list.find((x) => x.id === storeId);
    if (!updated) return;
    const nextReport = await c.report(updated, "all");
    if (!valid()) return;
    setStores(list);
    setStore(updated);
    setReport(nextReport);
    setPeriod("all");
    if (!visibleContext.current.hasFile && !visibleContext.current.previewId)
      setDataTab(false);
    const memory =
      job.result.mappingMemory === "saved"
        ? " Dosya düzeni bu mağaza için hatırlandı."
        : job.result.mappingMemory === "full"
          ? " Yeni dosya düzeni hatırlanamadı; kayıtlı düzen sınırına ulaşıldı."
          : "";
    setMessage(
      (job.result.alreadyPublished
        ? "Bu dosya zaten aktif. Satışlar çoğaltılmadı."
        : job.preview.source?.kind === "shopify" ? "Shopify satışların alındı. Raporların hazır."
        : "Satış dosyan aktarıldı. Raporların hazır.") + memory,
    );
  }
  const expireSession = React.useCallback(() => {
    setPendingFile(null);
    setPreview(null);
    setMappingMemory(null);
    setStore(null);
    setReport(null);
    setAccount(null);
    setStores([]);
    setWatchJobId(null);
  }, []);
  const showForm = account && (creating || stores.length === 0) && !store;
  const publishedTime = store && report ? storeTime(report.publishedAt, store.timeZone) : null;
  return (
    <SafeAreaView style={s.safe}>
      <View style={s.header}>
        <View>
          <Text style={s.brand}>Mağazam</Text>
          <Text style={s.kicker}>{!store?.activeImportId && pilotReport ? "TEST SİPARİŞLERİ · ÖZEL ALAN" : "MAĞAZANA ÖZEL"}</Text>
        </View>
        <Pressable
          accessibilityRole="button"
          onPress={onClose}
          accessibilityLabel="Örnek veriye dön"
        >
          <Text style={s.link}>Örnek veriye dön</Text>
        </Pressable>
      </View>
      <ScrollView
        contentContainerStyle={s.content}
        keyboardShouldPersistTaps="handled"
        automaticallyAdjustKeyboardInsets
      >
        {error ? (
          <View style={s.error} accessibilityRole="alert">
            <Text style={s.errorText}>{error}</Text>
          </View>
        ) : null}
        {message ? (
          <View style={s.success}>
            <Text style={s.body}>{message}</Text>
          </View>
        ) : null}
        {busy ? (
          <View style={s.busy}>
            <ActivityIndicator color="#087F72" />
            <Text style={s.body}>İşlem sürüyor…</Text>
          </View>
        ) : null}
        {!account ? (
          <>
            <Text style={s.title}>Mağazanın gerçek resmini gör.</Text>
            <Text style={s.body}>
              Satış dosyanı ekle; geliri, ürünleri ve müşteri alışkanlıklarını
              kendi verilerinle izle.
            </Text>
            <AccountAccess
              client={client}
              onOpenLink={onOpenAccountLink}
              onAuthenticated={async (user) => {
                const list = await client!.stores();
                setAccount(user);
                setStores(list);
                const returned = list.find(
                  (item) => item.id === initialStoreId,
                );
                if (returned) {
                  setStore(returned);
                  setDataTab(true);
                }
                setError("");
              }}
            />
            {!client ? (
              <View style={s.note}>
                <Text style={s.heading}>Mağaza bağlantısı hazırlanıyor</Text>
                <Text style={s.body}>
                  Bu sürümde örnek veriyi hemen inceleyebilirsin. Mağaza hesabı
                  için uygulamanın sunucu bağlantısının yapılandırılması
                  gerekiyor.
                </Text>
              </View>
            ) : null}
            {__DEV__ && (
              <Pressable onPress={() => setSettings(!settings)}>
                <Text style={s.link}>
                  Geliştirici bağlantı ayarları {settings ? "−" : "+"}
                </Text>
              </Pressable>
            )}
            {__DEV__ && settings ? (
              <View style={s.card}>
                <Field
                  label="HTTPS API adresi"
                  value={address}
                  onChangeText={setAddress}
                  autoCapitalize="none"
                  keyboardType="url"
                  placeholder="https://api.example.com"
                />
                <Button
                  label="Bağlantıyı kullan"
                  disabled={busy}
                  action={() => setBase(address.trim())}
                />
                <Text style={s.small}>
                  Parolalar telefon üzerinden HTTP adresine gönderilmez. Web
                  geliştirmesinde localhost kullanılabilir.
                </Text>
              </View>
            ) : null}
          </>
        ) : (
          <>
            {!store ? (
              <>
                <Text style={s.title}>
                  {stores.length ? "Mağazaların" : "İlk mağazanı oluşturalım."}
                </Text>
                <Text style={s.body}>
                  Her mağazanın para birimi ve satış geçmişi ayrı tutulur.
                </Text>
                {stores.map((item) => (
                  <Pressable
                    key={item.id}
                    style={s.card}
                    onPress={() => act(() => openStore(item))}
                  >
                    <Text style={s.heading}>{item.name} →</Text>
                    <Text style={s.body}>
                      {item.currency} · {item.timeZone}
                    </Text>
                    <Text style={s.small}>
                      {item.version
                        ? `Veri sürümü ${item.version}`
                        : "Henüz satış dosyası yok"}
                    </Text>
                  </Pressable>
                ))}
                {!showForm ? (
                  <Button
                    label="Yeni mağaza oluştur"
                    disabled={busy}
                    action={() => setCreating(true)}
                  />
                ) : null}
                {showForm ? (
                  <StoreSetupForm disabled={busy} onCreate={(name, currency, zone) => act(async () => {
                    const created = await client!.create(name, currency, zone);
                    setStores(await client!.stores());
                    setCreating(false);
                    await openStore(created);
                  })} />
                ) : null}
              </>
            ) : (
              <>
                <Pressable
                  onPress={() => {
                    setStore(null);
                    setReport(null);
                    setPreview(null);
                    setMappingMemory(null);
                    setPendingFile(null);
                    setError("");
                    setMessage("");
                  }}
                >
                  <Text style={s.link}>← Mağazalarım</Text>
                </Pressable>
                <Text style={s.title}>{store.name}</Text>
                <Text style={s.body}>
                  {store.currency} · {store.timeZone}
                </Text>
                <View style={s.choices}>
                  <Button
                    label="Raporlar"
                    disabled={busy || (!store.activeImportId && !pilotAvailable)}
                    secondary={dataTab}
                    action={() => act(async () => {
                      if (store.activeImportId) return openStore(store);
                      if (!client || !pilotAvailable) return;
                      const result = await client.previewShopifyTestOrders(store);
                      const current = visibleContext.current;
                      if (current.storeId === store.id && current.client === client && current.accountId === account.id) {
                        setPilotReport(result);
                        setDataTab(false);
                      }
                    })}
                  />
                  <Button
                    label={store.activeImportId ? "Bağlantı ve veri" : "Mağazanı bağla"}
                    secondary={!dataTab}
                    disabled={busy}
                    action={() => {
                      setDataTab(true);
                      setError("");
                    }}
                  />
                </View>
                <View style={(dataTab || report?.source?.kind !== "shopify") && { display: "none" }}>
                    {client ? (
                      <ShopifyConnectionCard
                        key={`connection-compact:${account.id}:${store.id}:${base}`}
                        client={client}
                        store={store}
                        disabled={busy || !!pendingFile || !!preview}
                        compact={true}
                        onBusyChange={setConnectionBusy}
                        onManageConnection={() => { choosePlatform("shopify"); setDataTab(true); }}
                        onSessionExpired={expireSession}
                        onImportStarted={(job) => {
                          setWatchJobId(job.id);
                          setJobsRevision((n) => n + 1);
                        }}
                        onStoreUpdated={(updated) => { setStore(updated); setStores(items => items.map(item => item.id === updated.id ? updated : item)); }}
                        onPilotAvailability={setPilotAvailable}
                        onAuthorize={(url) => {
                          if (Platform.OS === "web")
                            window.location.assign(url);
                        }}
                      />
                    ) : null}
                </View>
                <View style={!dataTab && { display: "none" }}>
                {client && (
                  <ImportJobsPanel
                    key={`${account.id}:${store.id}`}
                    client={client}
                    store={store}
                    visiblePreviewId={preview?.jobId}
                    watchId={watchJobId}
                    revision={jobsRevision}
                    disabled={busy || connectionBusy}
                    autoResume={dataTab && selectedPlatform === "shopify" && !pendingFile && !preview && !busy && !connectionBusy}
                    onPublished={importPublished}
                    onSessionExpired={expireSession}
                    onResume={(job) => {
                      setPreview(jobPreview(job));
                      setPendingFile(null);
                      setMappingMemory(job.hasMapping ? { remember: true } : null);
                      setFileName(job.preview.source ? "Shopify siparişleri" : "Kaydedilen satış dosyası");
                      setAcknowledged(false);
                      setDataTab(true);
                      setError("");
                    }}
                  />
                )}
                </View>
                {client && <View style={!dataTab && { display: "none" }}><ShopifyPrivacyPanel key={`privacy:${account.id}:${store.id}:${base}`} client={client} store={store} onSessionExpired={expireSession} onDataChanged={privacyChanged} /></View>}
                {dataTab ? (
                  <>
                    <StoreIntegrationsHub
                      selected={pendingFile || preview ? "csv" : selectedPlatform}
                      onSelect={choosePlatform}
                      shopifyAvailable={shopifyAvailable}
                    >
                      {client && !(pendingFile || preview) && selectedPlatform === "trendyol" ? (
                        <TrendyolConnectionCard
                          key={`trendyol:${account.id}:${store.id}:${base}`}
                          client={client}
                          store={store}
                          disabled={busy}
                          onSessionExpired={expireSession}
                          onSynced={() => {
                            void act(async () => {
                              const list = await client.stores();
                              const refreshed = list.find((item) => item.id === store.id) ?? store;
                              setStores(list);
                              setStore(refreshed);
                              await openStore(refreshed);
                            });
                          }}
                        />
                      ) : null}
                      {client && !(pendingFile || preview) && selectedPlatform === "woocommerce" ? (
                        <WooCommerceConnectionCard
                          key={`woocommerce:${account.id}:${store.id}:${base}`}
                          client={client}
                          store={store}
                          disabled={busy}
                          onSessionExpired={expireSession}
                          onSynced={() => {
                            void act(async () => {
                              const list = await client.stores();
                              const refreshed = list.find((item) => item.id === store.id) ?? store;
                              setStores(list);
                              setStore(refreshed);
                              await openStore(refreshed);
                            });
                          }}
                        />
                      ) : null}
                      {client && !(pendingFile || preview) && selectedPlatform === "ikas" ? (
                        <IkasConnectionCard
                          key={`ikas:${account.id}:${store.id}:${base}`}
                          client={client}
                          store={store}
                          disabled={busy}
                          onSessionExpired={expireSession}
                          onSynced={() => {
                            void act(async () => {
                              const list = await client.stores();
                              const refreshed = list.find((item) => item.id === store.id) ?? store;
                              setStores(list);
                              setStore(refreshed);
                              await openStore(refreshed);
                            });
                          }}
                        />
                      ) : null}
                      {client && !(pendingFile || preview) && selectedPlatform === "hepsiburada" ? (
                        <HepsiburadaConnectionCard
                          key={`hepsiburada:${account.id}:${store.id}:${base}`}
                          client={client}
                          store={store}
                          disabled={busy}
                          onSessionExpired={expireSession}
                          onSynced={() => {
                            void act(async () => {
                              const list = await client.stores();
                              const refreshed = list.find((item) => item.id === store.id) ?? store;
                              setStores(list);
                              setStore(refreshed);
                              await openStore(refreshed);
                            });
                          }}
                        />
                      ) : null}
                      {client && !(pendingFile || preview) && selectedPlatform === "etsy" ? (
                        <EtsyConnectionCard
                          key={`etsy:${account.id}:${store.id}:${base}`}
                          client={client}
                          store={store}
                          disabled={busy}
                          onSessionExpired={expireSession}
                          onSynced={() => {
                            void act(async () => {
                              const list = await client.stores();
                              const refreshed = list.find((item) => item.id === store.id) ?? store;
                              setStores(list);
                              setStore(refreshed);
                              await openStore(refreshed);
                            });
                          }}
                        />
                      ) : null}
                      {client ? (
                        <View style={((pendingFile || preview) || selectedPlatform !== "shopify") && { display: "none" }}>
                          <ShopifyConnectionCard
                            key={`connection:${account.id}:${store.id}:${base}`}
                            client={client}
                            store={store}
                            disabled={busy}
                            onAvailabilityChange={setShopifyAvailable}
                            onSessionExpired={expireSession}
                            onImportStarted={(job) => {
                              setWatchJobId(job.id);
                              setJobsRevision((n) => n + 1);
                            }}
                            onStoreUpdated={(updated) => { setStore(updated); setStores(items => items.map(item => item.id === updated.id ? updated : item)); }}
                            onPilotAvailability={setPilotAvailable}
                            onAuthorize={(url) => {
                              if (Platform.OS === "web")
                                window.location.assign(url);
                            }}
                          />
                        </View>
                      ) : null}
                    </StoreIntegrationsHub>
                    {pendingFile || preview ? (
                      <Pressable
                        accessibilityRole="button"
                        disabled={busy}
                        onPress={() => act(pickCsv)}
                      >
                        <Text style={s.link}>Başka dosya seç</Text>
                      </Pressable>
                    ) : selectedPlatform === "csv" ? (
                      <View style={s.card}>
                        <Text style={s.small}>MANUEL AKTARIM · İSTEĞE BAĞLI</Text>
                        <Text style={s.heading}>
                          CSV dosyası ile içe aktar
                        </Text>
                        <Text style={s.body}>
                          Otomatik entegrasyon yerine kendi CSV satış dosyanı
                          yükleyebilir veya örnek veriyle raporları hemen
                          deneyebilirsin.
                        </Text>
                        <Button
                          label="CSV dosyamı seç"
                          disabled={busy}
                          action={() => act(pickCsv)}
                          secondary={true}
                        />
                        <Text style={s.small}>
                          Tam satış geçmişini içeren UTF-8 CSV. En fazla 2
                          MB / 10.000 satır. Müşteri adı, e-posta, adres
                          veya kart bilgisi ekleme.
                        </Text>
                        <Pressable
                          accessibilityRole="button"
                          disabled={busy}
                          onPress={() => act(saveTemplate)}
                        >
                          <Text style={s.link}>CSV şablonunu indir</Text>
                        </Pressable>
                        {!store.activeImportId && (
                          <Pressable
                            accessibilityRole="button"
                            disabled={busy}
                            onPress={() =>
                              act(async () => {
                                setAcknowledged(false);
                                setPendingFile(null);
                                setMappingMemory(null);
                                setRowErrors([]);
                                setFileName(
                                  "ornek-satislar.csv — kurgu veriler",
                                );
                                setPreview(
                                  await client!.prepareTemplate(
                                    store,
                                    sampleSales,
                                  ),
                                );
                              })
                            }
                          >
                            <Text style={s.link}>
                              Örnek CSV ile akışı dene
                            </Text>
                          </Pressable>
                        )}
                      </View>
                    ) : null}
                    {pendingFile && client ? (
                      <CsvMappingEditor
                        key={`${store.id}:${pendingFile.id}`}
                        client={client}
                        store={store}
                        bytes={pendingFile.bytes}
                        fileName={pendingFile.name}
                        disabled={busy}
                        needsRenewal={!!previewProblem}
                        onInvalidate={() => {
                          setPreview(null);
                          setMappingMemory(null);
                          setAcknowledged(false);
                        }}
                        onPreview={(next, memory) => {
                          setPreview(next);
                          setMappingMemory(memory);
                          setAcknowledged(false);
                          setRowErrors([]);
                          setJobsRevision((n) => n + 1);
                        }}
                        onRememberChange={(remember) =>
                          setMappingMemory((previous) =>
                            previous ? { ...previous, remember } : null,
                          )
                        }
                        onSessionExpired={() => {
                          setPendingFile(null);
                          setPreview(null);
                          setMappingMemory(null);
                          setStore(null);
                          setReport(null);
                          setAccount(null);
                          setStores([]);
                        }}
                      />
                    ) : null}
                    <ImportErrors errors={rowErrors} />
                    {preview ? (
                      <View style={s.card}>
                        <Text style={s.heading}>Sonucu kontrol et</Text>
                        {preview.source ? <ImportSourceNotice source={preview.source} timeZone={store.timeZone} /> : null}
                        {!pendingFile && (
                          <Text style={s.body}>
                            {fileName} · {preview.rows} satır
                          </Text>
                        )}
                        {!pendingFile && mappingMemory ? (
                          <ImportCheck
                            label="Bu mağaza için dosya düzenini hatırla"
                            checked={mappingMemory.remember}
                            disabled={busy}
                            onChange={() =>
                              setMappingMemory({
                                remember: !mappingMemory.remember,
                              })
                            }
                          />
                        ) : null}
                        {previewProblem ? <Text accessibilityRole="alert" style={s.body}>
                          {previewProblem} {pendingFile ? "Aynı dosya ve seçimlerle önizlemeyi yenile." : preview.source ? "Shopify siparişlerini yeniden alıp kontrol et." : "Yeni bir önizleme için satış dosyanı tekrar seç."}
                        </Text> : client && preview.baseVersion > 0 ? (
                          <PreviewComparison key={`${base}:${account.id}:${store.id}:${preview.id}:${preview.baseVersion}`}
                            client={client} store={store} preview={preview} report={report} onSessionExpired={expireSession} onStale={markStale} />
                        ) : null}
                        <View style={s.previewTotal}>
                          <Text style={s.body}>{preview.taxes ? "Vergi hariç net ürün satışı" : "Net ürün satışı"}</Text>
                          <Text style={s.totalValue}>
                            {money(preview.netSales, false, store.currency)}
                          </Text>
                        </View>
                        {[
                          ["Ödenmiş sipariş", String(preview.paidOrders)],
                          [
                            "Brüt satış",
                            money(preview.grossSales, false, store.currency),
                          ],
                          [
                            "İade",
                            money(preview.refunds, false, store.currency),
                          ],
                          [
                            "Bekleyen / iptal satırı",
                            `${preview.pendingRows} / ${preview.cancelledRows}`,
                          ],
                          [
                            "Müşteri kodu eksik satış satırı",
                            String(preview.anonymousRows),
                          ],
                        ].map(([label, value]) => (
                          <View key={label} style={s.summaryRow}>
                            <Text style={s.body}>{label}</Text>
                            <Text style={s.label}>{value}</Text>
                          </View>
                        ))}
                        {preview.taxes ? <ProductTaxDetails taxes={preview.taxes} formatMoney={value => money(value, false, store.currency)} /> : null}
                        {!previewProblem && <Text style={s.small}>
                          Önizleme{" "}
                          {new Date(preview.expiresAt).toLocaleString("tr-TR", {
                            day: "2-digit",
                            month: "2-digit",
                            hour: "2-digit",
                            minute: "2-digit",
                          })}{" "}
                          tarihine kadar geçerli. Şu anda raporların değişmedi.
                        </Text>}
                        <Pressable
                          accessibilityRole="checkbox"
                          disabled={!!previewProblem}
                          accessibilityState={{ checked: acknowledged && !previewProblem, disabled: !!previewProblem }}
                          aria-checked={acknowledged && !previewProblem}
                          onPress={() => setAcknowledged(!acknowledged)}
                          style={s.note}
                        >
                          <Text style={s.body}>
                            {acknowledged && !previewProblem ? "☑" : "☐"}{" "}
                            {preview.source ? "Bu Shopify mağazasının siparişleri kayıtlı Shopify geçmişiyle birleştirilir. Aynı sipariş ikinci kez eklenmez. CSV raporum varsa bu görünümün yerini Shopify geçmişi alır." : "Bu dosya tam satış geçmişimdir. Onayladığımda aktif raporların bu dosyayla değişeceğini biliyorum."}
                          </Text>
                        </Pressable>
                        <Button
                          label="Onayla ve raporları oluştur"
                          disabled={busy || !acknowledged || !!previewProblem}
                          action={() =>
                            act(async () => {
                              if (!(Date.now() < Date.parse(preview.expiresAt))) {
                                setBlockedPreview({ id: preview.id, reason: "Önizlemenin süresi doldu." });
                                return;
                              }
                              if (preview.jobId) {
                                await client!.queueImport(
                                  store,
                                  preview.jobId,
                                  mappingMemory?.remember ?? false,
                                );
                                setWatchJobId(preview.jobId);
                                setJobsRevision((n) => n + 1);
                                setPreview(null);
                                setPendingFile(null);
                                setMappingMemory(null);
                                setAcknowledged(false);
                                setMessage(
                                  "Aktarım onaylandı. Raporların hazırlanırken bu ekranı kapatabilirsin.",
                                );
                                return;
                              }
                              const result = await client!.confirm(
                                store,
                                preview.id,
                                mappingMemory?.remember ?? false,
                              );
                              const memoryNotice =
                                result.mappingMemory === "saved"
                                  ? "Dosya düzeni bu mağaza için hatırlandı."
                                  : result.mappingMemory === "full"
                                    ? "Yeni dosya düzeni hatırlanamadı; kayıtlı düzen sınırına ulaşıldı."
                                    : result.mappingMemory === "unavailable"
                                      ? "Dosya düzeni bu kez hatırlanamadı; sonraki yüklemede yeniden tanınacak."
                                      : "";
                              const list = await client!.stores();
                              setStores(list);
                              await openStore(
                                list.find((x) => x.id === store.id)!,
                              );
                              setMessage(
                                (result.alreadyPublished
                                  ? "Bu dosya zaten aktif. Satışlar çoğaltılmadı."
                                  : fileName.includes("kurgu")
                                    ? "Kurgu örnek veriler aktarıldı. Bu raporlar akışı denemek içindir; gerçek mağaza satışları değildir."
                                    : "Satış dosyan aktarıldı. Raporların hazır.") +
                                  (memoryNotice ? " " + memoryNotice : ""),
                              );
                            })
                          }
                        />
                        <Button
                          label="Önizlemeyi iptal et"
                          secondary
                          disabled={busy}
                          action={() =>
                            void act(async () => {
                              if (preview.jobId) {
                                const result = await client!.cancelImport(
                                  store,
                                  preview.jobId,
                                );
                                if (result.status === "succeeded")
                                  setWatchJobId(result.id);
                              }
                              setPreview(null);
                              setMappingMemory(null);
                              setPendingFile(null);
                              setAcknowledged(false);
                              setJobsRevision((n) => n + 1);
                            })
                          }
                        />
                      </View>
                    ) : null}
                    <Pressable
                      accessibilityRole="button"
                      accessibilityState={{ expanded: storeSettings }}
                      aria-expanded={storeSettings}
                      onPress={() => setStoreSettings(!storeSettings)}
                    >
                      <Text style={s.link}>
                        {storeSettings
                          ? "Mağaza ayarlarını kapat"
                          : "Mağaza ayarları"}
                      </Text>
                    </Pressable>
                    {storeSettings && (
                      <View style={s.card}>
                        <Text style={s.small}>Veri sürümü {store.version}</Text>
                        <Text style={s.heading}>Mağazayı sil</Text>
                        <Text style={s.body}>
                          Bu mağazanın tüm veri sürümleri kalıcı olarak silinir.
                        </Text>
                        {!deleting ? (
                          <Button
                            label="Silme seçeneklerini aç"
                            secondary
                            action={() => setDeleting(true)}
                          />
                        ) : (
                          <>
                            <Button
                              label="Evet, mağazayı ve verilerini sil"
                              disabled={busy}
                              action={() =>
                                act(async () => {
                                  await client!.delete(store);
                                  setStore(null);
                                  setReport(null);
                                  setPreview(null);
                                  setMappingMemory(null);
                                  setPendingFile(null);
                                  setStores(await client!.stores());
                                  setMessage(
                                    "Mağaza ve satış verileri silindi.",
                                  );
                                })
                              }
                            />
                            <Button
                              label="Vazgeç"
                              secondary
                              action={() => setDeleting(false)}
                            />
                          </>
                        )}
                      </View>
                    )}
                  </>
                ) : (
                  <>
                    {!store.activeImportId && pilotReport && (
                      <View style={s.card}>
                        <Text style={s.heading}>Test verisi · Son 30 gün</Text>
                        <Text style={s.label}>İadeler sonrası satış</Text>
                        <Text style={s.title}>{money(pilotReport.netSales, false, pilotReport.currency)}</Text>
                        <View style={s.summaryRow}>
                          <Text style={s.body}>Ürün satışı</Text>
                          <Text style={s.label}>{money(pilotReport.grossSales, false, pilotReport.currency)}</Text>
                        </View>
                        <View style={s.summaryRow}>
                          <Text style={s.body}>Ürün iadesi</Text>
                          <Text style={s.label}>{money(pilotReport.refunds, false, pilotReport.currency)}</Text>
                        </View>
                        {pilotReport.units > 0 && pilotReport.refundedUnits === pilotReport.units && pilotReport.netSales === 0 && (
                          <Text style={s.label}>{pilotReport.paidOrders} siparişte satılan {pilotReport.units} ürünün tamamı iade edildi.</Text>
                        )}
                        <Text style={s.body}>Ödeme alınan sipariş: {pilotReport.paidOrders}</Text>
                        <Text style={s.body}>Sipariş edilen adet: {pilotReport.units}</Text>
                        <Text style={s.body}>İade edilen adet: {pilotReport.refundedUnits}</Text>
                      </View>
                    )}
                    {report ? (
                      <>
                        <ScrollView
                          horizontal
                          showsHorizontalScrollIndicator={false}
                          contentContainerStyle={s.periods}
                        >
                          {(report.periods ?? []).map((p) => (
                            <Pressable
                              key={p}
                              disabled={busy}
                              onPress={() => act(() => openStore(store, p))}
                              style={[s.choice, p === period && s.activeChoice]}
                            >
                              <Text style={s.choiceText}>
                                {p === "all" ? "Tüm dönem" : monthName(p)}
                              </Text>
                            </Pressable>
                          ))}
                        </ScrollView>
                        <Text style={s.small}>Rapor başlangıcı: {report.startDate}</Text>
                        <Text style={s.small}>
                          {report.source ? "Shopify raporu" : "CSV raporu"} · {store.timeZone}
                          {publishedTime && ` · Yayımlanma: ${publishedTime}`}
                        </Text>
                        {report.source ? <ImportSourceNotice source={report.source} timeZone={store.timeZone} /> : null}
                        {renderReport(report)}
                      </>
                    ) : !busy && store.activeImportId ? (
                      <Button
                        label="Raporu tekrar yükle"
                        action={() => act(() => openStore(store, period))}
                      />
                    ) : null}
                  </>
                )}
              </>
            )}
            <View style={s.account}>
              <Pressable
                accessibilityRole="button"
                accessibilityState={{ expanded: accountExpanded }}
                onPress={() => setAccountExpanded(value => !value)}
                style={{ minHeight: 44, justifyContent: "center" }}
              >
                <Text style={s.link}>{accountExpanded ? "Hesabım −" : "Hesabım +"}</Text>
              </Pressable>
              {accountExpanded && <>
              <Text style={s.small}>{account.email}</Text>
              {client ? <SubscriptionCard client={client} storeCount={stores.length} /> : null}
              <Text style={s.small}>
                Çıkış, sunucuya ulaşıldığında bu hesabın tüm cihazlardaki
                oturumlarını sonlandırır.
              </Text>
              <Button
                label="Çıkış yap"
                secondary
                disabled={busy}
                action={() =>
                  act(async () => {
                    setReport(null);
                    setPreview(null);
                    setMappingMemory(null);
                    setPendingFile(null);
                    setStore(null);
                    try {
                      await client!.logout();
                      setStores([]);
                      setAccount(null);
                    } catch (e) {
                      if (Platform.OS !== "web") {
                        setStores([]);
                        setAccount(null);
                      }
                      throw e;
                    }
                  })
                }
              />
              {!deleteAccountOpen ? (
                <Pressable
                  accessibilityRole="button"
                  disabled={busy}
                  onPress={() => {
                    setDeleteAccountOpen(true);
                    setDeletePassword("");
                  }}
                  style={{ paddingTop: 6 }}
                >
                  <Text style={[s.link, { color: "#A73B32" }]}>
                    Hesabımı kalıcı olarak sil
                  </Text>
                </Pressable>
              ) : (
                <View style={{ gap: 8, paddingTop: 8 }}>
                  <Text style={[s.small, { color: "#A73B32" }]}>
                    Bu işlem hesabını, tüm mağazalarını, şifreli API anahtarlarını
                    ve satış verilerini geri dönüşsüz siler. Onaylamak için
                    mevcut parolanı yaz.
                  </Text>
                  <Field
                    label="Mevcut parolan"
                    value={deletePassword}
                    onChangeText={setDeletePassword}
                    secureTextEntry
                    editable={!busy}
                  />
                  <Button
                    label="Hesabımı kalıcı olarak sil"
                    disabled={busy || deletePassword.length < 12}
                    action={() =>
                      act(async () => {
                        await client!.deleteAccount(deletePassword);
                        setDeletePassword("");
                        setDeleteAccountOpen(false);
                        setReport(null);
                        setPreview(null);
                        setMappingMemory(null);
                        setPendingFile(null);
                        setStore(null);
                        setStores([]);
                        setAccount(null);
                      })
                    }
                  />
                  <Pressable
                    accessibilityRole="button"
                    disabled={busy}
                    onPress={() => {
                      setDeleteAccountOpen(false);
                      setDeletePassword("");
                    }}
                  >
                    <Text style={s.link}>Vazgeç</Text>
                  </Pressable>
                </View>
              )}
              </>}
            </View>
          </>
        )}
      </ScrollView>
    </SafeAreaView>
  );
}
const s = StyleSheet.create({
  previewTotal: { gap: 8, paddingVertical: 12 },
  totalValue: { color: "#14233C", fontSize: 32, fontWeight: "700" },
  safe: {
    flex: 1,
    backgroundColor: "#F4F7FB",
    width: "100%",
    maxWidth: 600,
    alignSelf: "center",
  },
  header: {
    padding: 24,
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    gap: 8,
    borderBottomWidth: 1,
    borderBottomColor: "#E5ECF3",
  },
  brand: { fontSize: 25, fontWeight: "800", color: "#14233C" },
  kicker: {
    color: "#087F72",
    fontSize: 9,
    fontWeight: "800",
    letterSpacing: 1.4,
    marginTop: 5,
  },
  content: { padding: 24, paddingBottom: 60, gap: 20 },
  title: {
    fontSize: 30,
    fontWeight: "800",
    color: "#14233C",
    letterSpacing: -0.7,
  },
  heading: { fontSize: 19, fontWeight: "700", color: "#14233C" },
  body: { fontSize: 14, lineHeight: 23, color: "#647993" },
  small: { fontSize: 12, color: "#718198", lineHeight: 20 },
  label: { fontSize: 13, fontWeight: "600", color: "#14233C" },
  card: {
    backgroundColor: "white",
    borderColor: "#E5ECF3",
    borderWidth: 1,
    borderRadius: 22,
    padding: 22,
    gap: 18,
  },
  input: {
    minHeight: 50,
    borderRadius: 12,
    borderWidth: 1,
    borderColor: "#DCE5EE",
    paddingHorizontal: 14,
    color: "#14233C",
    fontSize: 15,
    backgroundColor: "#FAFCFE",
  },
  button: {
    backgroundColor: "#087F72",
    borderRadius: 14,
    paddingVertical: 16,
    paddingHorizontal: 18,
    alignItems: "center",
    minHeight: 50,
  },
  secondary: { backgroundColor: "#E0F3ED" },
  buttonText: { color: "white", fontSize: 14, fontWeight: "700" },
  link: { color: "#087F72", fontSize: 13, fontWeight: "600" },
  choices: { flexDirection: "row", gap: 7, flexWrap: "wrap" },
  choice: {
    paddingVertical: 11,
    paddingHorizontal: 13,
    backgroundColor: "#EFF3F7",
    borderRadius: 10,
  },
  activeChoice: {
    backgroundColor: "#D0EEE4",
    borderWidth: 1,
    borderColor: "#A1D8C9",
  },
  choiceText: { color: "#234A53", fontSize: 12, fontWeight: "600" },
  wrap: { flexDirection: "row", flexWrap: "wrap", gap: 6 },
  note: { backgroundColor: "#E7F4EF", borderRadius: 14, padding: 16, gap: 8 },
  error: { backgroundColor: "#FCECE9", padding: 16, borderRadius: 12 },
  errorText: { color: "#9A3B32", lineHeight: 22, fontSize: 14 },
  success: { backgroundColor: "#DEF2E8", padding: 16, borderRadius: 12 },
  busy: { flexDirection: "row", gap: 10, alignItems: "center" },
  errorRow: {
    borderTopWidth: 1,
    borderTopColor: "#E5ECF3",
    paddingTop: 12,
    gap: 4,
  },
  summaryRow: {
    flexDirection: "row",
    justifyContent: "space-between",
    flexWrap: "wrap",
    gap: 10,
  },
  periods: { gap: 8 },
  account: {
    marginTop: 24,
    paddingTop: 20,
    borderTopWidth: 1,
    borderTopColor: "#DCE5EE",
    gap: 12,
  },
  template: { fontSize: 10, lineHeight: 16, color: "#718198" },
});

