import { shopifyAuthorizationUrl, shopifyDomain } from "./connections/links";
import { validatePrivateReport } from "./validation";
import type { ImportSource, ProductTaxSummary, Report } from "../types";
import { fromByteArray } from "base64-js";
import type {
  CsvInspection,
  CsvMappingDefinition,
  CsvMappingProfile,
} from "./importing/types";

export type Store = {
  id: string;
  name: string;
  currency: string;
  timeZone: string;
  activeImportId: string | null;
  version: number;
  publishedAt: string | null;
};
export type Preview = {
  taxes?: ProductTaxSummary | null;
  source?: ImportSource | null;
  jobId?: string;
  jobStatus?: string;
  id: string;
  expiresAt: string;
  baseVersion: number;
  rows: number;
  paidOrders: number;
  pendingRows: number;
  cancelledRows: number;
  anonymousRows: number;
  grossSales: number;
  refunds: number;
  netSales: number;
  currency: string;
};
export type ImportJob = {
  automatic?: boolean;
  id: string;
  storeId: string;
  status:
    | "preparing"
    | "fetching"
    | "ready"
    | "queued"
    | "processing"
    | "succeeded"
    | "failed"
    | "cancelled"
    | "expired";
  createdAt: string;
  expiresAt: string;
  attempts: number;
  canRetry: boolean;
  hasMapping: boolean;
  errorCode: string | null;
  message: string | null;
  preview: Preview;
  result: {
    importId: string;
    version: number;
    alreadyPublished: boolean;
    mappingMemory: "saved" | "existing" | "full" | "unavailable" | null;
  } | null;
};
export function jobPreview(job: ImportJob): Preview {
  return { ...job.preview, jobId: job.id, jobStatus: job.status };
}
export type StoreConnectionView = {
  provider: "shopify";
  status: "connecting" | "connected" | "reconnect_required" | "disconnected";
  shopDomain: string;
  shopName: string | null;
  currency: string | null;
  timeZone: string | null;
  verifiedAt: string | null;
  orderSyncSupported: boolean;
};
export type PlanDefinition = {
  code: string;
  name: string;
  description: string;
  maxStores: number;
  maxSyncDays: number;
  maxManualSnapshots: number;
  monthlyPriceTry: number;
  monthlyPriceUsd: number;
};
export type SubscriptionView = {
  planCode: string;
  planName: string;
  status: string;
  usedStores: number;
  maxStores: number;
  maxSyncDays: number;
  maxManualSnapshots: number;
  currentPeriodEnd?: string | null;
  plans: PlanDefinition[];
  billingEnabled?: boolean;
  checkoutUrls?: Record<string, string> | null;
};
export type PaymentIntentView = {
  id: string;
  planCode: string;
  amountMinor: number;
  currency: string;
  status: "created" | "pending" | "processing" | "succeeded" | "failed" | "cancelled" | "expired";
  provider: string;
  checkoutUrl: string | null;
  version: number;
  createdAt: string;
  expiresAt: string;
};
export type EtsyConnectionView = {
  provider: string;
  status: string;
  shopId: string;
  storeLabel?: string | null;
  currency: string;
  timeZone: string;
  verifiedAt?: string | null;
};
export type EtsyConnectionState = {
  available: boolean;
  connection: EtsyConnectionView | null;
};
export type EtsySyncResult = {
  importId: string;
  version: number;
  orders: number;
  lines: number;
  grossSales: number;
  refunds: number;
  netSales: number;
  currency: string;
  windowStart: string;
  windowEnd: string;
};
export type HepsiburadaConnectionView = {
  provider: string;
  status: string;
  merchantId: string;
  storeLabel?: string | null;
  currency: string;
  timeZone: string;
  verifiedAt?: string | null;
};
export type HepsiburadaConnectionState = {
  available: boolean;
  connection: HepsiburadaConnectionView | null;
};
export type HepsiburadaSyncResult = {
  importId: string;
  version: number;
  orders: number;
  lines: number;
  grossSales: number;
  refunds: number;
  netSales: number;
  currency: string;
  windowStart: string;
  windowEnd: string;
};
export type IkasConnectionView = {
  provider: string;
  status: string;
  storeName: string;
  storeLabel?: string | null;
  currency: string;
  timeZone: string;
  verifiedAt?: string | null;
};
export type IkasConnectionState = {
  available: boolean;
  connection: IkasConnectionView | null;
};
export type IkasSyncResult = {
  importId: string;
  version: number;
  orders: number;
  lines: number;
  grossSales: number;
  refunds: number;
  netSales: number;
  currency: string;
  windowStart: string;
  windowEnd: string;
};
export type WooCommerceConnectionView = {
  provider: string;
  status: string;
  storeUrl: string;
  storeLabel?: string | null;
  currency: string;
  timeZone: string;
  verifiedAt?: string | null;
};
export type WooCommerceConnectionState = {
  available: boolean;
  connection: WooCommerceConnectionView | null;
};
export type WooCommerceSyncResult = {
  importId: string;
  version: number;
  orders: number;
  lines: number;
  grossSales: number;
  refunds: number;
  netSales: number;
  currency: string;
  windowStart: string;
  windowEnd: string;
};
export type TrendyolConnectionView = {
  provider: string;
  status: string;
  sellerId: string;
  storeLabel?: string | null;
  currency: string;
  timeZone: string;
  verifiedAt?: string | null;
};
export type TrendyolConnectionState = {
  available: boolean;
  connection: TrendyolConnectionView | null;
};
export type TrendyolSyncResult = {
  importId: string;
  version: number;
  orders: number;
  lines: number;
  grossSales: number;
  refunds: number;
  netSales: number;
  currency: string;
  windowStart: string;
  windowEnd: string;
};
export type SalesPlatformOption = { id: string; name: string; kind: "store" | "marketplace" | "file"; availability: "available" | "unavailable" | "planned" };
export type StorePlatformCatalog = { platforms: SalesPlatformOption[]; linkedPlatform: string | null };
export type StoreConnectionState = {
  available: boolean;
  connection: StoreConnectionView | null;
  automaticRefresh?: AutomaticRefreshState;
  testPreviewAvailable?: boolean;
};
export type LiveUpdatesState = { available: boolean; enabled: boolean; pending: boolean; lastReceivedAt: string | null; lastAppliedAt: string | null };
export type AutomaticRefreshState = {
  liveUpdates?: LiveUpdatesState;
  enabled: boolean;
  canEnable: boolean;
  nextRunAt: string | null;
  lastSucceededAt: string | null;
  errorCode: string | null;
  message: string | null;
  activeJobId: string | null;
};
export type Session = {
  base: string;
  accessToken: string;
  refreshToken: string;
};
export interface SessionVault {
  read(): Promise<Session | null>;
  write(value: Session): Promise<void>;
  clear(): Promise<void>;
}
export class ApiError extends Error {
  constructor(
    public status: number,
    message: string,
    public code = "",
    public errors: { row: number; field: string; message: string }[] = [],
  ) {
    super(message);
  }
}
export function privateApiUrl(value: string, web: boolean): string {
  const u = new URL(value.trim());
  if (
    u.username ||
    u.password ||
    u.pathname !== "/" ||
    u.search ||
    u.hash ||
    (u.protocol !== "https:" &&
      !(
        web &&
        u.protocol === "http:" &&
        ["localhost", "127.0.0.1"].includes(u.hostname)
      ))
  )
    throw new Error(
      "Mağaza hesabı için HTTPS sunucusu gerekir. Geliştirmede yalnızca bu bilgisayarın localhost adresi kullanılabilir.",
    );
  return u.origin;
}
export type ShopifyTestReport = {
  paidOrders: number;
  units: number;
  refundedUnits: number;
  grossSales: number;
  refunds: number;
  netSales: number;
  currency: string;
};

