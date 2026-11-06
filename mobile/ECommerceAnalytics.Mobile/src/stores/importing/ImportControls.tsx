import React, { useState } from "react";
import {
  Modal,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  View,
} from "react-native";

export type ImportOption = { value: string; label: string; disabled?: boolean };
export function ImportChoice({
  label,
  value,
  options,
  onChange,
  disabled = false,
}: {
  label: string;
  value: string;
  options: ImportOption[];
  onChange: (value: string) => void;
  disabled?: boolean;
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
        aria-expanded={open}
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
export function ImportCheck({
  label,
  checked,
  onChange,
  disabled = false,
}: {
  label: string;
  checked: boolean;
  onChange: () => void;
  disabled?: boolean;
}) {
  return (
    <Pressable
      accessibilityRole="checkbox"
      accessibilityLabel={label}
      accessibilityState={{ checked, disabled }}
      aria-checked={checked}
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
const s = StyleSheet.create({
  field: { gap: 7 },
  label: { color: "#14233C", fontSize: 13, fontWeight: "600" },
  text: { color: "#334D63", lineHeight: 22 },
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
  heading: { color: "#14233C", fontSize: 21, fontWeight: "700" },
  option: { padding: 16, borderRadius: 10 },
  selected: { backgroundColor: "#D4EFE5" },
  disabled: { opacity: 0.4 },
  link: { color: "#087F72", fontWeight: "600", lineHeight: 22 },
  check: { backgroundColor: "#F1F7F6", padding: 14, borderRadius: 12 },
});
