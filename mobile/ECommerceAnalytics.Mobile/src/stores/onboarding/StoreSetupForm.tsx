import React, { useState } from "react";
import { Pressable, StyleSheet, Text, TextInput, View } from "react-native";

const currencies = ["TRY", "GBP", "EUR", "USD"];
const zones = ["Europe/Istanbul", "Europe/London", "Europe/Berlin", "America/New_York", "UTC"];

export function StoreSetupForm({ disabled, onCreate }: {
  disabled: boolean;
  onCreate: (name: string, currency: string, timeZone: string) => Promise<void>;
}) {
  const [name, setName] = useState("");
  const [currency, setCurrency] = useState("TRY");
  const [zone, setZone] = useState("Europe/Istanbul");
  const [advanced, setAdvanced] = useState(false);
  return <View style={s.card}>
    <Text style={s.label}>Mağaza adı</Text>
    <TextInput accessibilityLabel="Mağaza adı" value={name} onChangeText={setName}
      maxLength={80} editable={!disabled} placeholder="Örneğin: Ada Tasarım" style={s.input} />
    <Text style={s.body}>Shopify mağazanı bağlayınca para birimi ve saat dilimini Shopify’dan alabilirsin.</Text>
    <Pressable accessibilityRole="button" accessibilityState={{ expanded: advanced, disabled }} disabled={disabled}
      onPress={() => setAdvanced(!advanced)} style={s.action}>
      <Text style={s.link}>{advanced ? "Ayarları kapat" : `Dosya yükleyeceğim · ${currency} · ${zone}`}</Text>
    </Pressable>
    {advanced && <>
      <Text style={s.label}>Satış dosyasının para birimi</Text>
      <View style={s.choices}>{currencies.map(value => <Pressable key={value} accessibilityRole="button"
        accessibilityState={{ selected: currency === value, disabled }} disabled={disabled}
        onPress={() => setCurrency(value)} style={[s.choice, currency === value && s.selected]}>
        <Text style={s.label}>{value}</Text>
      </Pressable>)}</View>
      <Text style={s.label}>Mağazanın saat dilimi</Text>
      <View style={s.choices}>{zones.map(value => <Pressable key={value} accessibilityRole="button"
        accessibilityState={{ selected: zone === value, disabled }} disabled={disabled}
        onPress={() => setZone(value)} style={[s.choice, zone === value && s.selected]}>
        <Text style={s.label}>{value}</Text>
      </Pressable>)}</View>
      <Text style={s.body}>Veri aktardıktan sonra bu ayarlar değişmez. Döviz dönüşümü yapılmaz.</Text>
    </>}
    <Pressable accessibilityRole="button" accessibilityState={{ disabled: disabled || !name.trim() }}
      disabled={disabled || !name.trim()} onPress={() => void onCreate(name.trim(), currency, zone)}
      style={[s.button, (disabled || !name.trim()) && { opacity: 0.45 }]}>
      <Text style={s.buttonText}>Mağazayı oluştur</Text>
    </Pressable>
  </View>;
}
const s = StyleSheet.create({
  card: { backgroundColor: "white", borderColor: "#E5ECF3", borderWidth: 1, borderRadius: 22, padding: 22, gap: 14 },
  input: { minHeight: 50, borderRadius: 12, borderWidth: 1, borderColor: "#DCE5EE", paddingHorizontal: 14, color: "#14233C", fontSize: 15, backgroundColor: "#FAFCFE" },
  label: { color: "#14233C", fontSize: 13, fontWeight: "600" },
  body: { color: "#486078", fontSize: 14, lineHeight: 23 },
  link: { color: "#087F72", fontSize: 13, fontWeight: "600" },
  action: { minHeight: 44, justifyContent: "center" },
  choices: { flexDirection: "row", flexWrap: "wrap", gap: 7 },
  choice: { minHeight: 44, justifyContent: "center", paddingHorizontal: 12, borderRadius: 10, backgroundColor: "#EFF3F7" },
  selected: { backgroundColor: "#D0EEE4", borderWidth: 1, borderColor: "#A1D8C9" },
  button: { minHeight: 50, justifyContent: "center", alignItems: "center", borderRadius: 14, backgroundColor: "#087F72", padding: 16 },
  buttonText: { color: "white", fontSize: 14, fontWeight: "700" },
});
