import React, { useState } from "react";
import { Pressable, StyleSheet, Text, View } from "react-native";

export type IntegrationPlatform =
  | "trendyol"
  | "hepsiburada"
  | "ikas"
  | "woocommerce"
  | "shopify"
  | "etsy"
  | "csv";

type PlatformOption = {
  id: IntegrationPlatform;
  badge: string;
  badgeBg: string;
  badgeColor: string;
  name: string;
  region: string;
  status: string;
  statusTone: "ready" | "soon" | "manual";
  soonDescription?: string;
};

const PLATFORM_OPTIONS: PlatformOption[] = [
  {
    id: "trendyol",
    badge: "T",
    badgeBg: "#FFF1E6",
    badgeColor: "#C85A00",
    name: "Trendyol",
    region: "Türkiye Pazaryeri · Satıcı API",
    status: "Aktif",
    statusTone: "ready",
  },
  {
    id: "woocommerce",
    badge: "W",
    badgeBg: "#F3ECFF",
    badgeColor: "#6B3FA0",
    name: "WooCommerce",
    region: "Türkiye & Global · REST API v3",
    status: "Aktif",
    statusTone: "ready",
  },
  {
    id: "shopify",
    badge: "S",
    badgeBg: "#E4F2EE",
    badgeColor: "#0B665C",
    name: "Shopify",
    region: "Türkiye & Global · OAuth + Webhook",
    status: "Hazır",
    statusTone: "ready",
  },
  {
    id: "ikas",
    badge: "i",
    badgeBg: "#EAF4FF",
    badgeColor: "#145CA8",
    name: "ikas",
    region: "Türkiye D2C · GraphQL API",
    status: "Aktif",
    statusTone: "ready",
  },
  {
    id: "hepsiburada",
    badge: "H",
    badgeBg: "#FFF0E8",
    badgeColor: "#D94E00",
    name: "Hepsiburada",
    region: "Türkiye Pazaryeri · OMS API",
    status: "Aktif",
    statusTone: "ready",
  },
  {
    id: "etsy",
    badge: "E",
    badgeBg: "#FFF3EB",
    badgeColor: "#D35400",
    name: "Etsy",
    region: "Global & Mikro İhracat · OAuth v3",
    status: "Yakında",
    statusTone: "soon",
    soonDescription:
      "Etsy Open API v3 (OAuth 2.0) entegrasyonu sıradaki güncellemede eklenecek. O zamana kadar Etsy sipariş CSV dosyanı yükleyerek raporlarını inceleyebilirsin.",
  },
  {
    id: "csv",
    badge: "C",
    badgeBg: "#EEF3F5",
    badgeColor: "#344954",
    name: "CSV dosyası ile manuel aktar",
    region: "Diğer tüm altyapılar · İsteğe bağlı",
    status: "Manuel",
    statusTone: "manual",
  },
];

export function StoreIntegrationsHub({
  selected,
  onSelect,
  shopifyAvailable,
  children,
}: {
  selected: IntegrationPlatform;
  onSelect: (platform: IntegrationPlatform) => void;
  shopifyAvailable: boolean | null;
  children?: React.ReactNode;
}) {
  const [open, setOpen] = useState(false);
  const current =
    PLATFORM_OPTIONS.find((item) => item.id === selected) ??
    PLATFORM_OPTIONS[0];

  return (
    <View style={s.section}>
      <View style={s.header}>
        <Text style={s.kicker}>MAĞAZA ENTEGRASYONLARI</Text>
        <Text style={s.title}>Satış platformunu seç</Text>
        <Text style={s.subtitle}>
          Kullandığın e-ticaret altyapısını listeden seç; siparişlerin ve
          iadelerin otomatik olarak raporlarına aksın.
        </Text>
      </View>

      <View style={s.pickerWrap}>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Satış platformu seçici"
          accessibilityState={{ expanded: open }}
          onPress={() => setOpen((v) => !v)}
          style={[s.trigger, open && s.triggerOpen]}
        >
          <View style={[s.avatar, { backgroundColor: current.badgeBg }]}>
            <Text style={[s.avatarText, { color: current.badgeColor }]}>
              {current.badge}
            </Text>
          </View>
          <View style={{ flex: 1, gap: 1 }}>
            <Text style={s.triggerName}>{current.name}</Text>
            <Text style={s.triggerMeta}>{current.region}</Text>
          </View>
          <View
            style={[
              s.pill,
              current.statusTone === "ready"
                ? s.pillReady
                : current.statusTone === "soon"
                  ? s.pillSoon
                  : s.pillManual,
            ]}
          >
            <Text
              style={[
                s.pillText,
                current.statusTone === "ready"
                  ? s.pillReadyText
                  : current.statusTone === "soon"
                    ? s.pillSoonText
                    : s.pillManualText,
              ]}
            >
              {current.status}
            </Text>
          </View>
          <Text style={s.chevron}>{open ? "▲" : "▼"}</Text>
        </Pressable>

        {open ? (
          <View style={s.menu}>
            {PLATFORM_OPTIONS.map((item) => {
              const active = item.id === selected;
              return (
                <Pressable
                  key={item.id}
                  accessibilityRole="button"
                  accessibilityLabel={item.name}
                  accessibilityState={{ selected: active }}
                  onPress={() => {
                    onSelect(item.id);
                    setOpen(false);
                  }}
                  style={[s.option, active && s.optionActive]}
                >
                  <View style={[s.avatarSm, { backgroundColor: item.badgeBg }]}>
                    <Text
                      style={[s.avatarSmText, { color: item.badgeColor }]}
                    >
                      {item.badge}
                    </Text>
                  </View>
                  <View style={{ flex: 1, gap: 1 }}>
                    <Text style={s.optionName}>{item.name}</Text>
                    <Text style={s.optionMeta}>{item.region}</Text>
                  </View>
                  <View
                    style={[
                      s.pill,
                      item.statusTone === "ready"
                        ? s.pillReady
                        : item.statusTone === "soon"
                          ? s.pillSoon
                          : s.pillManual,
                    ]}
                  >
                    <Text
                      style={[
                        s.pillText,
                        item.statusTone === "ready"
                          ? s.pillReadyText
                          : item.statusTone === "soon"
                            ? s.pillSoonText
                            : s.pillManualText,
                      ]}
                    >
                      {item.status}
                    </Text>
                  </View>
                </Pressable>
              );
            })}
          </View>
        ) : null}
      </View>

      {selected === "shopify" && shopifyAvailable === false ? (
        <View style={s.infoCard}>
          <Text style={s.infoTitle}>Shopify altyapısı hazır</Text>
          <Text style={s.infoDesc}>
            Tek tıkla OAuth bağlantısı, kalıcı sipariş geçmişi ve canlı webhook
            güncellemeleri hazır. Bu sunucuda açmak için Shopify uygulama
            kimliğini ekle.
          </Text>
        </View>
      ) : null}

      {current.soonDescription ? (
        <View style={s.infoCard}>
          <Text style={s.infoTitle}>{current.name} — Yakında</Text>
          <Text style={s.infoDesc}>{current.soonDescription}</Text>
          <Pressable
            accessibilityRole="button"
            onPress={() => onSelect("csv")}
            style={s.switchBtn}
          >
            <Text style={s.switchBtnText}>Şimdilik CSV ile devam et</Text>
          </Pressable>
        </View>
      ) : null}

      {children}
    </View>
  );
}

