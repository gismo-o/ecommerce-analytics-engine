# Private Store Beta: Accounts and CSV Import

Güncel dosya seçme ve sütun eşleme akışı: [Farklı satış dosyalarını içe aktarma](flexible-csv-import.md).
Aşağıdaki eski CSV sözleşmesi, sabit şablon uç noktasını anlatır.

Issue #53 builds on the UCI mobile app in #51. This is a private beta, not a
publicly hosted service. Store accounts are disabled unless `StoreAccounts:Enabled`
is explicitly enabled. The historical UCI demo remains independently accessible.

## Yerel deneme — Windows PowerShell

Önce çalışmakta olan API terminalinde `Ctrl+C` yap. Proje kökünde:

```powershell
git fetch origin
git switch feat/account-email-recovery
git pull --ff-only origin feat/account-email-recovery
docker compose up -d --wait postgres
. .\scripts\set-local-dev-connection.ps1
.\scripts\run-store-beta.ps1
```

Yardımcı script yalnızca yerel `ecommerce_analytics` geliştirme veritabanını kabul
eder, API'yi derler, eklemeli migration'ları uygular/kontrol eder ve API'yi yalnızca
loopback üzerinde başlatır. Bağlantı bilgisini yazdırmaz. API'nin çıktısını kullanan
başka bir süreç varsa önce onu durdur; çalışan `.exe` üzerine build yapma.

İkinci PowerShell terminalinde proje kökünden:

```powershell
cd mobile/ECommerceAnalytics.Mobile
npm ci
$env:EXPO_PUBLIC_STORE_API_URL = "http://localhost:5156"
npx expo start --web --localhost --port 8081
```

