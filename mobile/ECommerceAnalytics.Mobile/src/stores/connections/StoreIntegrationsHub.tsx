import React from "react";
import { StyleSheet, Text, View } from "react-native";

type PlatformCard = {
  id: string;
  badge: string;
  badgeBg: string;
  badgeColor: string;
  name: string;
  region: string;
  description: string;
  status: string;
  statusTone: "ready" | "next" | "planned";
};

const UPCOMING_PLATFORMS: PlatformCard[] = [
  {
    id: "woocommerce",
    badge: "W",
    badgeBg: "#F3ECFF",
    badgeColor: "#6B3FA0",
    name: "WooCommerce",
    region: "Türkiye & Global",
    description: "REST API ile mağazanı dosya yüklemeden tek tıkla bağla.",
    status: "Sırada",
    statusTone: "next",
  },
  {
    id: "ikas",
    badge: "i",
    badgeBg: "#EAF4FF",
    badgeColor: "#145CA8",
    name: "ikas",
    region: "Türkiye",
    description: "Otomatik sipariş, ürün ve müşteri akışıyla canlı raporlar oluştur.",
    status: "Planlandı",
    statusTone: "planned",
  },
];

export function StoreIntegrationsHub({
  shopifyAvailable,
  children,
}: {
  shopifyAvailable: boolean | null;
  children?: React.ReactNode;
}) {
  return (
    <View style={s.section}>
      <View style={s.header}>
        <Text style={s.kicker}>OTOMATİK MAĞAZA BAĞLANTILARI</Text>
        <Text style={s.title}>Mağazanı tek tıkla bağla</Text>
        <Text style={s.subtitle}>
          Siparişlerin, iadelerin ve ürün performansın otomatik aksın. Dosya
          hazırlamakla uğraşma.
        </Text>
      </View>

      {children}

      {shopifyAvailable === false ? (
        <View style={s.platformCard}>
          <View style={s.row}>
            <View style={[s.avatar, { backgroundColor: "#E4F2EE" }]}>
              <Text style={[s.avatarText, { color: "#0B665C" }]}>S</Text>
            </View>
            <View style={{ flex: 1, gap: 2 }}>
              <View style={s.nameRow}>
                <Text style={s.name}>Shopify</Text>
                <View style={[s.pill, s.pillReady]}>
                  <Text style={[s.pillText, s.pillReadyText]}>
                    Altyapı hazır · Kurulum gerekli
                  </Text>
                </View>
              </View>
              <Text style={s.region}>Türkiye & Global · OAuth + Webhook</Text>
              <Text style={s.desc}>
                Tek tıkla OAuth bağlantısı, kalıcı sipariş geçmişi ve canlı
                webhook güncellemeleri hazır. Bu sunucuda açmak için Shopify
                uygulama kimliğini ekle.
              </Text>
            </View>
          </View>
        </View>
      ) : null}

      <View style={s.grid}>
        {UPCOMING_PLATFORMS.map((item) => (
          <View key={item.id} style={s.platformCard}>
            <View style={s.row}>
              <View style={[s.avatar, { backgroundColor: item.badgeBg }]}>
                <Text style={[s.avatarText, { color: item.badgeColor }]}>
                  {item.badge}
                </Text>
              </View>
              <View style={{ flex: 1, gap: 2 }}>
                <View style={s.nameRow}>
                  <Text style={s.name}>{item.name}</Text>
                  <View
                    style={[
                      s.pill,
                      item.statusTone === "next" ? s.pillNext : s.pillPlanned,
                    ]}
                  >
                    <Text
                      style={[
                        s.pillText,
                        item.statusTone === "next"
                          ? s.pillNextText
                          : s.pillPlannedText,
                      ]}
                    >
                      {item.status}
                    </Text>
                  </View>
                </View>
                <Text style={s.region}>{item.region}</Text>
                <Text style={s.desc}>{item.description}</Text>
              </View>
            </View>
          </View>
        ))}
      </View>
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
  grid: { gap: 10 },
  platformCard: {
    backgroundColor: "#FFFFFF",
    borderRadius: 18,
    borderWidth: 1,
    borderColor: "#E4ECEE",
    padding: 16,
  },
  row: { flexDirection: "row", alignItems: "flex-start", gap: 12 },
  avatar: {
    width: 38,
    height: 38,
    borderRadius: 11,
    alignItems: "center",
    justifyContent: "center",
  },
  avatarText: { fontSize: 16, fontWeight: "900" },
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
  pillReady: { backgroundColor: "#E4F2EE" },
  pillReadyText: { color: "#0B665C" },
  pillNext: { backgroundColor: "#FFF4E5" },
  pillNextText: { color: "#9A4A00" },
  pillPlanned: { backgroundColor: "#EEF3F5" },
  pillPlannedText: { color: "#52666F" },
  pillText: { fontSize: 11, fontWeight: "700" },
});
