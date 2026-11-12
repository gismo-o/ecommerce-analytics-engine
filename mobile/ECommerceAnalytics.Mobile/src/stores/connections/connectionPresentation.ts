import type { StoreConnectionState } from "../client";

export type ConnectionPhase = "loading" | "unavailable" | "paused" | "disconnected" | "connecting" | "reconnect" | "connected";

export function connectionPresentation(state: StoreConnectionState | null): { phase: ConnectionPhase; title: string } {
  if (!state) return { phase: "loading", title: "Shopify bağlantısı" };
  if (!state.available) return state.connection && state.connection.status !== "disconnected"
    ? { phase: "paused", title: "Shopify bağlantın kayıtlı" }
    : { phase: "unavailable", title: "Shopify mağazanı bağla" };
  switch (state.connection?.status) {
    case "connected": return { phase: "connected", title: "Shopify'a bağlı" };
    case "connecting": return { phase: "connecting", title: "Shopify izni bekleniyor" };
    case "reconnect_required": return { phase: "reconnect", title: "Shopify iznini yenile" };
    default: return { phase: "disconnected", title: "Shopify mağazanı bağla" };
  }
}
