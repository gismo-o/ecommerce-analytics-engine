import React, { useEffect, useRef, useState } from "react";
import {
  ActivityIndicator,
  Modal,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
} from "react-native";
import {
  ApiError,
  type Preview,
  type Store,
  type StoreClient,
} from "../client";
import {
  compatibleProfile,
  dateOptions,
  initialMapping,
  mappingFields,
  mappingProblems,
  statusOptions,
  suggestStatuses,
  type CsvInspection,
  type CsvMappingDefinition,
  type CsvMappingProfile,
  type SaleStatus,
  type SalesField,
} from "./types";

type Option = { value: string; label: string; disabled?: boolean };
function Choice({
  label,
  value,
  options,
  onChange,
  disabled,
}: {
  label: string;
  value: string;
  options: Option[];
  onChange: (value: string) => void;
  disabled: boolean;
}) {
  const [open, setOpen] = useState(false);
  const selected = options.find((x) => x.value === value)?.label ?? "Seç";
  return (
    <View style={s.field}>
      <Text style={s.label}>{label}</Text>
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={`${label}: ${selected}`}
        accessibilityState={{ disabled }}
        disabled={disabled}
        onPress={() => setOpen(true)}
        style={s.input}
      >
        <Text style={s.text}>{selected} ▾</Text>
      </Pressable>
      <Modal
        visible={open}
        transparent
        animationType="fade"
        onRequestClose={() => setOpen(false)}
      >
        <View style={s.overlay}>
          <View style={s.dialog} accessibilityViewIsModal>
            <Text style={s.heading}>{label}</Text>
            <ScrollView keyboardShouldPersistTaps="handled">
              {options.map((option) => (
                <Pressable
                  key={option.value}
                  accessibilityRole="button"
                  accessibilityState={{
                    selected: option.value === value,
                    disabled: option.disabled,
                  }}
                  disabled={option.disabled || disabled}
                  style={[
                    s.option,
                    option.value === value && s.selected,
                    option.disabled && s.disabled,
                  ]}
                  onPress={() => {
                    setOpen(false);
                    onChange(option.value);
                  }}
                >
                  <Text style={s.text}>{option.label}</Text>
                </Pressable>
              ))}
            </ScrollView>
            <Pressable
              accessibilityRole="button"
              onPress={() => setOpen(false)}
              style={s.option}
            >
              <Text style={s.link}>Kapat</Text>
            </Pressable>
          </View>
        </View>
      </Modal>
    </View>
  );
}
function Check({
  label,
  checked,
  onChange,
  disabled,
}: {
  label: string;
  checked: boolean;
  onChange: () => void;
  disabled: boolean;
}) {
  return (
    <Pressable
      accessibilityRole="checkbox"
      accessibilityLabel={label}
      accessibilityState={{ checked, disabled }}
      disabled={disabled}
      onPress={onChange}
      style={s.check}
    >
      <Text style={s.text}>
        {checked ? "☑" : "☐"} {label}
      </Text>
    </Pressable>
  );
}
export function CsvMappingEditor({
  client,
  store,
  bytes,
  fileName,
  disabled,
  onInvalidate,
  onPreview,
  onSessionExpired,
}: {
  client: StoreClient;
  store: Store;
  bytes: Uint8Array;
  fileName: string;
  disabled: boolean;
  onInvalidate: () => void;
  onPreview: (preview: Preview) => void;
  onSessionExpired: () => void;
}) {
  const [inspection, setInspection] = useState<CsvInspection | null>(null);
  const [definition, setDefinition] = useState<CsvMappingDefinition | null>(
    null,
  );
  const [profiles, setProfiles] = useState<CsvMappingProfile[]>([]);
  const [profileId, setProfileId] = useState("");
  const [profileName, setProfileName] = useState("");
  const [verified, setVerified] = useState(false);
  const [busy, setBusy] = useState(true);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [rowErrors, setRowErrors] = useState<ApiError["errors"]>([]);
  const alive = useRef(true);
  const running = useRef(false);
  const callbacks = useRef({ onInvalidate, onPreview, onSessionExpired });
  callbacks.current = { onInvalidate, onPreview, onSessionExpired };
  function fail(e: unknown) {
    if (!alive.current) return;
    setError((e as Error).message);
    if (e instanceof ApiError) {
      setRowErrors(e.errors);
      if (e.status === 401) callbacks.current.onSessionExpired();
    }
  }
  useEffect(() => {
    alive.current = true;
    let current = true;
    Promise.all([
      client.inspectCsv(store, bytes),
      client.mappingProfiles(store),
    ])
      .then(([result, saved]) => {
        if (!current) return;
        setInspection(result);
        setDefinition(initialMapping(result));
        setProfiles(saved);
      })
      .catch((e) => {
        if (current) fail(e);
      })
      .finally(() => {
        if (current) setBusy(false);
      });
    return () => {
      current = false;
      alive.current = false;
    };
  }, [client, store.id, bytes]);
  async function act(work: () => Promise<void>) {
    if (disabled || busy || running.current) return;
    running.current = true;
    setBusy(true);
    setError("");
    setNotice("");
    setRowErrors([]);
    try {
      await work();
    } catch (e) {
      fail(e);
    } finally {
      running.current = false;
      if (alive.current) setBusy(false);
    }
  }
  async function reinspect(delimiter: string) {
    callbacks.current.onInvalidate();
    setVerified(false);
    const [result, saved] = await Promise.all([
      client.inspectCsv(store, bytes, delimiter),
      client.mappingProfiles(store),
    ]);
    if (!alive.current) return;
    setInspection(result);
    setDefinition(initialMapping(result));
    setProfiles(saved);
    setProfileId("");
  }
  function change(next: CsvMappingDefinition) {
    setDefinition(next);
    setVerified(false);
    setError("");
    setRowErrors([]);
    setNotice("");
    callbacks.current.onInvalidate();
  }
  function column(field: SalesField, header: string) {
    if (!definition || !inspection) return;
    const columns = { ...definition.columns };
    if (header) columns[field] = header;
    else delete columns[field];
    change({
      ...definition,
      columns,
      ...(field === "line_number" && header
        ? { generateLineNumbers: false }
        : {}),
      ...(field === "discount_amount" && header
        ? { assumeZeroDiscounts: false }
        : {}),
      ...(field === "refund_amount" && header
        ? { assumeZeroRefunds: false }
        : {}),
      ...(field === "status"
        ? {
            defaultStatus: null,
            statusMappings: suggestStatuses(
              inspection.columnValues[header] ?? [],
            ),
          }
        : {}),
    });
  }
  const locked = disabled || busy;
  if (!inspection || !definition)
    return (
      <View style={s.card}>
        <Text style={s.heading}>Dosyayı incele</Text>
        {busy ? (
          <ActivityIndicator color="#087F72" />
        ) : (
          <>
            <Text accessibilityRole="alert" style={s.error}>
              {error || "Dosya incelenemedi. CSV'yi yeniden seç."}
            </Text>
            <Text style={s.small}>
              Ayırıcı otomatik bulunamadıysa dosyanın ayırıcısını seçerek tekrar
              dene.
            </Text>
            {(["comma", "semicolon"] as const).map((value) => (
              <Pressable
                key={value}
                accessibilityRole="button"
                disabled={locked}
                onPress={() => void act(() => reinspect(value))}
                style={s.button}
              >
                <Text style={s.buttonText}>
                  {value === "comma"
                    ? "Virgülle tekrar incele"
                    : "Noktalı virgülle tekrar incele"}
                </Text>
              </Pressable>
            ))}
          </>
        )}
      </View>
    );
  const missing = mappingProblems(definition, inspection);
  const sourceOptions = [
    { value: "", label: "Sütun seçilmedi" },
    ...inspection.headers.map((h) => ({ value: h, label: h })),
  ];
  const statusHeader = definition.columns.status;
  const statusValues = statusHeader
    ? (inspection.columnValues[statusHeader] ?? [])
    : [];
  const ignored = inspection.headers.filter(
    (h) => !Object.values(definition.columns).includes(h),
  );
  return (
    <View style={s.card}>
      <Text style={s.heading}>Sütunları eşleştir</Text>
      <Text style={s.text}>
        {fileName} · {inspection.rowCount} satır
      </Text>
      <Text style={s.small}>
        Başlık önerilerini kontrol et. Birim fiyat, tek ürünün fiyatıdır;
        sipariş veya satır toplamı değildir. Para birimi {store.currency}.
      </Text>
      {error ? (
        <Text accessibilityRole="alert" style={s.error}>
          {error}
        </Text>
      ) : null}
      {notice ? (
        <Text accessibilityRole="alert" style={s.link}>
          {notice}
        </Text>
      ) : null}
      {busy ? <ActivityIndicator color="#087F72" /> : null}
      <Choice
        label="Kaydedilmiş eşleme"
        value={profileId}
        disabled={locked}
        options={[
          { value: "", label: "Yeni eşleme" },
          ...profiles.map((p) => ({
            value: p.id,
            label: compatibleProfile(p.definition, inspection)
              ? p.name
              : `${p.name} — başlıklar farklı`,
            disabled: !compatibleProfile(p.definition, inspection),
          })),
        ]}
        onChange={(id) => {
          setProfileId(id);
          setProfileName("");
          const profile = profiles.find((p) => p.id === id);
          change(
            profile
              ? structuredCloneMapping(profile.definition)
              : initialMapping(inspection),
          );
        }}
      />
      <Choice
        label="Dosya ayırıcısı"
        value={definition.delimiter}
        disabled={locked}
        options={[
          { value: "comma", label: "Virgül (,)" },
          { value: "semicolon", label: "Noktalı virgül (;)" },
        ]}
        onChange={(value) => void act(() => reinspect(value))}
      />
      <Choice
        label="Sayı biçimi"
        value={definition.numberFormat}
        disabled={locked}
        options={[
          { value: "invariant", label: "1,234.56 — nokta ondalık" },
          { value: "tr-TR", label: "1.234,56 — virgül ondalık" },
        ]}
        onChange={(v) =>
          change({
            ...definition,
            numberFormat: v as CsvMappingDefinition["numberFormat"],
          })
        }
      />
      <Choice
        label="Tarih biçimi"
        value={definition.dateFormat}
        disabled={locked}
        options={dateOptions}
        onChange={(v) => change({ ...definition, dateFormat: v })}
      />
      <Text style={s.small}>
        Saat dilimi olmayan tarihler {store.timeZone} saatine göre yorumlanır.
        Gece yarısı seçimi günlük raporu etkiler.
      </Text>
      {mappingFields.map((field) => (
        <Choice
          key={field.key}
          label={field.label + ("required" in field ? " *" : "")}
          value={definition.columns[field.key] ?? ""}
          disabled={locked}
          options={sourceOptions}
          onChange={(header) => column(field.key, header)}
        />
      ))}
      {!definition.columns.line_number && (
        <Check
          label="Sipariş içindeki satırları dosya sırasıyla numaralandır"
          checked={definition.generateLineNumbers}
          disabled={locked}
          onChange={() =>
            change({
              ...definition,
              generateLineNumbers: !definition.generateLineNumbers,
            })
          }
        />
      )}
      {!definition.columns.discount_amount && (
        <Check
          label="Bu dosyada indirim yok; tüm indirimleri sıfır kabul et"
          checked={definition.assumeZeroDiscounts}
          disabled={locked}
          onChange={() =>
            change({
              ...definition,
              assumeZeroDiscounts: !definition.assumeZeroDiscounts,
            })
          }
        />
      )}
      {!definition.columns.refund_amount && (
        <Check
          label="Bu dosyada iade yok; tüm iadeleri sıfır kabul et"
          checked={definition.assumeZeroRefunds}
          disabled={locked}
          onChange={() =>
            change({
              ...definition,
              assumeZeroRefunds: !definition.assumeZeroRefunds,
            })
          }
        />
      )}
      {!statusHeader ? (
        <Choice
          label="Dosyadaki tüm siparişlerin durumu"
          value={definition.defaultStatus ?? ""}
          disabled={locked}
          options={[
            { value: "", label: "Durumu açıkça seç" },
            ...statusOptions,
          ]}
          onChange={(v) =>
            change({
              ...definition,
              defaultStatus: (v || null) as SaleStatus | null,
            })
          }
        />
      ) : (
        <>
          <Text style={s.label}>Dosyadaki durumların karşılıkları</Text>
          {statusValues.map((v) => {
            const key =
              Object.keys(definition.statusMappings).find(
                (k) => k.toLowerCase() === v.toLowerCase(),
              ) ?? v;
            return (
              <Choice
                key={v}
                label={`Durum: ${v}`}
                value={definition.statusMappings[key] ?? ""}
                disabled={locked}
                options={[
                  { value: "", label: "Karşılık seç" },
                  ...statusOptions,
                ]}
                onChange={(value) => {
                  const statuses = value
                    ? { ...definition.statusMappings, [key]: value as SaleStatus }
                    : { ...definition.statusMappings };
                  if (!value) delete statuses[key];
                  change({ ...definition, statusMappings: statuses });
                }}
              />
            );
          })}
          <Text style={s.small}>
            Ödenmiş satırlar gelire girer. Bekleyen ve iptal satırları gelire
            girmez. Listede ilk 20 farklı değer var; diğer değerler önizlemede
            de doğrulanır.
          </Text>
        </>
      )}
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
          Kullanılmayan sütunlar: {ignored.join(", ")}. Bunlar satış kayıtlarına
          aktarılmaz.
        </Text>
      )}
      {missing.length > 0 && (
        <Text style={s.small}>
          Tamamlanması gerekenler: {missing.join(", ")}.
        </Text>
      )}
      {rowErrors.map((e, i) => (
        <Text key={i} style={s.error}>
          Satır {e.row || "—"} ·{" "}
          {mappingFields.find((f) => f.key === e.field)?.label ?? e.field}:{" "}
          {e.message}
        </Text>
      ))}
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ disabled: locked || missing.length > 0 }}
        disabled={locked || missing.length > 0}
        style={[s.button, (locked || missing.length > 0) && s.disabled]}
        onPress={() =>
          void act(async () => {
            callbacks.current.onInvalidate();
            setVerified(false);
            const preview = await client.previewMapped(
              store,
              bytes,
              definition,
            );
            if (!alive.current) return;
            setVerified(true);
            callbacks.current.onPreview(preview);
          })
        }
      >
        <Text style={s.buttonText}>Eşlemeyi doğrula ve önizle</Text>
      </Pressable>
      <Text style={s.small}>
        Önizleme satışları yayımlamaz. Eşlemeyi değiştirirsen önceki önizleme
        iptal olur.
      </Text>
      {verified && (
        <>
          <Text style={s.label}>Bu eşleme için profil adı</Text>
          <TextInput
            accessibilityLabel="Eşleme profil adı"
            value={profileName}
            onChangeText={setProfileName}
            maxLength={60}
            editable={!locked}
            placeholder="Örneğin: Mağaza aylık dışa aktarımı"
            style={s.input}
          />
          <Pressable
            accessibilityRole="button"
            disabled={locked || !profileName.trim()}
            accessibilityState={{ disabled: locked || !profileName.trim() }}
            style={[s.button, (locked || !profileName.trim()) && s.disabled]}
            onPress={() =>
              void act(async () => {
                const profile = await client.saveMappingProfile(
                  store,
                  profileName,
                  definition,
                );
                if (!alive.current) return;
                setProfiles((items) => [...items, profile]);
                setProfileId(profile.id);
                setProfileName("");
                setNotice(
                  "Eşleme kaydedildi. Sonraki dosyada bu profili seçebilirsin.",
                );
              })
            }
          >
            <Text style={s.buttonText}>Eşlemeyi kaydet</Text>
          </Pressable>
        </>
      )}
      {profileId ? (
        <Pressable
          accessibilityRole="button"
          disabled={locked}
          onPress={() =>
            void act(async () => {
              await client.deleteMappingProfile(store, profileId);
              if (!alive.current) return;
              setProfiles((items) => items.filter((p) => p.id !== profileId));
              setProfileId("");
              setNotice("Profil silindi. Satış verileri değişmedi.");
            })
          }
        >
          <Text style={s.link}>Seçili eşleme profilini sil</Text>
        </Pressable>
      ) : null}
      <Text style={s.small}>
        Profil bu mağazaya özeldir. Yalnızca başlıklar ve dönüştürme seçimleri
        kaydedilir; örnek satırlar kaydedilmez.
      </Text>
    </View>
  );
}
function structuredCloneMapping(d: CsvMappingDefinition): CsvMappingDefinition {
  return {
    ...d,
    expectedHeaders: [...d.expectedHeaders],
    columns: { ...d.columns },
    statusMappings: { ...d.statusMappings },
  };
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
  field: { gap: 7 },
  label: { color: "#14233C", fontSize: 13, fontWeight: "600" },
  text: { color: "#334D63", lineHeight: 22 },
  small: { color: "#647B92", fontSize: 12, lineHeight: 20 },
  input: {
    padding: 14,
    minHeight: 50,
    borderRadius: 12,
    borderWidth: 1,
    borderColor: "#DCE5EE",
    backgroundColor: "#FAFCFE",
    color: "#14233C",
  },
  overlay: {
    flex: 1,
    justifyContent: "center",
    padding: 22,
    backgroundColor: "rgba(20,35,60,.45)",
  },
  dialog: {
    maxHeight: "80%",
    width: "100%",
    maxWidth: 600,
    alignSelf: "center",
    padding: 22,
    borderRadius: 22,
    gap: 14,
    backgroundColor: "white",
  },
  option: { padding: 16, borderRadius: 10 },
  selected: { backgroundColor: "#D4EFE5" },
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
  check: { backgroundColor: "#F1F7F6", padding: 14, borderRadius: 12 },
  sample: {
    gap: 16,
    padding: 12,
    backgroundColor: "#F5F8FB",
    borderRadius: 12,
  },
  sampleColumn: { width: 150, gap: 10 },
});