const s = StyleSheet.create({
  section: { gap: 12 },
  header: { gap: 4, paddingHorizontal: 2 },
  kicker: {
    fontSize: 11,
    fontWeight: "800",
    letterSpacing: 1,
    color: "#0B665C",
  },
  title: { fontSize: 20, fontWeight: "800", color: "#12232B" },
  subtitle: { fontSize: 13, lineHeight: 19, color: "#4D6068" },
  pickerWrap: { gap: 6 },
  trigger: {
    flexDirection: "row",
    alignItems: "center",
    gap: 12,
    backgroundColor: "#FFFFFF",
    borderRadius: 16,
    borderWidth: 1.5,
    borderColor: "#CBE0DC",
    paddingHorizontal: 14,
    paddingVertical: 12,
  },
  triggerOpen: { borderColor: "#087F72" },
  triggerName: { fontSize: 15, fontWeight: "800", color: "#12232B" },
  triggerMeta: { fontSize: 12, color: "#60747D" },
  chevron: { fontSize: 11, color: "#0B665C", fontWeight: "800", paddingLeft: 4 },
  menu: {
    backgroundColor: "#FFFFFF",
    borderRadius: 16,
    borderWidth: 1,
    borderColor: "#DCE7E9",
    overflow: "hidden",
  },
  option: {
    flexDirection: "row",
    alignItems: "center",
    gap: 10,
    paddingHorizontal: 14,
    paddingVertical: 11,
    borderBottomWidth: 1,
    borderBottomColor: "#F0F5F6",
  },
  optionActive: { backgroundColor: "#F2FAF8" },
  optionName: { fontSize: 14, fontWeight: "700", color: "#12232B" },
  optionMeta: { fontSize: 11, color: "#60747D" },
  avatar: {
    width: 36,
    height: 36,
    borderRadius: 10,
    alignItems: "center",
    justifyContent: "center",
  },
  avatarText: { fontSize: 15, fontWeight: "900" },
  avatarSm: {
    width: 30,
    height: 30,
    borderRadius: 8,
    alignItems: "center",
    justifyContent: "center",
  },
  avatarSmText: { fontSize: 13, fontWeight: "900" },
  pill: { borderRadius: 999, paddingHorizontal: 8, paddingVertical: 3 },
  pillReady: { backgroundColor: "#E4F2EE" },
  pillReadyText: { color: "#0B665C" },
  pillSoon: { backgroundColor: "#FFF4E5" },
  pillSoonText: { color: "#9A4A00" },
  pillManual: { backgroundColor: "#EEF3F5" },
  pillManualText: { color: "#52666F" },
  pillText: { fontSize: 11, fontWeight: "700" },
  infoCard: {
    backgroundColor: "#FFFFFF",
    borderRadius: 18,
    borderWidth: 1,
    borderColor: "#E4ECEE",
    padding: 16,
    gap: 8,
  },
  infoTitle: { fontSize: 15, fontWeight: "800", color: "#12232B" },
  infoDesc: { fontSize: 13, lineHeight: 19, color: "#4D6068" },
  switchBtn: {
    alignSelf: "flex-start",
    backgroundColor: "#EEF3F5",
    borderRadius: 10,
    paddingHorizontal: 12,
    paddingVertical: 8,
    marginTop: 4,
  },
  switchBtnText: { fontSize: 13, fontWeight: "700", color: "#0B665C" },
});
