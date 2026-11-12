import React, { useEffect, useState } from "react";
import { ActivityIndicator, Pressable, StyleSheet, Text, View } from "react-native";
import { ApiError, type Store, type StoreClient, type StorePlatformCatalog } from "../client";

export type SalesPlatformSelection = "initial" | "choose" | "shopify" | "csv";

export function SalesPlatformPicker({
  client, store, selection, onSelect, locked, onSessionExpired,
}: {
  client: StoreClient;
  store: Store;
  selection: SalesPlatformSelection;
  onSelect: (selection: SalesPlatformSelection) => void;
  locked: boolean;
  onSessionExpired: () => void;
}) {
  const [catalog, setCatalog] = useState<StorePlatformCatalog | null>(null);
  const [error, setError] = useState(false);
  const [revision, setRevision] = useState(0);

  useEffect(() => {
    let active = true;
    setError(false);
    void client.salesPlatforms(store).then(result => {
      if (active) setCatalog(result);
    }).catch(reason => {
      if (!active) return;
      setError(true);
      if (reason instanceof ApiError && reason.status === 401) onSessionExpired();
    });
    return () => { active = false; };
  }, [client, store.id, revision]);

  useEffect(() => {
    if (catalog && selection === "initial" && !locked)
      onSelect(catalog.linkedPlatform === "shopify" ? "shopify" : "choose");
  }, [catalog, selection, locked, onSelect]);

  if (selection === "shopify" || selection === "csv") return (
    <View style={s.card}>
      <Text style={s.heading}>
        {selection === "shopify" ? "Satış kanalın: Shopify" : "Veri kaynağın: Satış dosyası"}
      </Text>
      <Pressable accessibilityRole="button" accessibilityState={{ disabled: locked }}
        disabled={locked} onPress={() => onSelect("choose")} style={s.action}>
        <Text style={s.link}>Başka platform seç</Text>
      </Pressable>
      {locked && <Text style={s.body}>
        Platform değiştirmek için devam eden işlemi tamamla veya varsa önizlemeyi iptal et.
      </Text>}
    </View>
  );

  return (
    <View style={s.card}>
      <Text accessibilityRole="header" style={s.heading}>Nerede satış yapıyorsun?</Text>
      <Text style={s.body}>
        Satış kanalını seç. Desteklenen bağlantıda mağazana izin vererek satışlarını dosya yüklemeden alabilirsin.
      </Text>
      {error ? (
        <View style={{ gap: 10 }}>
          <Text accessibilityRole="alert" style={s.body}>Satış kanalları yüklenemedi. Tekrar deneyebilirsin.</Text>
          <Pressable accessibilityRole="button" disabled={locked} onPress={() => setRevision(n => n + 1)} style={s.action}>
            <Text style={s.link}>Platformları yeniden yükle</Text>
          </Pressable>
        </View>
      ) : !catalog ? (
        <ActivityIndicator accessibilityLabel="Satış kanalları yükleniyor" color="#087F72" />
      ) : (
        <View style={s.grid}>
          {catalog.platforms.map(platform => {
            const supported = platform.id === "shopify" || platform.id === "csv";
            const planned = platform.availability === "planned" || !supported;
            const label = planned ? "Planlanıyor"
              : platform.availability === "unavailable" ? "Bağlantı şu anda hazır değil"
              : platform.kind === "file" ? "İsteğe bağlı dosya aktarımı" : "Mağazanı bağla";
            return (
              <Pressable key={platform.id} accessibilityRole="button"
                accessibilityLabel={`${platform.name} — ${label}`}
                accessibilityState={{ disabled: locked || planned }} disabled={locked || planned}
                onPress={() => { if (supported) onSelect(platform.id as "shopify" | "csv"); }}
                style={[s.option, planned && s.planned]}>
                <Text style={s.name}>{platform.name}</Text>
                <Text style={s.body}>{label}</Text>
              </Pressable>
            );
          })}
        </View>
      )}
      {catalog && <Text style={s.note}>
        Planlanan platformlar henüz bağlanamaz. Seçim yapmak kayıtlı bağlantını kesmez veya raporlarını değiştirmez.
      </Text>}
    </View>
  );
}

const s = StyleSheet.create({
  card: { padding: 20, gap: 14, borderRadius: 20, borderWidth: 1, borderColor: "#DFE7F0", backgroundColor: "white" },
  heading: { fontSize: 19, fontWeight: "700", color: "#14233C" },
  body: { fontSize: 13, lineHeight: 21, color: "#56738D" },
  grid: { flexDirection: "row", flexWrap: "wrap", gap: 10 },
  option: { flexBasis: "46%", flexGrow: 1, minWidth: 128, minHeight: 92, padding: 12, gap: 8,
    borderRadius: 14, borderWidth: 1, borderColor: "#B9DCD5", backgroundColor: "#F1F8F5" },
  planned: { backgroundColor: "#F5F7FA", borderColor: "#DFE7F0" },
  name: { fontSize: 14, fontWeight: "700", color: "#14233C" },
  action: { minHeight: 44, justifyContent: "center" },
  link: { fontWeight: "700", color: "#087F72" },
  note: { fontSize: 12, lineHeight: 19, color: "#56738D" },
});
