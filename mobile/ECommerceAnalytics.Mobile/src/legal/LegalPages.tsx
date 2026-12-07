import React from "react";
import { Modal, Pressable, ScrollView, StyleSheet, Text, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";

export type LegalPageKey = "privacy" | "terms" | "refund" | "pricing";

const LEGAL_CONTENT: Record<
  Exclude<LegalPageKey, "pricing">,
  { title: string; updated: string; sections: { heading: string; body: string }[] }
> = {
  privacy: {
    title: "Gizlilik Politikası (KVKK & GDPR)",
    updated: "Son güncelleme: Aralık 2026",
    sections: [
      {
        heading: "1. Toplanan veriler",
        body: "Hesap oluşturma için e-posta adresiniz ve şifrelenmiş parola özetiniz; mağaza bağlantısı için yalnızca sipariş, ürün ve anonim/takma ad müşteri kodları işlenir. Kart bilgisi veya son müşteri açık adresi saklanmaz.",
      },
      {
        heading: "2. Veri güvenliği ve izolasyon",
        body: "Mağaza API anahtarları (Trendyol, Hepsiburada, ikas, WooCommerce, Shopify, Etsy) sunucuda şifrelenerek saklanır. Her hesap PostgreSQL satır düzeyi güvenlik (FORCE RLS) ile diğer hesaplardan kesin olarak ayrılır.",
      },
      {
        heading: "3. Veri silme hakkı",
        body: "Hesabım → Hesabımı kalıcı olarak sil adımından veya Shopify gizlilik talepleri üzerinden tüm mağaza verilerinizi ve hesabınızı istediğiniz zaman geri dönüşsüz silebilirsiniz.",
      },
    ],
  },
  terms: {
    title: "Kullanım Koşulları",
    updated: "Son güncelleme: Aralık 2026",
    sections: [
      {
        heading: "1. Hizmet kapsamı",
        body: "Commerce Analytics, bağlı e-ticaret mağazalarınızdan veya yüklediğiniz CSV dosyalarından satış, ürün ve müşteri analitiği üretir. Sunulan tutarlar net ürün satışıdır; resmi muhasebe veya vergi beyannamesi yerine geçmez.",
      },
      {
        heading: "2. Hesap ve API sorumluluğu",
        body: "Bağladığınız mağazaların yetkili sahibi veya yöneticisi olmanız gerekir. Platform API erişim anahtarlarının güvenliği ve platform kurallarına uyum kullanıcının sorumluluğundadır.",
      },
      {
        heading: "3. Planlar ve kullanım sınırları",
        body: "Ücretsiz ve ücretli abonelik paketleri mağaza sayısı ve senkronizasyon penceresi limitleri içerir. Kötüye kullanım veya yetkisiz erişim girişimlerinde hesap askıya alınabilir.",
      },
    ],
  },
  refund: {
    title: "İptal ve İade Politikası",
    updated: "Son güncelleme: Aralık 2026",
    sections: [
      {
        heading: "1. Abonelik iptali",
        body: "Ücretli aboneliklerinizi (Pro / Business) dilediğiniz zaman bir sonraki fatura döneminden önce iptal edebilirsiniz. İptal sonrası mevcut dönem sonuna kadar erişiminiz devam eder.",
      },
      {
        heading: "2. İade koşulları",
        body: "İlk kez alınan ücretli aboneliklerde, satın alma tarihinden itibaren 14 gün içinde teknik bir sorun veya memnuniyetsizlik durumunda tam iade talep edebilirsiniz.",
      },
    ],
  },
};

const PRICING_TIERS = [
  {
    name: "Başlangıç",
    price: "Ücretsiz",
    desc: "Trendyol, Hepsiburada, ikas, WooCommerce, Shopify ve Etsy ile hemen başla.",
    items: ["3 mağazaya kadar bağlantı", "Son 60 gün otomatik sipariş aktarımı", "Esnaf dostu satış, ürün ve müşteri raporları"],
  },
  {
    name: "Pro",
    price: "₺790 / ay ($29)",
    desc: "Büyüyen markalar ve çok kanallı mağazalar için.",
    items: ["10 mağazaya kadar bağlantı", "Son 90 gün otomatik sipariş aktarımı", "100 manuel veri kopyası ve öncelikli destek"],
  },
  {
    name: "Business",
    price: "₺2.490 / ay ($89)",
    desc: "Ajanslar ve yüksek hacimli e-ticaret operasyonları için.",
    items: ["50 mağazaya kadar bağlantı", "Son 90 gün otomatik sipariş aktarımı", "500 manuel veri kopyası ve özel entegrasyon desteği"],
  },
];

export function parseLegalHash(hash: string): LegalPageKey | null {
  const clean = hash.replace(/^#\/?/, "").toLowerCase();
  if (clean === "privacy" || clean === "terms" || clean === "refund" || clean === "pricing") {
    return clean;
  }
  return null;
}

export function LegalModal({
  page,
  onClose,
  onStartFree,
}: {
  page: LegalPageKey | null;
  onClose: () => void;
  onStartFree?: () => void;
}) {
  if (!page) return null;
  return (
    <Modal visible animationType="slide" onRequestClose={onClose}>
      <SafeAreaView style={s.safe}>
        <View style={s.topBar}>
          <Text style={s.topTitle}>
            {page === "pricing" ? "Planlar ve Fiyatlandırma" : LEGAL_CONTENT[page].title}
          </Text>
          <Pressable accessibilityRole="button" onPress={onClose} style={s.closeBtn}>
            <Text style={s.closeText}>Kapat</Text>
          </Pressable>
        </View>
        <ScrollView contentContainerStyle={s.body}>
          {page === "pricing" ? (
            <>
              <Text style={s.lead}>
                Trendyol, Hepsiburada, ikas, WooCommerce, Shopify ve Etsy mağazalarını tek panelde takip et.
              </Text>
              {PRICING_TIERS.map((tier) => (
                <View key={tier.name} style={s.card}>
                  <View style={s.rowBetween}>
                    <Text style={s.cardTitle}>{tier.name}</Text>
                    <Text style={s.price}>{tier.price}</Text>
                  </View>
                  <Text style={s.text}>{tier.desc}</Text>
                  {tier.items.map((item) => (
                    <Text key={item} style={s.bullet}>• {item}</Text>
                  ))}
                </View>
              ))}
              {onStartFree ? (
                <Pressable accessibilityRole="button" onPress={onStartFree} style={s.ctaBtn}>
                  <Text style={s.ctaText}>Ücretsiz hesap oluştur</Text>
                </Pressable>
              ) : null}
            </>
          ) : (
            <>
              <Text style={s.updated}>{LEGAL_CONTENT[page].updated}</Text>
              {LEGAL_CONTENT[page].sections.map((sec) => (
                <View key={sec.heading} style={s.card}>
                  <Text style={s.cardTitle}>{sec.heading}</Text>
                  <Text style={s.text}>{sec.body}</Text>
                </View>
              ))}
            </>
          )}
        </ScrollView>
      </SafeAreaView>
    </Modal>
  );
}

const s = StyleSheet.create({
  safe: { flex: 1, backgroundColor: "#F4F7FB" },
  topBar: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    paddingHorizontal: 20,
    paddingVertical: 14,
    backgroundColor: "#FFFFFF",
    borderBottomWidth: 1,
    borderBottomColor: "#E8EDF4",
  },
  topTitle: { fontSize: 17, fontWeight: "800", color: "#14233C", flex: 1 },
  closeBtn: { paddingHorizontal: 12, paddingVertical: 6, borderRadius: 8, backgroundColor: "#EEF3F5" },
  closeText: { fontSize: 13, fontWeight: "700", color: "#14233C" },
  body: { padding: 20, gap: 14, maxWidth: 680, width: "100%", alignSelf: "center" },
  lead: { fontSize: 14, lineHeight: 21, color: "#4D6068" },
  updated: { fontSize: 12, color: "#718198" },
  card: {
    backgroundColor: "#FFFFFF",
    borderRadius: 16,
    borderWidth: 1,
    borderColor: "#E8EDF4",
    padding: 16,
    gap: 8,
  },
  rowBetween: { flexDirection: "row", justifyContent: "space-between", alignItems: "center" },
  cardTitle: { fontSize: 15, fontWeight: "800", color: "#14233C" },
  price: { fontSize: 15, fontWeight: "800", color: "#087F72" },
  text: { fontSize: 13, lineHeight: 20, color: "#32445A" },
  bullet: { fontSize: 13, lineHeight: 19, color: "#14233C" },
  ctaBtn: {
    backgroundColor: "#087F72",
    borderRadius: 14,
    paddingVertical: 14,
    alignItems: "center",
    marginTop: 4,
  },
  ctaText: { color: "#FFFFFF", fontSize: 15, fontWeight: "800" },
});
