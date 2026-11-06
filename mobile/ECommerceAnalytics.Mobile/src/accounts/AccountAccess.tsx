import React, { useRef, useState } from "react";
import {
  ActivityIndicator,
  Pressable,
  StyleSheet,
  Text,
  TextInput,
  View,
} from "react-native";
import type { StoreClient } from "../stores/client";

type Mode = "login" | "register" | "forgot" | "resend";
export function AccountAccess({
  client,
  onAuthenticated,
  onOpenLink,
}: {
  client: StoreClient | null;
  onAuthenticated: (user: { id: string; email: string }) => Promise<void>;
  onOpenLink: (link: string, apiBase: string) => void;
}) {
  const [mode, setMode] = useState<Mode>("login");
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [again, setAgain] = useState("");
  const [invite, setInvite] = useState("");
  const [link, setLink] = useState("");
  const [paste, setPaste] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const running = useRef(false);
  function change(next: Mode) {
    setMode(next);
    setPassword("");
    setAgain("");
    setError("");
    setNotice("");
  }
  async function submit() {
    if (!client || running.current) return;
    running.current = true;
    setBusy(true);
    setError("");
    setNotice("");
    try {
      if (mode === "login")
        await onAuthenticated(await client.login(email, password));
      else {
        if (mode === "register") await client.register(email, password, invite);
        else
          await client.requestAccountEmail(
            email,
            mode === "forgot" ? "forgot-password" : "resend-confirmation",
          );
        setNotice(
          "Uygun bir hesap varsa talebin alındı. E-postanı ve istenmeyen posta klasörünü kontrol et. Bağlantıyı açtıktan sonra işlemi onayla.",
        );
        if (mode === "register") setMode("login");
      }
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setPassword("");
      setAgain("");
      setInvite("");
      setBusy(false);
      running.current = false;
    }
  }
  const credentials = mode === "login" || mode === "register";
  const title =
    mode === "forgot"
      ? "Parolanı yenile"
      : mode === "resend"
        ? "Doğrulama bağlantısı iste"
        : "Hesabına eriş";
  return (
    <View style={s.card}>
      <Text style={s.title}>{title}</Text>
      {credentials && (
        <View style={s.row}>
          {(["login", "register"] as const).map((m) => (
            <Pressable
              key={m}
              disabled={busy}
              onPress={() => change(m)}
              style={[s.tab, m === mode && s.selected]}
            >
              <Text style={s.tabText}>
                {m === "login" ? "Giriş yap" : "Hesap oluştur"}
              </Text>
            </Pressable>
          ))}
        </View>
      )}
      {notice ? (
        <View style={s.notice} accessibilityRole="alert">
          <Text style={s.body}>{notice}</Text>
        </View>
      ) : null}
      {error ? (
        <Text style={s.error} accessibilityRole="alert">
          {error}
        </Text>
      ) : null}
      <Text style={s.label}>E-posta</Text>
      <TextInput
        accessibilityLabel="E-posta"
        style={s.input}
        value={email}
        onChangeText={setEmail}
        keyboardType="email-address"
        autoCapitalize="none"
        autoCorrect={false}
        autoComplete="email"
        maxLength={254}
        editable={!busy}
      />
      {credentials && (
        <>
          <Text style={s.label}>Parola</Text>
          <TextInput
            accessibilityLabel="Parola"
            style={s.input}
            value={password}
            onChangeText={setPassword}
            secureTextEntry
            autoComplete={
              mode === "register" ? "new-password" : "current-password"
            }
            maxLength={128}
            editable={!busy}
          />
        </>
      )}
      {mode === "register" && (
        <>
          <Text style={s.small}>
            En az 12 karakter. Birkaç kelimelik uzun bir parola kullanabilirsin.
          </Text>
          <Text style={s.label}>Parolayı tekrar yaz</Text>
          <TextInput
            accessibilityLabel="Parolayı tekrar yaz"
            style={s.input}
            value={again}
            onChangeText={setAgain}
            secureTextEntry
            maxLength={128}
            editable={!busy}
          />
          <Text style={s.label}>Davet kodu — özel beta</Text>
          <TextInput
            accessibilityLabel="Davet kodu"
            style={s.input}
            value={invite}
            onChangeText={setInvite}
            autoCapitalize="none"
            maxLength={128}
            editable={!busy}
          />
        </>
      )}
      <Pressable
        accessibilityRole="button"
        disabled={
          !client ||
          busy ||
          !email ||
          (credentials && password.length < 12) ||
          (mode === "register" && password !== again)
        }
        onPress={submit}
        style={[
          s.button,
          (!client ||
            busy ||
            !email ||
            (credentials && password.length < 12) ||
            (mode === "register" && password !== again)) &&
            s.disabled,
        ]}
      >
        {busy ? (
          <ActivityIndicator color="white" />
        ) : (
          <Text style={s.buttonText}>
            {mode === "login"
              ? "Güvenli giriş yap"
              : mode === "register"
                ? "Hesabımı oluştur"
                : "Bağlantı iste"}
          </Text>
        )}
      </Pressable>
      {mode === "login" ? (
        <>
          <Pressable disabled={busy} onPress={() => change("forgot")}>
            <Text style={s.link}>Parolamı unuttum</Text>
          </Pressable>
          <Pressable disabled={busy} onPress={() => change("resend")}>
            <Text style={s.link}>Doğrulama e-postasını tekrar iste</Text>
          </Pressable>
        </>
      ) : (
        <Pressable disabled={busy} onPress={() => change("login")}>
          <Text style={s.link}>← Girişe dön</Text>
        </Pressable>
      )}
      <Text style={s.small}>
        Giriş için e-posta doğrulaması gerekir. Doğrulama bağlantısı 24 saat,
        parola yenileme bağlantısı 30 dakika geçerlidir.
      </Text>
      <Pressable disabled={busy} onPress={() => setPaste(!paste)}>
        <Text style={s.link}>E-postadaki bağlantıyı bu uygulamada aç</Text>
      </Pressable>
      {paste && (
        <>
          <TextInput
            accessibilityLabel="E-postadaki hesap bağlantısı"
            style={s.input}
            value={link}
            onChangeText={setLink}
            autoCapitalize="none"
            autoCorrect={false}
            placeholder="E-postadaki bağlantıyı yapıştır"
            maxLength={12000}
          />
          <Pressable
            disabled={!client || !link || busy}
            style={s.tab}
            onPress={() => {
              try {
                onOpenLink(link, client!.base);
                setLink("");
              } catch (e) {
                setError((e as Error).message);
              }
            }}
          >
            <Text style={s.link}>Bağlantıyı aç</Text>
          </Pressable>
        </>
      )}
    </View>
  );
}
const s = StyleSheet.create({
  card: {
    backgroundColor: "white",
    borderColor: "#E5ECF3",
    borderWidth: 1,
    borderRadius: 22,
    padding: 22,
    gap: 16,
  },
  title: { fontSize: 21, fontWeight: "700", color: "#14233C" },
  row: { flexDirection: "row", gap: 8 },
  tab: { padding: 12, borderRadius: 10, backgroundColor: "#F0F4F8" },
  selected: { backgroundColor: "#D4EFE5" },
  tabText: { color: "#214A54", fontWeight: "600" },
  label: { fontSize: 13, fontWeight: "600", color: "#14233C" },
  input: {
    minHeight: 50,
    padding: 14,
    borderWidth: 1,
    borderColor: "#DCE5EE",
    borderRadius: 12,
    backgroundColor: "#FAFCFE",
    color: "#14233C",
  },
  button: {
    padding: 16,
    minHeight: 50,
    alignItems: "center",
    borderRadius: 14,
    backgroundColor: "#087F72",
  },
  buttonText: { color: "white", fontWeight: "700" },
  disabled: { opacity: 0.45 },
  link: { color: "#087F72", fontWeight: "600", fontSize: 13 },
  notice: { padding: 14, backgroundColor: "#E1F3EB", borderRadius: 12 },
  body: { color: "#526D80", lineHeight: 22 },
  small: { color: "#718198", fontSize: 12, lineHeight: 20 },
  error: { color: "#9A3B32", lineHeight: 22 },
});
