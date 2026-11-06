# Account Email Verification and Password Recovery

Issue #55 extends the private store beta. Sign-in now requires a confirmed email.
Account operations live in Application, Identity/outbox/SMTP adapters in
Infrastructure, and HTTP/worker hosting in API. The mobile account screens and
trusted-link parser are separate from the store/import workspace.

## Windows development walkthrough

Stop existing API/Expo terminals with Ctrl+C, then from the repository root:

```powershell
git fetch origin
git switch feat/account-email-recovery
git pull --ff-only origin feat/account-email-recovery
docker compose up -d --wait postgres
. .\scripts\set-local-dev-connection.ps1
.\scripts\run-store-beta.ps1
```

The helper starts Mailpit 1.33.0 on loopback, applies/checks migrations, and starts
the API. For this process it overrides SMTP settings to the local capture inbox
and restores previous environment values when it exits. It does not relay email
to external recipients. Only the development database and local PostgreSQL host
are accepted. The inbox is **http://localhost:8025**.

In a second PowerShell terminal from the repository root:

```powershell
cd mobile/ECommerceAnalytics.Mobile
npm ci
$env:EXPO_PUBLIC_STORE_API_URL = "http://localhost:5156"
$env:EXPO_PUBLIC_ACCOUNT_WEB_URL = "http://localhost:8081"
npx expo start --web --localhost --port 8081
```

1. Open **Mağazam → Hesap oluştur**, using a test address such as `owner@example.test`.
2. Open the local inbox, select the confirmation message and open its link.
3. Explicitly press **E-postamı doğrula**. Opening a link alone makes no change.
4. Return to the application and log in, then use the existing store/CSV flow.
5. Use **Parolamı unuttum**, read the reset message in the same inbox, enter a new
   password twice and confirm. The previous password and sessions no longer work.
6. Reusing the same confirmation/reset link shows a generic invalid/expired message.
7. An address that is unknown or ineligible receives the same accepted request
   response; no account list or token is returned in API responses.

The inbox captures confirmation, recovery and password-changed notifications.
If needed, paste the whole trusted email link into **E-postadaki bağlantıyı bu
uygulamada aç**. Links normally open the shared web screen. Native universal-link
association needs the real domain and signed app and is not configured here.
Physical phone account use still requires the existing HTTPS API setup.

To stop only the local capture mailbox:

```powershell
docker compose -f compose.email.yaml down
```

Mailpit is development infrastructure, loopback-bound and without external relay
configuration. It is not a production email provider. Its UI holds test messages;
do not put real customer secrets or data into this development inbox.

## Existing beta accounts

Migration 0007 adds only the email outbox. Existing accounts are **not** automatically
confirmed and their store IDs/data are unchanged. They must request a confirmation
email and prove control of the registered address before signing in. Old unconfirmed
sessions are rejected. No migration changes password hashes or fabricates verification.

After reset/revocation, a stale browser cookie is treated as anonymous on public
login/recovery/CSRF routes and is cleared. Protected store routes still return 401.
This allows a fresh login without asking the user to clear cookies manually.

## HTTP contract

| Method and endpoint | Behavior |
| --- | --- |
| POST `/api/account/register` | Validate input/invite; atomically create user and queue confirmation; generic 202 including duplicate registration |
| POST `/api/account/resend-confirmation` | Generic 202; queue only an eligible unconfirmed account |
| POST `/api/account/forgot-password` | Generic 202; queue only an eligible confirmed account |
| POST `/api/account/confirm-email` | Consume `userId`/`code` once; 200 or generic 400 |
| POST `/api/account/reset-password` | Consume `userId`/`code`/`newPassword`; 200 or generic 400; never auto-login |

JSON is bounded by the existing 16 KiB limit. Passwords are 12–128 characters.
Request-email routes have a four/minute/IP limit and a 200 ms minimum response
floor; this reduces obvious timing differences but is not a proof of perfectly
constant network timing. Recipient limits persist in PostgreSQL: one link per
minute and ten per day **per action kind**. Browser-origin/cookie mutations retain
antiforgery validation. Existing identity/password operations retain their rate limits.

## Tokens, transactions and delivery

