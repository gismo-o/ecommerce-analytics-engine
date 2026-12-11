import React, { useEffect, useRef, useState } from "react";
import { Linking, Pressable, StyleSheet, Text, View } from "react-native";
import type { StoreClient, SubscriptionView } from "../stores/client";

function generateIdempotencyKey(planCode: string): string {
  const randomUuid =
    typeof globalThis.crypto?.randomUUID === "function"
      ? globalThis.crypto.randomUUID()
      : `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 12)}-${Math.random().toString(36).slice(2, 12)}`;
  return `checkout_${planCode}_${randomUuid}`;
}

export function SubscriptionCard({
  client,
  storeCount,
}: {
  client: StoreClient;
  storeCount: number;
}) {
  const [sub, setSub] = useState<SubscriptionView | null>(null);
  const [busyPlan, setBusyPlan] = useState<string | null>(null);
  const [error, setError] = useState("");
  // Ağ hatası sonrası tekrar denemede aynı Idempotency-Key yeniden kullanılır.
  const pendingKeys = useRef<Record<string, string>>({});

  useEffect(() => {
    let active = true;
    void client
      .subscription()
      .then((res) => {
        if (active) setSub(res);
      })
      .catch(() => {});
    return () => {
      active = false;
    };
  }, [client, storeCount]);

  async function startUpgrade(planCode: "pro" | "business") {
    if (busyPlan) return;
    setBusyPlan(planCode);
    setError("");
    const key = pendingKeys.current[planCode] ?? generateIdempotencyKey(planCode);
    pendingKeys.current[planCode] = key;
    try {
      const intent = await client.createCheckoutIntent(planCode, key);
      delete pendingKeys.current[planCode];
      const targetUrl = intent.checkoutUrl ?? sub?.checkoutUrls?.[planCode];
      if (targetUrl) {
        await Linking.openURL(targetUrl);
      }
    } catch (err) {
      setError(
        err instanceof Error
          ? err.message
          : "Ödeme bağlantısı hazırlanamadı. Tekrar denediğinde aynı işlem anahtarı korunur.",
      );
    } finally {
      setBusyPlan(null);
    }
  }

  if (!sub) return null;

  return (
    <View style={s.card}>
      <View style={s.header}>
        <Text style={s.kicker}>ABONELİK VE KOTA</Text>
        <View style={s.pill}>
          <Text style={s.pillText}>{sub.planName}</Text>
        </View>
      </View>
      <Text style={s.metric}>
        Mağaza kullanımı: {sub.usedStores} / {sub.maxStores} · API geçmişi: son{" "}
        {sub.maxSyncDays} gün
      </Text>
      {error ? (
        <Text accessibilityRole="alert" style={s.error}>
          {error}
        </Text>
      ) : null}
      <View style={s.plans}>
        {sub.plans.map((plan) => {
          const current = plan.code === sub.planCode;
          const upgradable =
            !current &&
            sub.billingEnabled &&
            (plan.code === "pro" || plan.code === "business") &&
            !!sub.checkoutUrls?.[plan.code];
          const loading = busyPlan === plan.code;
          return (
            <View
              key={plan.code}
              style={[s.planRow, current && s.planRowCurrent]}
            >
              <View style={{ flex: 1, gap: 2 }}>
                <Text style={s.planName}>
                  {plan.name} {current ? "· Mevcut" : ""}
                </Text>
                <Text style={s.planMeta}>
                  {plan.maxStores} mağaza · {plan.maxSyncDays} gün senkronizasyon
                </Text>
              </View>
              <View style={{ alignItems: "flex-end", gap: 4 }}>
                <Text style={s.price}>
                  {plan.monthlyPriceTry === 0
                    ? "Ücretsiz"
                    : `₺${plan.monthlyPriceTry}/ay`}
                </Text>
                {upgradable ? (
                  <Pressable
                    accessibilityRole="button"
                    disabled={busyPlan !== null}
                    onPress={() => void startUpgrade(plan.code as "pro" | "business")}
                    style={[s.upgradeBtn, busyPlan !== null && s.upgradeBtnDisabled]}
                  >
                    <Text style={s.upgradeBtnText}>
                      {loading ? "Hazırlanıyor…" : "Yükselt"}
                    </Text>
                  </Pressable>
                ) : null}
              </View>
            </View>
          );
        })}
      </View>
    </View>
  );
}

const s = StyleSheet.create({
  card: {
    backgroundColor: "#FFFFFF",
    borderRadius: 14,
    borderWidth: 1,
    borderColor: "#E4ECEE",
    padding: 14,
    gap: 10,
  },
  header: {
    flexDirection: "row",
    justifyContent: "space-between",
    alignItems: "center",
  },
  kicker: {
    fontSize: 11,
    fontWeight: "800",
    letterSpacing: 0.8,
    color: "#0B665C",
  },
  pill: {
    backgroundColor: "#E4F2EE",
    borderRadius: 999,
    paddingHorizontal: 10,
    paddingVertical: 3,
  },
  pillText: { fontSize: 11, fontWeight: "800", color: "#0B665C" },
  metric: { fontSize: 12, color: "#4D6068", fontWeight: "600" },
  error: { fontSize: 12, color: "#B42318", fontWeight: "600" },
  plans: { gap: 6 },
  planRow: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "space-between",
    paddingHorizontal: 10,
    paddingVertical: 8,
    borderRadius: 10,
    backgroundColor: "#F7FAFA",
    borderWidth: 1,
    borderColor: "#EDF3F4",
  },
  planRowCurrent: {
    backgroundColor: "#EEF8F5",
    borderColor: "#BCE0D7",
  },
  planName: { fontSize: 13, fontWeight: "700", color: "#12232B" },
  planMeta: { fontSize: 11, color: "#60747D" },
  price: { fontSize: 13, fontWeight: "800", color: "#12232B" },
  upgradeBtn: {
    backgroundColor: "#087F72",
    borderRadius: 8,
    paddingHorizontal: 10,
    paddingVertical: 4,
  },
  upgradeBtnDisabled: {
    opacity: 0.55,
  },
  upgradeBtnText: { fontSize: 11, fontWeight: "700", color: "#FFFFFF" },
});
