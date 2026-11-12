import React, { useState } from "react";
import { Pressable, Text, View } from "react-native";

export function CsvUploadSection({ hasWork, disabled, children }: {
  hasWork: boolean; disabled: boolean; children: React.ReactNode;
}) {
  const [expanded, setExpanded] = useState(false);
  const open = expanded || hasWork;
  return <View style={{ gap: 14 }}>
    <Pressable accessibilityRole="button" accessibilityState={{ expanded: open, disabled: disabled || hasWork }}
      aria-expanded={open} disabled={disabled || hasWork} onPress={() => setExpanded(!expanded)}
      style={{ paddingVertical: 14, minHeight: 44 }}>
      <Text style={{ color: "#087F72", fontWeight: "700" }}>{open ? "Dosyayla veri ekleme açık" : "Dosyayla veri ekle"}</Text>
    </Pressable>
    {open ? children : <Text style={{ color: "#56738D", lineHeight: 21 }}>Başka bir kaynaktan satış eklemek istersen CSV dosyası kullanabilirsin. Shopify bağlantısında dosya yüklemen gerekmez.</Text>}
  </View>;
}