1. Uygulamanın üstündeki **Mağazam** düğmesine bas.
2. **Hesap oluştur** ile kendi deneme hesabını oluştur. Yerel gelen kutusunda
   (http://localhost:8025) e-postanı doğrula; sonra giriş yap. Parola en az 12 karakterdir.
   Yerel Development ortamında davet kodunu boş bırakabilirsin.
3. Örneğin **Deneme Mağazam**, `TRY`, `Europe/Istanbul` seç.
4. **Örnek CSV ile akışı dene** veya **CSV dosyamı seç** düğmesini kullan.
   `database/imports/sample-store-sales.csv` açıkça kurgu bir örnektir.
5. Önizlemede satırları, iadeyi, hariç tutulan durumları ve net tutarı kontrol et.
   Kurgu örnekte brüt **1220**, iade **50**, net **1170**, ödenmiş sipariş **5**,
   bilinen müşteri **2** olmalıdır. Bunlar gerçek mağaza satışları değildir.
6. Tam geçmiş dosyası onayını işaretle, **Onayla ve raporları oluştur** düğmesine bas.
   Genel bakış, ürünler ve müşteriler artık seçili mağazanı gösterir.
7. Hatalı CSV ile dene: hiçbir satır yayımlanmaz; satır/alan bazlı hataları düzelt.
   Aynı dosyanın tekrarı satış eklemez. Başka hesap kendi mağaza listesini görür.

Telefon hesabı HTTP/LAN adresine parola göndermez. Fiziksel telefondaki özel hesap
akışı için geçerli sertifikalı bir HTTPS API gerekir; adres build sırasında
`EXPO_PUBLIC_STORE_API_URL` ile verilir. Bu değişken herkese açık bir adres içindir;
parola, davet kodu veya özel anahtar koyma. UCI demo modu internet/API olmadan da
incelenebilir. Bu çalışma APK/IPA imzalama veya sunucu yayını yapmaz.

## CSV Contract

UTF-8, comma delimiter, RFC-style quoting, exact header order, no extra columns.
Farklı başlık ve sütun sıraları için yeni eşleme akışını kullan. Sabit şablon uç noktası bu katı sözleşmeyi korur.
Maximum 2 MiB, 10,000 data rows, and 1,826 days between first/last timestamps.

| Column | Rule |
| --- | --- |
| `order_number` | Required stable order reference, max 80 characters |
| `line_number` | Positive integer; unique together with order number |
| `ordered_at` | ISO timestamp with explicit offset, e.g. `2026-01-10T14:30:00+03:00` |
| `customer_code` | Optional pseudonymous reference, max 80; omit names/emails/addresses |
| `sku` | Required product code, max 80 |
| `product_name` | Required plain text, max 200 |
| `quantity` | Integer 1–100000 |
| `unit_price` | Nonnegative amount, dot decimal separator, max two decimals |
| `discount_amount` | Whole-line discount; cannot exceed quantity × unit price |
| `status` | `paid`, `pending` or `cancelled`; consistent across an order |
| `refund_amount` | Whole-line financial refund; paid lines only, at most discounted gross |

Individual monetary inputs are capped at 1,000,000. The file's total paid gross is
capped at 1,000,000,000,000 so the mobile display retains minor-unit precision within
JavaScript's number range. Order timestamp/customer/status must agree across its
lines. Duplicate order/line keys reject the entire file.
Blank customer codes remain in revenue and are excluded from customer/cohort counts.
Zero-price paid sales are valid. File names, MIME types and extensions are not trusted
as proof of content; the server strictly decodes and parses the body.

A file is a **complete snapshot**, not an incremental batch. Confirmation replaces
the active snapshot; earlier published versions remain stored until store deletion.
Beta quotas: three stores/account, twenty published versions/store. A preview is
memory-only, per-account, expires after 15 minutes and may be evicted/restarted;
re-upload if it expires. Creating a new preview replaces the account's old preview.
If the active version changed, confirmation returns `409` and requires a new preview.
Confirm retry is idempotent. The store delete action removes its imports and lines.

Gross = paid quantity × unit price − line discounts. Net = gross − refunds. Pending
and cancelled lines are retained but excluded. Refunds are attributed back to the
original order day; this is net sales for the order period, not refund-date cash flow
or profit. Returned units are unknown and never fabricated from refund money.
Currency is fixed per store; no conversion or cross-store summation is performed.
Timestamps normalize to UTC in storage and group by the chosen store timezone.
Reports stop at the last day present in the file; later days are not invented.

Customer recency is measured at the selected period's exclusive end, not today.
Frequency counts distinct paid orders. Existing transparent grouping rules are used:
at risk >90 days; loyal ≥3 orders and ≤60 days; new one order and ≤30 days; else active.
Cohorts use the first paid order across the uploaded history, show at most the latest
six cohorts and six offsets, and retain null for unobserved future months. A final
month can be partial. Product/customer lists are the top 100 by net sales, with stable
code ordering for ties. Country/category data is not inferred from the CSV.

## Architecture and Trust Boundaries

- **Application**: store/import contracts, orchestration and pure report calculations.
- **Infrastructure**: Dapper/Npgsql stores, bounded memory previews, CsvHelper parser,
  and an isolated EF Core context only for ASP.NET Core Identity persistence.
- **API**: request limits, transport, authentication, CSRF, rate limits and responses.
- **Mobile**: account/store/upload state and reusable report UI; no SQL or money rules.

DbUp remains the single schema owner. Migration 0006 contains generated Identity
tables under `accounts` and owned business tables under `commerce`. There is no
startup `EnsureCreated` or runtime EF migration. Existing `analytics` (TRY reference)
and public `retail` (GBP UCI) data are not import targets.

Owner IDs come exclusively from authenticated claims. Every store query includes
owner ID; all three commerce tables additionally use FORCE RLS and composite owner
foreign keys. Connections set `app.user_id` **inside a transaction with SET LOCAL**,
so it cannot survive return to the pool. Imports use parameterized batched inserts
because PostgreSQL COPY into an RLS-protected table is not supported. Store locking,
version checks and publication share one transaction; cancellation rolls it back.

Identity handles PBKDF2 password hashing (220,000 iterations), lockout, claims and
protected opaque tokens. Browser sessions use HttpOnly/SameSite Strict cookies and
identity-bound antiforgery headers for mutations, including cookie login. Native
sessions use Expo SecureStore and one in-flight refresh; no browser localStorage is
used. Each refresh token is redeemed once using only its SHA-256 digest in SQL.
Every private request validates the security stamp, so logout invalidates existing
tokens across devices. If logout cannot reach the server, native credentials still
clear but server revocation has not been confirmed. A browser cannot erase its
HttpOnly cookie itself; its screen retains the session and offers a logout retry
until the server confirms logout.

Account writes are limited to eight/minute/IP, uploads five/minute/user and ordinary
store reads/writes 120/minute/user. Responses use `no-store`; technical exceptions,
credentials, tokens and CSV contents are not deliberately exposed in responses/logs.
Uploaded source files are not saved to disk. The mobile picker removes its cache
copy after upload and never deletes the user's original file.

## Hosting Gate — Required Before Remote Private Beta

Use a dedicated non-owner runtime database role; migration credentials are separate.
Grant DML using `database/setup/0004_store_runtime_permissions.sql` after provisioning
its LOGIN/password securely. The role must have no superuser, BYPASSRLS, CREATEDB,
CREATEROLE, privileged membership or ownership of private tables/schemas. Startup
rejects these privileges outside Development/Testing.

Outside local development, configure all of:

- `StoreAccounts__Enabled=true`
- `StoreAccounts__InviteCode`: random secret of at least 32 characters; never commit it
- `StoreAccounts__KeyRingPath`: persistent directory outside source/web roots
- `StoreAccounts__KeyCertificatePath` and `StoreAccounts__KeyCertificatePassword`:
  certificate protecting persisted Data Protection keys, supplied through secrets
- `StoreAccounts__AllowedOrigins__0`: exact HTTPS web app origin; no wildcard
- `ConnectionStrings__AnalyticsDb`: the separate runtime role

Serve Kestrel over valid HTTPS. Forwarded headers are deliberately not trusted by
this implementation. TLS-terminating proxies need an explicitly reviewed known-proxy
configuration before use; do not trust arbitrary `X-Forwarded-Proto`. Private account
requests over remote HTTP are rejected. Public legacy TRY endpoints are not mapped
when the store beta is enabled outside Development/Testing; the labelled UCI archive
and minimal health endpoints remain public.

This beta uses a single API instance for ephemeral previews and local rate limits.
Email verification and recovery are implemented in issue #55; see
[account email setup](account-email.md). Before public registration, add account deletion/support,
abuse monitoring, distributed limits/previews for multiple instances, retention/
backup recovery operations and real-device accessibility/touch verification. Production
invite-only registration is intentional; do not present this as a finished public SaaS.

## Verification

Existing unit/integration suites include parser/financial checks, cross-account
read/import/confirm/delete denial, invalid-file atomicity, idempotent confirmation,
stale/expired previews, cookie CSRF including forged bearer headers, refresh replay,
logout revocation, HTTPS enforcement and direct database RLS denial with a NOLOGIN
role. The isolated test database administrator needs CREATEROLE for that RLS test;
the application runtime role must not have it.

```powershell
dotnet test tests/ECommerceAnalytics.UnitTests -c Release
dotnet test tests/ECommerceAnalytics.IntegrationTests -c Release
cd mobile/ECommerceAnalytics.Mobile
npm run typecheck
npm test
npm run export:web
```

Prepare the test database first using the existing `scripts/verify-project.ps1` flow.
Local captured email delivery is tested. No physical-device test, live provider email
delivery, hosted deployment, store-platform connector,
security audit or signed mobile binary is claimed by these automated checks.

Design references: [ASP.NET Core Identity](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity-api-authorization?view=aspnetcore-10.0),
[OWASP file uploads](https://cheatsheetseries.owasp.org/cheatsheets/File_Upload_Cheat_Sheet.html),
[OWASP tenant isolation](https://cheatsheetseries.owasp.org/cheatsheets/Multi_Tenant_Security_Cheat_Sheet.html),
[Expo SecureStore](https://docs.expo.dev/versions/v58.0.0/sdk/securestore/).
