import React, { useEffect, useRef, useState } from "react";
import { AppState, Pressable, StyleSheet, Text, View } from "react-native";
import {
  ApiError,
  type ImportJob,
  type Store,
  type StoreClient,
} from "../client";

const labels: Record<ImportJob["status"], string> = {
  preparing: "Shopify siparişleri sırada",
  fetching: "Shopify siparişlerin alınıyor",
  ready: "Önizleme hazır",
  queued: "Aktarım sırada",
  processing: "Raporların hazırlanıyor",
  succeeded: "Tamamlandı",
  failed: "Tamamlanamadı",
  cancelled: "İptal edildi",
  expired: "Süresi doldu",
};
const emptyShopifyTitle = "Son 60 günde aktarılacak gerçek sipariş yok";
const isEmptyShopify = (job: ImportJob) =>
  job.status === "failed" && job.errorCode === "shopify_empty";
const pending = (job: ImportJob) =>
  ["preparing", "fetching", "queued", "processing"].includes(job.status);
function Action({
  label,
  disabled,
  onPress,
}: {
  label: string;
  disabled: boolean;
  onPress: () => void;
}) {
  return (
    <Pressable
      accessibilityRole="button"
      disabled={disabled}
      accessibilityState={{ disabled }}
      style={s.action}
      onPress={onPress}
    >
      <Text style={s.link}>{label}</Text>
    </Pressable>
  );
}
export function ImportJobsPanel({
  client,
  store,
  visiblePreviewId,
  watchId,
  revision,
  disabled,
  onResume,
  onPublished,
  onSessionExpired,
  autoResume = false,
}: {
  client: StoreClient;
  store: Store;
  visiblePreviewId?: string;
  watchId: string | null;
  revision: number;
  disabled: boolean;
  onResume: (job: ImportJob) => void;
  onPublished: (job: ImportJob) => Promise<void>;
  onSessionExpired: () => void;
  autoResume?: boolean;
}) {
  const latestStore = useRef(store);
  latestStore.current = store;
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);
  const [jobs, setJobs] = useState<ImportJob[]>([]);
  const [expanded, setExpanded] = useState(false);
  const [error, setError] = useState("");
  const [working, setWorking] = useState(false);
  const [reload, setReload] = useState(0);
  const watched = useRef(new Set<string>());
  const notified = useRef(new Set<string>());
  const resumed = useRef(new Set<string>());
  const callbacks = useRef({ onPublished, onSessionExpired, onResume, autoResume, visiblePreviewId });
  callbacks.current = { onPublished, onSessionExpired, onResume, autoResume, visiblePreviewId };
  async function notifyPublished(job: ImportJob) {
    if (notified.current.has(job.id)) return;
    notified.current.add(job.id);
    try {
      await callbacks.current.onPublished(job);
    } catch (e) {
      notified.current.delete(job.id);
      throw e;
    }
  }
  useEffect(() => {
    watched.current.clear();
    notified.current.clear();
    resumed.current.clear();
    setJobs([]);
    setError("");
  }, [client, store.id]);
  useEffect(() => {
    if (watchId) watched.current.add(watchId);
  }, [watchId]);
  useEffect(() => {
    let active = true;
    let timer: ReturnType<typeof setTimeout> | undefined;
    let running = false;
    async function poll() {
      if (!active || running) return;
      if (AppState.currentState && AppState.currentState !== "active") {
        timer = setTimeout(poll, 2000);
        return;
      }
      running = true;
      let delay = 10_000;
      try {
        const list = await client.importJobs(store);
        if (!active) return;
        setJobs(list);
        setError("");
        for (const job of list) {
          if (job.id === watchId && job.status === "ready" && job.preview.source?.kind === "shopify"
            && callbacks.current.autoResume && callbacks.current.visiblePreviewId !== job.id && !resumed.current.has(job.id)) {
            resumed.current.add(job.id);
            callbacks.current.onResume(job);
          }
          if (pending(job)) {
            watched.current.add(job.id);
            delay = 2000;
          }
          if (
            job.status === "succeeded" &&
            (watched.current.has(job.id) ||
              (job.result !== null &&
                job.result.version > latestStore.current.version)) &&
            !notified.current.has(job.id)
          ) {
            await notifyPublished(job);
            if (!active) return;
          }
        }
      } catch (e) {
        if (!active) return;
        if (e instanceof ApiError && e.status === 401) {
          callbacks.current.onSessionExpired();
          return;
        }
        setError((e as Error).message);
        delay = e instanceof ApiError && e.status === 429 ? 60_000 : 15_000;
      } finally {
        running = false;
        if (active) timer = setTimeout(poll, delay);
      }
    }
    void poll();
    return () => {
      active = false;
      if (timer) clearTimeout(timer);
    };
  }, [client, store.id, revision, reload, watchId]);
  async function command(job: ImportJob, kind: "cancel" | "retry") {
    if (disabled || working) return;
    setWorking(true);
    setError("");
    try {
      const result =
        kind === "cancel"
          ? await client.cancelImport(store, job.id)
          : await client.retryImport(store, job.id);
      if (!mounted.current) return;
      if (pending(result)) watched.current.add(result.id);
      if (result.status === "succeeded") await notifyPublished(result);
      setReload((n) => n + 1);
    } catch (e) {
      if (!mounted.current) return;
      setError((e as Error).message);
      if (e instanceof ApiError && e.status === 401)
        callbacks.current.onSessionExpired();
    } finally {
      setWorking(false);
    }
  }
  const locked = disabled || working;
  const recoverable = jobs.filter(
    (job) => job.status === "ready" && job.id !== visiblePreviewId,
  );
  const activeJobs = jobs.filter(pending);
  const failed = jobs.find(
    (job) =>
      job.status === "failed" &&
      (watched.current.has(job.id) || job.id === jobs[0]?.id),
  );
  const history = jobs.filter((job) => job.status !== "ready" && !pending(job));
  if (!jobs.length && !error) return null;
  return (
    <View style={s.wrapper}>
      {error ? (
        <View style={s.card}>
          <Text style={s.error}>{error}</Text>
          <Action
            label="Aktarım durumunu yenile"
            disabled={locked}
            onPress={() => setReload((n) => n + 1)}
          />
        </View>
      ) : null}
      {activeJobs.map((job) => (
        <View key={job.id} style={s.progress} accessibilityLiveRegion="polite">
          <Text style={s.heading}>{job.automatic ? "Otomatik güncelleme sürüyor" : labels[job.status]}</Text>
          <Text style={s.body}>
            Bu ekranı kapatabilirsin. İşlem sunucuda devam eder; tamamlanana
            kadar mevcut raporların korunur.
          </Text>
          {job.errorCode === "temporary_failure" ? (
            <Text style={s.body}>
              Geçici sorun nedeniyle yeniden deneniyor.
            </Text>
          ) : null}
          <Action
            label="Aktarımı iptal et"
            disabled={locked}
            onPress={() => void command(job, "cancel")}
          />
        </View>
      ))}
      {recoverable.map((job) => (
        <View key={job.id} style={s.card}>
          <Text style={s.heading}>{job.preview.source ? "Shopify siparişlerin hazır" : "Hazır bir dosyan var"}</Text>
          <Text style={s.body}>
            {job.preview.rows} satır ·{" "}
            {new Date(job.createdAt).toLocaleString("tr-TR")}
          </Text>
          <Text style={s.body}>
            Sonucu inceleyip onaylayabilirsin. Şu anda raporların değişmedi.
          </Text>
          <View style={s.actions}>
            <Action
              label={job.preview.source ? "Siparişleri incele" : "Kaldığım yerden devam et"}
              disabled={locked}
              onPress={() => onResume(job)}
            />
            <Action
              label={job.preview.source ? "Önizlemeyi kaldır" : "Hazır dosyayı kaldır"}
              disabled={locked}
              onPress={() => void command(job, "cancel")}
            />
          </View>
        </View>
      ))}
      {failed && !expanded && isEmptyShopify(failed) ? (
        <View style={s.card} accessibilityLiveRegion="polite">
          <Text style={s.heading}>{emptyShopifyTitle}</Text>
        </View>
      ) : failed && !expanded ? (
        <View style={s.card} accessibilityLiveRegion="polite">
          <Text style={s.heading}>Aktarım tamamlanamadı</Text>
          <Text style={s.body}>
            {failed.canRetry
              ? "Geçici bir sorun oluştu. Aktarımı yeniden deneyebilirsin; mevcut raporların değişmedi."
              : failed.message}
          </Text>
          {failed.canRetry ? (
            <Action
              label="Yeniden dene"
              disabled={locked}
              onPress={() => void command(failed, "retry")}
            />
          ) : null}
        </View>
      ) : null}
      {history.length ? (
        <View style={s.card}>
          <Pressable
            accessibilityRole="button"
            accessibilityState={{ expanded }}
            aria-expanded={expanded}
            onPress={() => setExpanded(!expanded)}
          >
            <Text style={s.heading}>
              Aktarım geçmişi {expanded ? "−" : "+"}
            </Text>
            <Text style={s.body}>Son {history.length} işlem</Text>
          </Pressable>
          {expanded
            ? history.map((job) => (
                <View key={job.id} style={s.history}>
                  <Text style={s.label}>
                    {job.automatic ? "Otomatik · " : ""}{isEmptyShopify(job) ? emptyShopifyTitle : `${labels[job.status]} · ${job.preview.rows} satır`}
                  </Text>
                  <Text style={s.body}>
                    {new Date(job.createdAt).toLocaleString("tr-TR")}
                    {job.result ? ` · Veri sürümü ${job.result.version}` : ""}
                  </Text>
                  {(job.status === "failed" && !isEmptyShopify(job)) || job.status === "expired" ? (
                    <Text style={s.body}>
                      {job.canRetry
                        ? "Geçici sorun nedeniyle tamamlanamadı. Aynı dosyayı yeniden yüklemeden deneyebilirsin."
                        : job.message}
                    </Text>
                  ) : null}
                  {job.canRetry ? (
                    <View style={s.actions}>
                      <Action
                        label="Yeniden dene"
                        disabled={locked}
                        onPress={() => void command(job, "retry")}
                      />
                      <Action
                        label="Dosyayı kaldır"
                        disabled={locked}
                        onPress={() => void command(job, "cancel")}
                      />
                    </View>
                  ) : null}
                </View>
              ))
            : null}
        </View>
      ) : null}
    </View>
  );
}
const s = StyleSheet.create({
  wrapper: { gap: 12 },
  card: {
    backgroundColor: "white",
    borderColor: "#E0E8F0",
    borderWidth: 1,
    borderRadius: 20,
    padding: 20,
    gap: 10,
  },
  progress: {
    backgroundColor: "#E2F3ED",
    borderRadius: 18,
    padding: 20,
    gap: 10,
  },
  heading: { color: "#14233C", fontSize: 17, fontWeight: "700" },
  body: { color: "#627B95", lineHeight: 22, fontSize: 13 },
  label: { color: "#14233C", fontWeight: "600" },
  action: { paddingVertical: 12, minHeight: 44 },
  link: { color: "#087F72", fontWeight: "600" },
  actions: { flexDirection: "row", flexWrap: "wrap", columnGap: 20 },
  history: {
    paddingTop: 14,
    borderTopWidth: 1,
    borderColor: "#E7EDF4",
    gap: 8,
  },
  error: { color: "#B33D2D", lineHeight: 22 },
});