Identity Data Protection providers are separate for confirmation (24 hours) and
recovery (30 minutes). Tokens are bound to purpose, user and security stamp. Codes
are base64url representations, not a custom cryptographic token implementation.
Confirmation rotates the stamp; password reset uses Identity's password/stamp update.
User-row locks serialize simultaneous consumption, so only one transaction succeeds.
Reset also clears lockout failures and atomically queues a security notification.

Registration/password changes and email enqueue share the **same database
transaction** through the Identity context. An enqueue failure rolls back the account
change. SMTP happens later, outside that transaction.

Outbox payloads (including recipients and links) are protected with Data Protection;
they are not stored as plaintext email bodies. Workers atomically claim rows with
`FOR UPDATE SKIP LOCKED`, a two-minute lease and a unique lease ID. Several API
instances can dispatch safely. There are at most eight attempts, exponential retry
delay capped at five minutes, and expiry/dead-letter states. SMTP has a 30-second
deadline. Payloads clear after successful delivery, expiry or terminal failure;
terminal metadata is removed after seven days. Normal shutdown leaves a lease to
expire for retry rather than losing the message.

Delivery is **at least once**: a crash after SMTP accepts a message but before the
database records success can deliver it again. Stable Message-ID values and single-use
links make such retries safe; this is not an exactly-once SMTP guarantee. Logs contain
message IDs, attempt counts and bounded error types, not full SMTP exceptions,
addresses, passwords, bodies or codes. The `Commerce.AccountMail` meter records
delivery outcomes without recipient labels.

The API only accepts account action secrets by POST. The configured web origin
creates links; request Host headers and caller-supplied return URLs are not used.
Secrets are in URL fragments, which are removed from browser history after parsing.
The link cannot choose a backend API. The client validates origin/path/parameters,
does not automatically consume links, and does not persist action codes or passwords.
Use `Referrer-Policy: no-referrer` and `Cache-Control: no-store` for account HTML at
the web host, and disable email-provider click tracking for these security links.

## Production operator configuration

The existing HTTPS, invite, key-ring certificate, allowed-origin and least-privilege
runtime-role requirements still apply. Run migration 0007 with migration credentials,
then rerun `database/setup/0004_store_runtime_permissions.sql` so runtime/worker roles
can access the new table. Production startup checks the outbox permissions.

Configure through secrets/environment, not tracked settings:

- `AccountMail__LinkBaseUrl`: exact HTTPS web origin, e.g. `https://app.example.com`
- `AccountMail__Host`, `AccountMail__Port`: production SMTP endpoint
- `AccountMail__Tls`: `StartTls` or `SslOnConnect`; certificate validation stays enabled
- `AccountMail__From`: verified sending-domain mailbox
- `AccountMail__Username`, `AccountMail__Password`: provider credentials when required
- `AccountMail__WorkerEnabled=true`
- Client builds: matching `EXPO_PUBLIC_ACCOUNT_WEB_URL` and `EXPO_PUBLIC_STORE_API_URL`

The EXPO_PUBLIC values are public URLs, never credentials. SMTP without TLS is
accepted only on loopback in Development/Testing. Production refuses insecure links,
insecure SMTP, a disabled worker and the development example sender. In Testing the
worker defaults off; tests manually dispatch through an isolated fake transport.
Protect/backup the key ring and its certificate along with PostgreSQL recovery plans.
Configure delivery failure/oldest-pending alerts and verified-domain DNS with the
selected provider before inviting remote users. No real provider account, domain
verification, real customer email or deployment is performed by this change.

## Validation

Tests cover unconfirmed sign-in, single use, expiry/wrong purpose, reset revocation,
generic request responses and cooldowns, transaction rollback, concurrent consumption,
worker lease contention, retries, expiry cleanup and browser-cookie recovery.
Mobile tests cover trusted fragments, no API-origin override, no registration auto-login
and no token persistence during recovery. Physical-device UI interaction is not claimed.

References: [Identity account confirmation/recovery](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/accconfirm?view=aspnetcore-10.0),
[OWASP recovery guidance](https://cheatsheetseries.owasp.org/cheatsheets/Forgot_Password_Cheat_Sheet.html),
[MailKit TLS](https://github.com/jstedfast/MailKit), [Mailpit](https://mailpit.axllent.org/docs/).
