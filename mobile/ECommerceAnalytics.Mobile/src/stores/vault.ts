import { Platform } from "react-native";
import * as SecureStore from "expo-secure-store";
import type { Session, SessionVault } from "./client";
const key = "commerce.private.session.v1";
// Browser auth uses HttpOnly cookies. Never persist credentials in localStorage.
export const sessionVault: SessionVault = {
  async read() {
    if (Platform.OS === "web") return null;
    const raw = await SecureStore.getItemAsync(key);
    if (!raw) return null;
    try {
      const value = JSON.parse(raw) as Session;
      return typeof value.base === "string" &&
        typeof value.accessToken === "string" &&
        typeof value.refreshToken === "string"
        ? value
        : null;
    } catch {
      await SecureStore.deleteItemAsync(key);
      return null;
    }
  },
  async write(value) {
    if (Platform.OS !== "web")
      await SecureStore.setItemAsync(key, JSON.stringify(value), {
        keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY,
      });
  },
  async clear() {
    if (Platform.OS !== "web") await SecureStore.deleteItemAsync(key);
  },
};
