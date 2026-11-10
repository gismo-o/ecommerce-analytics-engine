import React, { useState } from "react";
import { Pressable, StyleSheet, Text, View } from "react-native";
import { groupCsvErrors, type CsvFieldError } from "./types";

export function ImportErrors({ errors }: { errors: CsvFieldError[] }) {
  const [details, setDetails] = useState(false);
  if (!errors.length) return null;
  return (
    <View style={s.box} accessibilityRole="alert">
      <Text style={s.title}>Birkaç alanı kontrol edelim</Text>
      <Text style={s.text}>
        Raporların değişmedi. Aşağıdaki seçimi veya dosyadaki ilgili alanı
        düzelt.
      </Text>
      {groupCsvErrors(errors).map((group) => (
        <View key={group.field} style={s.group}>
          <Text style={s.label}>
            {group.label}
            {group.rows.length ? ` · ${group.rows.length} satır` : ""}
          </Text>
          <Text style={s.text}>{group.messages[0]}</Text>
          {group.rows.length > 0 && (
            <Text style={s.small}>
              Örnek satırlar: {group.rows.slice(0, 3).join(", ")}
              {group.rows.length > 3 ? "…" : ""}
            </Text>
          )}
        </View>
      ))}
      <Pressable
        accessibilityRole="button"
        accessibilityState={{ expanded: details }}
        aria-expanded={details}
        onPress={() => setDetails(!details)}
      >
        <Text style={s.link}>
          {details ? "Satır ayrıntılarını gizle" : "Satır ayrıntılarını göster"}
        </Text>
      </Pressable>
      {details && (
        <View style={s.group}>
          <Text style={s.small}>İlk 50 alan hatası gösterilir.</Text>
          {errors.map((e, index) => (
            <Text key={index} style={s.small}>
              Satır {e.row || "—"}: {e.message}
            </Text>
          ))}
        </View>
      )}
    </View>
  );
}
const s = StyleSheet.create({
  box: { backgroundColor: "#FFF5EF", padding: 16, borderRadius: 14, gap: 12 },
  title: { color: "#763F2A", fontWeight: "700", fontSize: 16 },
  label: { color: "#763F2A", fontWeight: "700" },
  text: { color: "#76584B", lineHeight: 21 },
  small: { color: "#76584B", lineHeight: 20, fontSize: 12 },
  group: { gap: 5 },
  link: { color: "#087F72", fontWeight: "600", lineHeight: 22 },
});