export type PrivacyRequest = {
  id: string; kind: string; status: string; dueAt: string; resolution: string | null;
};
export class StoreClient {
  privacyRequests(store: Store) { return this.request<PrivacyRequest[]>(`/api/stores/${store.id}/privacy/`); }
  privacyExport(store: Store, id: string, password: string) {
    return this.request<unknown>(`/api/stores/${store.id}/privacy/${id}/export`, { method: "POST", body: JSON.stringify({ password, action: "export" }) });
  }
  privacyComplete(store: Store, id: string, password: string, action: string) {
    return this.request<void>(`/api/stores/${store.id}/privacy/${id}/complete`, { method: "POST", body: JSON.stringify({ password, action }) });
  }

  private session: Session | null = null;
  private csrf = "";
  private refreshing: Promise<void> | null = null;
  readonly base: string;
  constructor(
    base: string,
    private web: boolean,
    private vault: SessionVault,
    private send: typeof fetch = fetch,
  ) {
    this.base = privateApiUrl(base, web);
  }
  async restore() {
    if (!this.web) {
      const saved = await this.vault.read();
      if (saved?.base === this.base) this.session = saved;
      else await this.vault.clear();
      if (!this.session) return null;
    }
    try {
      return await this.request<{ id: string; email: string }>(
        "/api/account/me",
      );
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) return null;
      throw e;
    }
  }
  private async raw(path: string, init: RequestInit = {}) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 30_000);
    try {
      return await this.send.call(globalThis, this.base + path, {
        ...init,
        signal: controller.signal,
        credentials: this.web ? "include" : "omit",
        redirect: "error",
      });
    } catch {
      const local =
        this.web &&
        ["localhost", "127.0.0.1"].includes(new URL(this.base).hostname);
      throw new Error(
        local
          ? `Yerel API'ye ulaşılamadı (${this.base}). API terminalini açık tutun ve sunucu adresini kontrol edin.`
          : "Sunucuya ulaşılamadı. Bağlantınızı kontrol edip tekrar deneyin.",
      );
    } finally {
      clearTimeout(timer);
    }
  }
  private async csrfToken() {
    if (!this.csrf) {
      const r = await this.raw("/api/account/csrf");
      if (!r.ok) throw new Error("Oturum doğrulaması alınamadı.");
      this.csrf = (await r.json()).token;
    }
    return this.csrf;
  }
  private async error(r: Response): Promise<never> {
    const body = await r.json().catch(() => ({}));
    const message =
      typeof body.title === "string"
        ? body.title
        : r.status === 401
          ? "Oturum süreniz doldu. Yeniden giriş yapın."
          : r.status === 413
            ? "Dosya en fazla 2 MB olabilir."
            : r.status === 422
              ? "Dosyada düzeltilmesi gereken alanlar var."
              : r.status === 404
                ? "Kayıt bulunamadı."
                : "İşlem tamamlanamadı. Tekrar deneyin.";
    throw new ApiError(
      r.status,
      message,
      body.code,
      Array.isArray(body.errors) ? body.errors : [],
    );
  }
  async register(email: string, password: string, inviteCode?: string) {
    return this.accountCommand("/register", {
      email: email.trim(),
      password,
      inviteCode,
    });
  }
  async requestAccountEmail(
    email: string,
    kind: "forgot-password" | "resend-confirmation",
  ) {
    return this.accountCommand(`/${kind}`, { email: email.trim() });
  }
  async consumeAccountLink(
    action: { kind: "confirm" | "reset"; userId: string; code: string },
    newPassword?: string,
  ) {
    return this.accountCommand(
      action.kind === "confirm" ? "/confirm-email" : "/reset-password",
      {
        userId: action.userId,
        code: action.code,
        ...(newPassword ? { newPassword } : {}),
      },
    );
  }
  private async accountCommand(path: string, body: unknown) {
    const headers: Record<string, string> = {
      "Content-Type": "application/json",
    };
    if (this.web) headers["X-CSRF-TOKEN"] = await this.csrfToken();
    const response = await this.raw("/api/account" + path, {
      method: "POST",
      headers,
      body: JSON.stringify(body),
    });
    if (!response.ok) {
      if (response.status === 403) this.csrf = "";
      await this.error(response);
    }
    this.csrf = "";
    return response.json();
  }
  async login(email: string, password: string) {
    const body = JSON.stringify({ email: email.trim(), password });
    const headers: Record<string, string> = {
      "Content-Type": "application/json",
    };
    if (this.web) headers["X-CSRF-TOKEN"] = await this.csrfToken();
    const response = await this.raw(
      `/api/account/login${this.web ? "?useCookies=true" : ""}`,
      { method: "POST", headers, body },
    );
    if (!response.ok) await this.error(response);
    if (!this.web) await this.acceptTokens(response);
    this.csrf = ""; // Antiforgery tokens bind to the authenticated identity.
    return this.request<{ id: string; email: string }>("/api/account/me");
  }
  private async acceptTokens(r: Response) {
    const body = await r.json();
    if (
      typeof body.accessToken !== "string" ||
      typeof body.refreshToken !== "string"
    )
      throw new Error("Sunucunun oturum yanıtı geçersiz.");
    const session = {
      base: this.base,
      accessToken: body.accessToken,
      refreshToken: body.refreshToken,
    };
    // Persist the rotated pair before exposing it to concurrent requests.
    await this.vault.write(session);
    this.session = session;
  }
  private async refresh() {
    if (!this.refreshing)
      this.refreshing = (async () => {
        if (!this.session) throw new ApiError(401, "Yeniden giriş yapın.");
        const response = await this.raw("/api/account/refresh", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ refreshToken: this.session.refreshToken }),
        });
        if (!response.ok) {
          await this.clear();
          await this.error(response);
        }
        await this.acceptTokens(response);
      })().finally(() => {
        this.refreshing = null;
      });
    return this.refreshing;
  }
  async request<T>(
    path: string,
    init: RequestInit = {},
    retried = false,
  ): Promise<T> {
    const headers = new Headers(init.headers);
    if (this.session && !this.web)
      headers.set("Authorization", `Bearer ${this.session.accessToken}`);
    if (this.web && init.method && !["GET", "HEAD"].includes(init.method))
      headers.set("X-CSRF-TOKEN", await this.csrfToken());
    const response = await this.raw(path, { ...init, headers });
    if (response.status === 401 && !this.web && this.session && !retried) {
      await this.refresh();
      return this.request<T>(path, init, true);
    }
    if (!response.ok) {
      if (response.status === 401) await this.clear();
      if (response.status === 403) this.csrf = "";
      return this.error(response);
    }
    return response.status === 204 ? (undefined as T) : response.json();
  }
  stores() {
    return this.request<Store[]>("/api/stores/");
  }
  create(name: string, currency: string, timeZone: string) {
    return this.request<Store>("/api/stores/", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ name, currency, timeZone }),
    });
  }
  preview(store: Store, csv: Uint8Array | string) {
    return this.request<Preview>(`/api/stores/${store.id}/previews`, {
      method: "POST",
      headers: { "Content-Type": "text/csv; charset=utf-8" },
      body: csv as unknown as BodyInit,
    });
  }
  inspectCsv(store: Store, bytes: Uint8Array, delimiter = "auto") {
    return this.request<CsvInspection>(
      `/api/stores/${store.id}/imports/inspect?delimiter=${encodeURIComponent(delimiter)}`,
      {
        method: "POST",
        headers: { "Content-Type": "text/csv; charset=utf-8" },
        body: bytes as unknown as BodyInit,
      },
    );
  }
  previewMapped(
    store: Store,
    bytes: Uint8Array,
    definition: CsvMappingDefinition,
  ) {
    return this.request<Preview>(`/api/stores/${store.id}/previews/mapped`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ contentBase64: fromByteArray(bytes), definition }),
    });
  }
  async prepareMapped(
    store: Store,
    bytes: Uint8Array,
    definition: CsvMappingDefinition,
  ) {
    const job = await this.request<ImportJob>(
      `/api/stores/${store.id}/import-jobs/mapped`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          contentBase64: fromByteArray(bytes),
          definition,
        }),
      },
    );
    return jobPreview(job);
  }
  async prepareTemplate(store: Store, bytes: Uint8Array | string) {
    const job = await this.request<ImportJob>(
      `/api/stores/${store.id}/import-jobs`,
      {
        method: "POST",
        headers: { "Content-Type": "text/csv; charset=utf-8" },
        body: bytes as unknown as BodyInit,
      },
    );
    return jobPreview(job);
  }
  importJobs(store: Store) {
    return this.request<ImportJob[]>(`/api/stores/${store.id}/import-jobs`);
  }
  importJob(store: Store, id: string) {
    return this.request<ImportJob>(
      `/api/stores/${store.id}/import-jobs/${encodeURIComponent(id)}`,
    );
  }
  queueImport(store: Store, id: string, rememberMapping = false) {
    return this.request<ImportJob>(
      `/api/stores/${store.id}/import-jobs/${encodeURIComponent(id)}/confirm`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ rememberMapping }),
      },
    );
  }
  cancelImport(store: Store, id: string) {
    return this.request<ImportJob>(
      `/api/stores/${store.id}/import-jobs/${encodeURIComponent(id)}/cancel`,
      { method: "POST" },
    );
  }
  retryImport(store: Store, id: string) {
    return this.request<ImportJob>(
      `/api/stores/${store.id}/import-jobs/${encodeURIComponent(id)}/retry`,
      { method: "POST" },
    );
  }
  mappingProfiles(store: Store) {
    return this.request<CsvMappingProfile[]>(
      `/api/stores/${store.id}/mapping-profiles`,
    );
  }
  saveMappingProfile(
    store: Store,
    name: string,
    definition: CsvMappingDefinition,
  ) {
    return this.request<CsvMappingProfile>(
      `/api/stores/${store.id}/mapping-profiles`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ name, definition }),
      },
    );
  }
  deleteMappingProfile(store: Store, id: string) {
    return this.request<void>(
      `/api/stores/${store.id}/mapping-profiles/${encodeURIComponent(id)}`,
      { method: "DELETE" },
    );
  }
  confirm(store: Store, id: string, rememberMapping = false) {
    return this.request<{
      importId: string;
      version: number;
      alreadyPublished: boolean;
      mappingMemory: "saved" | "existing" | "full" | "unavailable" | null;
    }>(`/api/stores/${store.id}/previews/${id}/confirm`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ rememberMapping }),
    });
  }
  previewShopifyTestOrders(store: Store) {
    return this.request<ShopifyTestReport>(
      `/api/stores/${store.id}/connections/shopify/test-preview`, { method: "POST" },
    );
  }
  prepareShopifyOrders(store: Store) {
    return this.request<ImportJob>(`/api/stores/${store.id}/connections/shopify/orders`, { method: "POST" });
  }
  prepareShopifyReport(store: Store) {
    return this.request<{ store: Store; job: ImportJob }>(`/api/stores/${store.id}/connections/shopify/prepare`, { method: "POST" });
  }
  setAutomaticRefresh(store: Store, enabled: boolean) {
    return this.request<AutomaticRefreshState>(`/api/stores/${store.id}/connections/shopify/automatic-refresh`, {
      method: "PUT", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ enabled }),
    });
  }
  salesPlatforms(store: Store) {
    return this.request<StorePlatformCatalog>(`/api/stores/${store.id}/platforms`);
  }
  shopifyConnection(store: Store) {
    return this.request<StoreConnectionState>(
      `/api/stores/${store.id}/connections/shopify`,
    );
  }
  async startShopify(store: Store, input: string) {
    if (!this.web)
      throw new ApiError(409, "Shopify bağlantısını web panelinde başlat.");
    const shop = shopifyDomain(input);
    const result = await this.request<{ authorizationUrl: string }>(
      `/api/stores/${store.id}/connections/shopify/start`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ shop }),
      },
    );
    return shopifyAuthorizationUrl(result.authorizationUrl, shop, this.base);
  }
  verifyShopify(store: Store) {
    return this.request<StoreConnectionView>(
      `/api/stores/${store.id}/connections/shopify/verify`,
      { method: "POST" },
    );
  }
  setLiveUpdates(store: Store, enabled: boolean) {
    return this.request<LiveUpdatesState>(`/api/stores/${store.id}/connections/shopify/live-updates`, { method: "PUT", body: JSON.stringify({ enabled }) });
  }
  useShopifySettings(store: Store) {
    return this.request<Store>(`/api/stores/${store.id}/connections/shopify/use-settings`, { method: "POST" });
  }
  disconnectShopify(store: Store) {
    return this.request<void>(`/api/stores/${store.id}/connections/shopify`, {
      method: "DELETE",
    });
  }
  trendyolConnection(store: Store) {
    return this.request<TrendyolConnectionState>(
      `/api/stores/${store.id}/connections/trendyol`,
    );
  }
  connectTrendyol(store: Store, sellerId: string, apiKey: string, apiSecret: string, storeLabel?: string) {
    return this.request<TrendyolConnectionView>(
      `/api/stores/${store.id}/connections/trendyol/connect`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ sellerId, apiKey, apiSecret, storeLabel }),
      },
    );
  }
  syncTrendyolOrders(store: Store, days = 60) {
    return this.request<TrendyolSyncResult>(
      `/api/stores/${store.id}/connections/trendyol/sync`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ days }),
      },
    );
  }
  disconnectTrendyol(store: Store) {
    return this.request<void>(`/api/stores/${store.id}/connections/trendyol`, {
      method: "DELETE",
    });
  }
  wooCommerceConnection(store: Store) {
    return this.request<WooCommerceConnectionState>(
      `/api/stores/${store.id}/connections/woocommerce`,
    );
  }
  connectWooCommerce(store: Store, storeUrl: string, consumerKey: string, consumerSecret: string, storeLabel?: string) {
    return this.request<WooCommerceConnectionView>(
      `/api/stores/${store.id}/connections/woocommerce/connect`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ storeUrl, consumerKey, consumerSecret, storeLabel }),
      },
    );
  }
  syncWooCommerceOrders(store: Store, days = 60) {
    return this.request<WooCommerceSyncResult>(
      `/api/stores/${store.id}/connections/woocommerce/sync`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ days }),
      },
    );
  }
  disconnectWooCommerce(store: Store) {
    return this.request<void>(`/api/stores/${store.id}/connections/woocommerce`, {
      method: "DELETE",
    });
  }
  ikasConnection(store: Store) {
    return this.request<IkasConnectionState>(
      `/api/stores/${store.id}/connections/ikas`,
    );
  }
  connectIkas(store: Store, storeName: string, clientId: string, clientSecret: string, storeLabel?: string) {
    return this.request<IkasConnectionView>(
      `/api/stores/${store.id}/connections/ikas/connect`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ storeName, clientId, clientSecret, storeLabel }),
      },
    );
  }
  syncIkasOrders(store: Store, days = 60) {
    return this.request<IkasSyncResult>(
      `/api/stores/${store.id}/connections/ikas/sync`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ days }),
      },
    );
  }
  disconnectIkas(store: Store) {
    return this.request<void>(`/api/stores/${store.id}/connections/ikas`, {
      method: "DELETE",
    });
  }
  hepsiburadaConnection(store: Store) {
    return this.request<HepsiburadaConnectionState>(
      `/api/stores/${store.id}/connections/hepsiburada`,
    );
  }
  connectHepsiburada(store: Store, merchantId: string, serviceKey: string, userAgent?: string, storeLabel?: string) {
    return this.request<HepsiburadaConnectionView>(
      `/api/stores/${store.id}/connections/hepsiburada/connect`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ merchantId, serviceKey, userAgent, storeLabel }),
      },
    );
  }
  syncHepsiburadaOrders(store: Store, days = 60) {
    return this.request<HepsiburadaSyncResult>(
      `/api/stores/${store.id}/connections/hepsiburada/sync`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ days }),
      },
    );
  }
  disconnectHepsiburada(store: Store) {
    return this.request<void>(`/api/stores/${store.id}/connections/hepsiburada`, {
      method: "DELETE",
    });
  }
  etsyConnection(store: Store) {
    return this.request<EtsyConnectionState>(
      `/api/stores/${store.id}/connections/etsy`,
    );
  }
  connectEtsy(store: Store, shopId: string, apiKey: string, accessToken: string, storeLabel?: string) {
    return this.request<EtsyConnectionView>(
      `/api/stores/${store.id}/connections/etsy/connect`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ shopId, apiKey, accessToken, storeLabel }),
      },
    );
  }
  syncEtsyOrders(store: Store, days = 60) {
    return this.request<EtsySyncResult>(
      `/api/stores/${store.id}/connections/etsy/sync`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ days }),
      },
    );
  }
  disconnectEtsy(store: Store) {
    return this.request<void>(`/api/stores/${store.id}/connections/etsy`, {
      method: "DELETE",
    });
  }
  async report(store: Store, period: string): Promise<Report> {
    const raw = await this.request<unknown>(
      `/api/stores/${store.id}/reports/${encodeURIComponent(period)}`,
    );
    return validatePrivateReport(raw, store, period);
  }
  delete(store: Store) {
    return this.request<void>(`/api/stores/${store.id}`, { method: "DELETE" });
  }
  subscription() {
    return this.request<SubscriptionView>("/api/account/subscription");
  }
  createCheckoutIntent(planCode: "pro" | "business", idempotencyKey: string) {
    return this.request<PaymentIntentView>("/api/billing/checkout-intents", {
      method: "POST",
      headers: {
        "Content-Type": "application/json",
        "Idempotency-Key": idempotencyKey,
      },
      body: JSON.stringify({ planCode }),
    });
  }
  getCheckoutIntent(intentId: string) {
    return this.request<PaymentIntentView>(`/api/billing/checkout-intents/${intentId}`);
  }
  async deleteAccount(password: string) {
    await this.request<void>("/api/account/delete", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ password }),
    });
    if (!this.web) await this.vault.clear();
  }
  async logout() {
    try {
      await this.request("/api/account/logout", { method: "POST" });
    } finally {
      await this.clear();
    }
  }
  async clear() {
    this.session = null;
    this.csrf = "";
    await this.vault.clear();
  }
}

