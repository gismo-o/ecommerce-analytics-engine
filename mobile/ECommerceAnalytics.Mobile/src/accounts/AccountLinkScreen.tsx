import React, { useState } from "react";
import {
  ActivityIndicator,
  KeyboardAvoidingView,
  Platform,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  TextInput,
  View,
} from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { StoreClient } from "../stores/client";
import { sessionVault } from "../stores/vault";
import type { AccountLink } from "./links";

export function AccountLinkScreen({
  action: initial,
  apiBase,
  onClose,
}: {
  action: AccountLink;
  apiBase: string;
  onClose: () => void;
}) {
  const [action, setAction] = useState<AccountLink | null>(initial);
  const [password, setPassword] = useState("");
  const [again, setAgain] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [done, setDone] = useState(false);
  const kind = initial.kind;
  async function consume() {
    if (!action || busy) return;
    setBusy(true);
    setError("");
    try {
      // Do not restore/sign in an account from an email link. API origin is configured independently.
      const client = new StoreClient(
        apiBase,
        Platform.OS === "web",
        sessionVault,
      );
      await client.consumeAccountLink(
        action,
        kind === "reset" ? password : undefined,
      );
      setAction(null);
      setPassword("");
      setAgain("");
      setDone(true);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  }
  return (
    <SafeAreaView style={s.safe}>
      <KeyboardAvoidingView
        style={s.keyboard}
        behavior={Platform.OS === "ios" ? "padding" : "height"}
      >
        <ScrollView
          contentContainerStyle={s.scroll}
          keyboardShouldPersistTaps="handled"
        >
          <View style={s.card}>
            <Text style={s.brand}>Commerce Analytics</Text>
            <Text style={s.title}>
              {done
                ? "İşlem tamamlandı"
                : kind === "confirm"
                  ? "E-postanı doğrula"
                  : "Yeni parolanı belirle"}
            </Text>
            <Text style={s.body}>
              {done
                ? kind === "confirm"
                  ? "E-posta adresin doğrulandı. Hesabına giriş yapabilirsin."
                  : "Parolan yenilendi ve önceki oturumların sonlandırıldı. Yeni parolanla giriş yap."
                : "Bağlantıyı açmak tek başına hesabında değişiklik yapmaz. Aşağıdaki işlemi onayla."}
            </Text>
            {error ? (
              <Text style={s.error} accessibilityRole="alert">
                {error}
              </Text>
            ) : null}
            {!done && kind === "reset" && (
              <>
                <Text style={s.label}>Yeni parola — en az 12 karakter</Text>
                <TextInput
                  accessibilityLabel="Yeni parola"
                  style={s.input}
                  value={password}
                  onChangeText={setPassword}
                  secureTextEntry
                  autoComplete="new-password"
                  maxLength={128}
                  editable={!busy}
                />
                <Text style={s.label}>Yeni parolayı tekrar yaz</Text>
                <TextInput
                  accessibilityLabel="Yeni parolayı tekrar yaz"
                  style={s.input}
                  value={again}
                  onChangeText={setAgain}
                  secureTextEntry
                  maxLength={128}
                  editable={!busy}
                />
              </>
            )}
            {!done && (
              <Pressable
                accessibilityRole="button"
                style={[
                  s.button,
                  (busy ||
                    (kind === "reset" &&
                      (password.length < 12 || password !== again))) && {
                    opacity: 0.4,
                  },
                ]}
                disabled={
                  busy ||
                  (kind === "reset" &&
                    (password.length < 12 || password !== again))
                }
                onPress={consume}
              >
                {busy ? (
                  <ActivityIndicator color="white" />
                ) : (
                  <Text style={s.buttonText}>
                    {kind === "confirm"
                      ? "E-postamı doğrula"
                      : "Parolamı yenile"}
                  </Text>
                )}
              </Pressable>
            )}
            <Pressable disabled={busy} onPress={onClose}>
              <Text style={s.link}>
                {done ? "Tamam, uygulamaya dön" : "İptal et ve uygulamaya dön"}
              </Text>
            </Pressable>
            {!done && (
              <Text style={s.small}>
                Süresi dolmuş veya kullanılmış bağlantılar için giriş ekranından
                yeni bağlantı isteyebilirsin.
              </Text>
            )}
          </View>
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}
const s = StyleSheet.create({
  safe: {
    flex: 1,
    backgroundColor: "#F4F7FB",
  },
  keyboard: { flex: 1 },
  scroll: { flexGrow: 1, justifyContent: "center", padding: 24 },
  card: {
    alignSelf: "center",
    width: "100%",
    maxWidth: 480,
    borderRadius: 24,
    backgroundColor: "white",
    borderWidth: 1,
    borderColor: "#E5ECF3",
    padding: 26,
    gap: 20,
  },
  brand: { color: "#087F72", fontSize: 13, fontWeight: "700" },
  title: { color: "#14233C", fontSize: 27, fontWeight: "800" },
  body: { color: "#647993", lineHeight: 24 },
  label: { color: "#14233C", fontSize: 13 },
  input: {
    minHeight: 50,
    borderWidth: 1,
    borderColor: "#DCE5EE",
    padding: 14,
    borderRadius: 12,
    color: "#14233C",
  },
  button: {
    backgroundColor: "#087F72",
    borderRadius: 14,
    padding: 17,
    alignItems: "center",
  },
  buttonText: { color: "white", fontWeight: "700" },
  link: { color: "#087F72", fontWeight: "600" },
  error: { color: "#9A3B32", lineHeight: 22 },
  small: { color: "#718198", fontSize: 12, lineHeight: 20 },
});
