import React, { useEffect, useRef, useState } from "react";
import {
  ActivityIndicator,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  View,
} from "react-native";
import {
  ApiError,
  type Preview,
  type Store,
  type StoreClient,
} from "../client";
import { ImportCheck, ImportChoice } from "./ImportControls";
import { ImportErrors } from "./ImportErrors";
import { ImportFields } from "./ImportFields";
import {
  compatibleProfile,
  mappingProblems,
  prepareImport,
  suggestStatuses,
  type CsvInspection,
  type CsvMappingDefinition,
  type CsvMappingProfile,
  type ImportPlan,
  type MappingMemory,
  type SalesField,
} from "./types";

const numericFields: SalesField[] = [
  "line_number",
  "quantity",
  "unit_price",
  "discount_amount",
  "refund_amount",
];
export function CsvMappingEditor({
  client,
  store,
  bytes,
  fileName,
  disabled,
  needsRenewal = false,
  onInvalidate,
  onPreview,
  onRememberChange,
  onSessionExpired,
}: {
  client: StoreClient;
  store: Store;
  bytes: Uint8Array;
  fileName: string;
  disabled: boolean;
  needsRenewal?: boolean;
  onInvalidate: () => void;
  onPreview: (preview: Preview, memory: MappingMemory) => void;
  onRememberChange: (remember: boolean) => void;
  onSessionExpired: () => void;
}) {
  const [inspection, setInspection] = useState<CsvInspection | null>(null);
  const [definition, setDefinition] = useState<CsvMappingDefinition | null>(
    null,
  );
  const [profiles, setProfiles] = useState<CsvMappingProfile[]>([]);
  const [profileId, setProfileId] = useState("");
  const [profileChoice, setProfileChoice] = useState(false);
  const [numberResolved, setNumberResolved] = useState(false);
  const [dateResolved, setDateResolved] = useState(false);
  const [advanced, setAdvanced] = useState(false);
  const [remember, setRemember] = useState(true);
  const rememberRef = useRef(true);
  const [hasPreview, setHasPreview] = useState(false);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");
  const [rowErrors, setRowErrors] = useState<ApiError["errors"]>([]);
  const preparedJob = useRef<string | null>(null);
  const cancelling = useRef<Promise<unknown>>(Promise.resolve());
  const generation = useRef(0);
  const running = useRef(false);
  const callbacks = useRef({
    onInvalidate,
    onPreview,
    onRememberChange,
    onSessionExpired,
  });
  callbacks.current = {
    onInvalidate,
    onPreview,
    onRememberChange,
    onSessionExpired,
  };
  const current = (sequence: number) => sequence === generation.current;
  function invalidate() {
    if (preparedJob.current) {
      const id = preparedJob.current;
      preparedJob.current = null;
      cancelling.current = cancelling.current.then(() =>
        client.cancelImport(store, id),
      );
      // Hata yutulmaz: sonraki önizleme iptal sonucunu bekler ve hatayı ekrana taşır.
      void cancelling.current.catch(() => {});
    }
    setHasPreview(false);
    callbacks.current.onInvalidate();
  }
  function fail(e: unknown) {
    if (e instanceof ApiError) {
      setRowErrors(e.errors);
      setError(e.errors.length ? "" : e.message);
      if (e.status === 401) callbacks.current.onSessionExpired();
    } else setError((e as Error).message);
  }
  function apply(plan: ImportPlan) {
    setDefinition(plan.definition);
    setProfileId(plan.profileId);
    setProfileChoice(plan.profileChoiceRequired);
    setNumberResolved(plan.numberResolved);
    setDateResolved(plan.dateResolved);
  }
  const ready = (plan: ImportPlan, i: CsvInspection) =>
    !plan.profileChoiceRequired &&
    plan.numberResolved &&
    plan.dateResolved &&
    !mappingProblems(plan.definition, i).length;
  async function preview(d: CsvMappingDefinition, sequence: number) {
    invalidate();
    const cancellation = cancelling.current;
    cancelling.current = Promise.resolve();
    await cancellation;
    const result = await client.prepareMapped(store, bytes, d);
    if (!current(sequence)) {
      if (result.jobId) await client.cancelImport(store, result.jobId);
      return;
    }
    preparedJob.current = result.jobId ?? null;
    setHasPreview(true);
    callbacks.current.onPreview(result, { remember: rememberRef.current });
  }
  async function inspect(delimiter: string, sequence: number) {
    invalidate();
    setError("");
    setRowErrors([]);
    const [result, saved] = await Promise.all([
      client.inspectCsv(store, bytes, delimiter),
      client.mappingProfiles(store),
    ]);
    if (!current(sequence)) return;
    const plan = prepareImport(result, saved);
    setInspection(result);
    setProfiles(saved);
    apply(plan);
    if (ready(plan, result)) await preview(plan.definition, sequence);
  }
  useEffect(() => {
    const sequence = ++generation.current;
    setBusy(true);
    inspect("auto", sequence)
      .catch((e) => {
        if (current(sequence)) fail(e);
      })
      .finally(() => {
        if (current(sequence)) setBusy(false);
      });
    return () => {
      ++generation.current;
    };
  }, [client, store.id, bytes]);
  async function act(work: (sequence: number) => Promise<void>) {
    if (disabled || busy || running.current) return;
    running.current = true;
    setBusy(true);
    setError("");
    setRowErrors([]);
    const sequence = generation.current;
    try {
      await work(sequence);
    } catch (e) {
      if (current(sequence)) fail(e);
    } finally {
      running.current = false;
      if (current(sequence)) setBusy(false);
    }
  }
  function change(next: CsvMappingDefinition) {
    setDefinition(next);
    setError("");
    setRowErrors([]);
    invalidate();
  }
  function column(field: SalesField, header: string) {
    if (!definition || !inspection) return;
    const columns = { ...definition.columns };
    if (header) columns[field] = header;
    else delete columns[field];
    const next = { ...definition, columns };
    if (field === "line_number" && header) next.generateLineNumbers = false;
    if (field === "discount_amount" && header) next.assumeZeroDiscounts = false;
    if (field === "refund_amount" && header) next.assumeZeroRefunds = false;
    if (field === "status") {
      next.defaultStatus = null;
      next.statusMappings = suggestStatuses(
        inspection.columnValues[header] ?? [],
      );
    }
    if (field === "ordered_at") setDateResolved(false);
    if (numericFields.includes(field)) setNumberResolved(false);
    change(next);
  }
  const locked = disabled || busy;
  if (!inspection || !definition)
    return (
      <View style={s.card}>
        <Text style={s.heading}>
          {busy ? "Dosyanı hazırlıyoruz…" : "Dosya okunamadı"}
        </Text>
        {busy ? (
          <>
            <ActivityIndicator color="#087F72" />
            <Text style={s.small}>
              Sütunları, tarihleri ve sayıları kontrol ediyoruz.
            </Text>
          </>
        ) : (
          <>
            <Text accessibilityRole="alert" style={s.error}>
              {error}
            </Text>
            <Text style={s.small}>
              Ayırıcı bulunamadıysa aşağıdan seçebilirsin. Dosya UTF-8 CSV
              biçiminde olmalı.
            </Text>
            {(["comma", "semicolon"] as const).map((value) => (
              <Pressable
                key={value}
                accessibilityRole="button"
                disabled={locked}
                onPress={() => void act((sequence) => inspect(value, sequence))}
                style={s.button}
              >
                <Text style={s.buttonText}>
                  {value === "comma"
                    ? "Virgülle tekrar dene"
                    : "Noktalı virgülle tekrar dene"}
                </Text>
              </Pressable>
            ))}
          </>
        )}
      </View>
    );
  const missing = mappingProblems(definition, inspection);
  const canPreview =
    !profileChoice && numberResolved && dateResolved && !missing.length;
  const ignored = inspection.headers.filter(
    (h) => !Object.values(definition.columns).includes(h),
  );
  const chooseProfile = (id: string) => {
    apply(prepareImport(inspection, profiles, id === "__detected" ? "" : id));
    invalidate();
    setError("");
    setRowErrors([]);
  };
  const fieldProps = {
    definition,
    inspection,
    numberResolved,
    dateResolved,
    rowErrors,
    locked,
    timeZone: store.timeZone,
    change,
    column,
    onNumber: () => setNumberResolved(true),
    onDate: () => setDateResolved(true),
  };
  const profileControl = (
    <ImportChoice
      label={
        profileChoice
          ? "Hangi dosya düzenini kullanalım?"
          : "Kaydedilmiş eşleme"
      }
      value={profileChoice ? "" : profileId || "__detected"}
      disabled={locked}
      options={[
        ...(profileChoice
          ? [{ value: "", label: "Bir dosya düzeni seç", disabled: true }]
          : []),
        { value: "__detected", label: "Dosyadan otomatik tanı" },
        ...profiles.map((p) => ({
          value: p.id,
          label: p.name,
          disabled: !compatibleProfile(p.definition, inspection),
        })),
      ]}
      onChange={chooseProfile}
    />
  );
  return (
    <View style={s.card}>
      <View style={s.row}>
        <View style={s.badge}>
          <Text style={s.badgeText}>{hasPreview && !needsRenewal ? "✓" : "↥"}</Text>
        </View>
        <View style={s.flex}>
          <Text style={s.heading}>
            {needsRenewal ? "Önizlemeyi yenilemen gerekiyor" : hasPreview
              ? "Dosyan hazır"
              : busy
                ? "Rapor önizlemesi hazırlanıyor…"
                : "Dosyanı kontrol edelim"}
          </Text>
          <Text style={s.small}>
            {fileName} · {inspection.rowCount} satır
          </Text>
        </View>
      </View>
      <View style={s.summary}>
        <Text style={s.summaryText}>
          {Object.keys(definition.columns).length} sütun tanındı
        </Text>
        {dateResolved && (
          <Text style={s.summaryText}>
            {definition.dateFormat === "iso"
              ? "Saat dilimli tarihler"
              : "Yerel tarihler"}
          </Text>
        )}
        {numberResolved && (
          <Text style={s.summaryText}>
            {definition.numberFormat === "tr-TR"
              ? "Virgül ondalık"
              : "Nokta ondalık"}
          </Text>
        )}
      </View>
      {profileId && (
        <Text style={s.small}>
          Kaydedilen dosya düzeni kullanıldı. Seçimlerini tekrar yapmana gerek
          yok.
        </Text>
      )}
      {hasPreview && !needsRenewal && (
        <Text style={s.body}>
          Aşağıdaki tutarları kontrol et. Dosya ayarlarını istersen
          inceleyebilirsin.
        </Text>
      )}
      {busy && <ActivityIndicator color="#087F72" />}
      {error ? (
        <Text accessibilityRole="alert" style={s.error}>
          {error}
        </Text>
      ) : null}
      <ImportErrors errors={rowErrors} />
      {profileChoice && !advanced && profileControl}
      {!advanced && <ImportFields {...fieldProps} advanced={false} />}
      <ImportCheck
        label="Bu mağaza için dosya düzenini hatırla"
        checked={remember}
        disabled={locked}
        onChange={() => {
          rememberRef.current = !remember;
          setRemember(!remember);
          callbacks.current.onRememberChange(!remember);
        }}
      />
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ expanded: advanced }}
        aria-expanded={advanced}
        disabled={locked}
        onPress={() => setAdvanced(!advanced)}
      >
        <Text style={s.link}>
          {advanced
            ? "Dosya ayarlarını kapat"
            : "Dosya ayarlarını incele veya değiştir"}
        </Text>
      </Pressable>
      {advanced && (
        <View style={s.advanced}>
          {profileControl}
          <ImportFields {...fieldProps} advanced />
          <Text style={s.small}>
            Birim fiyat tek ürünün fiyatıdır. İndirim ve iade tutarı bütün satış
            satırına aittir. Para birimi {store.currency}.
          </Text>
          <ImportChoice
            label="Dosya ayırıcısı"
            value={definition.delimiter}
            disabled={locked}
            options={[
              { value: "comma", label: "Virgül (,)" },
              { value: "semicolon", label: "Noktalı virgül (;)" },
            ]}
            onChange={(v) => void act((sequence) => inspect(v, sequence))}
          />
          <Text style={s.label}>İlk {inspection.samples.length} satır</Text>
          <ScrollView horizontal contentContainerStyle={s.sample}>
            {inspection.headers.map((header, index) => (
              <View key={header} style={s.sampleColumn}>
                <Text numberOfLines={2} style={s.label}>
                  {header}
                </Text>
                {inspection.samples.map((row, n) => (
                  <Text numberOfLines={2} key={n} style={s.small}>
                    {row[index] || "—"}
                  </Text>
                ))}
              </View>
            ))}
          </ScrollView>
          {ignored.length > 0 && (
            <Text style={s.small}>
              Kullanılmayan sütunlar: {ignored.join(", ")}. Bunlar satış kaydına
              aktarılmaz.
            </Text>
          )}
          {profileId && (
            <Pressable
              accessibilityRole="button"
              disabled={locked}
              onPress={() =>
                void act(async (sequence) => {
                  await client.deleteMappingProfile(store, profileId);
                  if (!current(sequence)) return;
                  setProfiles((items) =>
                    items.filter((p) => p.id !== profileId),
                  );
                  setProfileId("");
                  invalidate();
                })
              }
            >
              <Text style={s.link}>Seçili dosya düzenini unut</Text>
            </Pressable>
          )}
          <Text style={s.small}>
            Dosya düzeninde yalnızca başlıklar ve seçimler saklanır. Ham dosya
            ve örnek satırlar kaydedilmez.
          </Text>
        </View>
      )}
      {(!hasPreview || needsRenewal) && !busy && (
        <>
          {!canPreview && (
            <Text style={s.small}>
              Yukarıdaki eksik seçimleri tamamla. Tanınan alanları tekrar seçmen
              gerekmiyor.
            </Text>
          )}
          <Pressable
            accessibilityRole="button"
            accessibilityState={{ disabled: locked || !canPreview }}
            disabled={locked || !canPreview}
            style={[s.button, (locked || !canPreview) && s.disabled]}
            onPress={() =>
              void act((sequence) => preview(definition, sequence))
            }
          >
            <Text style={s.buttonText}>
              {rowErrors.length
                ? "Düzeltmeleri kontrol et"
                : needsRenewal ? "Önizlemeyi yenile" : "Önizlemeyi hazırla"}
            </Text>
          </Pressable>
        </>
      )}
    </View>
  );
}
const s = StyleSheet.create({
  card: {
    backgroundColor: "white",
    padding: 22,
    borderRadius: 22,
    borderWidth: 1,
    borderColor: "#E5ECF3",
    gap: 16,
  },
  heading: { color: "#14233C", fontSize: 21, fontWeight: "700" },
  label: { color: "#14233C", fontSize: 13, fontWeight: "600" },
  row: { flexDirection: "row", gap: 12, alignItems: "center" },
  flex: { flex: 1 },
  badge: {
    width: 44,
    height: 44,
    borderRadius: 14,
    backgroundColor: "#DFF4EC",
    alignItems: "center",
    justifyContent: "center",
  },
  badgeText: { color: "#087F72", fontSize: 24, fontWeight: "700" },
  summary: { flexDirection: "row", flexWrap: "wrap", gap: 8 },
  summaryText: {
    backgroundColor: "#F1F7F6",
    color: "#21736A",
    paddingHorizontal: 10,
    paddingVertical: 6,
    borderRadius: 8,
    fontSize: 12,
  },
  body: { color: "#526D80", lineHeight: 22 },
  small: { color: "#647B92", fontSize: 12, lineHeight: 20 },
  button: {
    backgroundColor: "#087F72",
    padding: 16,
    borderRadius: 14,
    alignItems: "center",
    minHeight: 50,
  },
  buttonText: { color: "white", fontWeight: "700" },
  disabled: { opacity: 0.4 },
  link: { color: "#087F72", fontWeight: "600", lineHeight: 22 },
  error: { color: "#9A3B32", lineHeight: 22 },
  advanced: {
    gap: 16,
    borderTopWidth: 1,
    borderColor: "#E5ECF3",
    paddingTop: 16,
  },
  sample: {
    gap: 16,
    padding: 12,
    backgroundColor: "#F5F8FB",
    borderRadius: 12,
  },
  sampleColumn: { width: 150, gap: 10 },
});
