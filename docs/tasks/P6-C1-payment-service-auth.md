# Paket P6-C1 — Payment servis kimliği (Booking → Payment)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0010-service-identity.md` §A/§B/§C (AC-19…AC-28).
> Plan: `specs/plans/0010-plan.md` (D-P6C-1…D-P6C-12). **P6-B merge edilmiş olmalı** (main `p6b`).
> Yeni NuGet **yok**; OIDC/token akışı elle yazılır (`HttpClient` + `System.Text.Json`).

## 1. Rol ve kapsam
- **Rol:** Backend developer (güvenlik).
- **Görev:** (a) ortak `Kirala.Auth` kütüphanesi, (b) Payment'ta JWT doğrulama (aud `payment-api`, rol
  `service`), (c) Booking'de client-credentials token istemcisi + `DelegatingHandler`, (d) Keycloak
  `booking-payment` istemcisi + `service` rolü (idempotent), (e) `payment-smoke` token'lı, (f) testler.
- **Yazma izni:** `src/Shared/Kirala.Auth/**`, `src/Services/Payment/**`, `src/Services/Booking/**`,
  `tests/Payment.Tests/**`, `tests/Booking.Tests/**` (yalnız aşağıda listelenen dosyalar),
  `scripts/payment-smoke.sh`, `scripts/keycloak-smoke.sh`, `deploy/compose/compose.yaml`,
  `.env.example`, `infra/keycloak/realm-kirala.json` (yalnız yeni istemci), `Kirala.slnx` (yeni proje).
- **Yazma YASAK:** `docs/`, `specs/`, frontend, nginx, Catalog, Availability, Search.
- **Okuma:** `AGENTS.md`, `docs/conventions.md`, `docs/testing.md`, `docs/security.md`, spec/plan 0010,
  `docs/contracts/payment.yaml`, `src/Services/Booking/Booking.Api/Auth/*`, `tests/Booking.Tests/Infrastructure/{TestTokens,TestAuth,BookingApiFactoryPaymentExtensions}.cs`,
  `scripts/{keycloak-smoke,payment-smoke,booking-smoke}.sh`, `deploy/compose/compose.yaml`.

## 2. Deliverable

### 2.1 `src/Shared/Kirala.Auth` (yeni sınıf kütüphanesi)
`net10.0`, `FrameworkReference Microsoft.AspNetCore.App`, `ProjectReference` yok, NuGet yok.
Booking'den **taşınacak** (kod aynı, namespace `Kirala.Auth`):
- `AuthOptions.cs` (AYNEN; `SectionName="Auth"`, `Issuers`, `Issuer`, `Audience`, `TestSigningKeyPem`,
  `Read(...)` doğrulamaları korunur),
- `AuthSetup.cs` → `AddKiralaAuth(this IServiceCollection, Action<AuthorizationOptions>? policies = null)`
  + `ValidateConfiguration(...)`; JwtBearer ayarları AYNEN (MapInboundClaims=false, ClockSkew=Zero,
  AutomaticRefreshInterval=5m, test anahtarı yalnız Development/Testing),
- `AuthClaims.cs`, `AuthErrors.cs`,
- `AuthEvents.cs` + `AuthProblem.cs`: `Results.Problem(statusCode, title: code, extensions:{code,traceId})`
  ile Booking'in bugünkü gövdesiyle **birebir** aynı çıktı (401/403, `WWW-Authenticate: Bearer`).
Ek olarak: `AuthPolicies` (`Customer="customer"`, `Service="service"`), `AuthRoles` (`Customer`, `Service`),
`AuthClaims.HasRole(user, role)` (mevcut dizi/boşluklu JSON biçimlerini destekler).
Booking'de `src/Services/Booking/Booking.Api/Auth/` klasörü **silinir**; `Program.cs`,
`Booking/Problems.cs`, `Booking/BookingEndpoints.cs` ve iki test dosyası `using Kirala.Auth;` olur.
`Problems.StatusFor` auth kodlarını **hâlâ** eşler (davranış aynı).

### 2.2 Booking — token edinimi (yeni dosyalar `src/Services/Booking/Booking.Api/Auth/` veya `Auth/Client/`)
- `ServiceClientOptions` (`Auth:ServiceClients:<Name>`: `ClientId`, `ClientSecret`, `TokenUrl`,
  `Scope` boş olabilir). `Read` sırasında eksik alan → startup hatası (yalnız `Payments:Mode=real` iken).
- `IServiceTokenProvider { Task<string> GetTokenAsync(string clientName, CancellationToken) }`.
- `KeycloakServiceTokenProvider`: `HttpClient` (named, timeout 2 sn) ile
  `grant_type=client_credentials&client_id&client_secret[&scope]`; cevabı `expires_in` ile cache'ler;
  yenileme **exp - 60 sn**; `SemaphoreSlim` tek uçuş; hata cache'lenmez; `TimeProvider` kullanır;
  token/secret **loglanmaz**. Hata → `ServiceTokenUnavailableException : HttpRequestException`.
- `ServiceTokenHandler : DelegatingHandler`: her istekte `Authorization: Bearer <token>` ekler (varsa üzerine yazmaz).
- `Program.cs`: `AddHttpClient<IPaymentGateway, PaymentHttpClient>(name, ...).AddHttpMessageHandler(sp => new ServiceTokenHandler(...))`;
  `AddSingleton<IServiceTokenProvider, KeycloakServiceTokenProvider>`; `AddHttpClient(KeycloakServiceTokenProvider.HttpClientName)`.
  **Mevcut 5 sn Timeout ve BaseAddress korunur.**
- `PaymentHttpClient`: `ServiceTokenUnavailableException`'ı ayrı yakalar → `PaymentOutcome.Unavailable()`
  + `logger.LogWarning("auth.token_unavailable ...")` (mevcut `payment.unavailable` sözleşmesi değişmez).
- `appsettings.json`: `Auth:ServiceClients:Payment` örneği (dev değerleri; secret **yok**, boş bırakılır).

### 2.3 Payment — gelen doğrulama
- `Program.cs`: `AddKiralaAuth(o => o.AddPolicy(AuthPolicies.Service, p => p.RequireAuthenticatedUser()
  .RequireAssertion(c => AuthClaims.HasRole(c.User, AuthRoles.Service))))`;
  `AuthSetup.ValidateConfiguration(...)`; `app.UseAuthentication(); app.UseAuthorization();`
- `Payments/PaymentEndpoints.cs`: `/health` **anonim**; 5 iş ucu `.RequireAuthorization(AuthPolicies.Service)`
  (route group ile). Sıra: **auth → simulation → idempotency → gövde → iş kuralı** (middleware zaten önce).
- `appsettings.json`: `Auth:Issuer=http://10.200.0.2:8081/realms/kirala`, `Auth:Audience=payment-api`.
- `Problems.StatusFor`: `AuthErrors.Unauthenticated/InvalidToken/InvalidPrincipal → 401`,
  `AuthErrors.Forbidden → 403` (kod eşlemesi; mevcut kodlara dokunma).

### 2.4 Testler
**Payment.Tests** (`tests/Payment.Tests/`):
- `Infrastructure/TestServiceTokens.cs`: RSA 2048, `PublicKeyPem`, `Create(subject, params roles)` →
  `aud=payment-api`, rol `service`, 5 dk; `CreateExpired`, `CreateWithBadSignature`, `CreateWithAudience("kirala-api")`.
- `PaymentApiFactory`: ctor `bool anonymous = false`; `ConfigureWebHost`'a
  `Auth:Issuer`, `Auth:Audience=payment-api`, `Auth:TestSigningKeyPem`; `CreateDefaultClient`
  override'ı anonymous değilse `X-Test-Auth` handler'ı ekleyip `Authorization: Bearer <mint>` koyar.
  `CreateClient()` imzası değişmez → 21 çağrı yeri aynı kalır.
- `PaymentAuthTests.cs` (yeni): AC-19 health anonim 200; AC-20 beş uç tokensız 401 + `WWW-Authenticate`;
  AC-21 servis token'ı ile authorize 201 / capture 200; AC-22 kullanıcı token'ı 403 + DB'de kayıt yok;
  AC-23 expired → `auth.invalid_token`, yanlış imza → `auth.invalid_token`.
**Booking.Tests** (`tests/Booking.Tests/`):
- `Infrastructure/BookingApiFactoryPaymentExtensions.WithRealPayment`: `services.RemoveAll<IServiceTokenProvider>()`
  + `AddSingleton<IServiceTokenProvider>(stub: "test-token")`.
- `ServiceTokenTests.cs` (yeni): AC-24 giden istekte `Authorization: Bearer <stub token>`; AC-25 cache/refresh/
  tek uçuş (fake `TimeProvider` + sahte token endpoint handler); AC-26 token endpoint 500 → 503
  `payment.unavailable` + log `auth.token_unavailable`.
- Mevcut testlerde yalnız `using`/DI değişikliği; **test silme/skip yok**.

### 2.5 Keycloak + compose + smoke
- `infra/keycloak/realm-kirala.json`: `booking-payment` istemcisi (confidential, `serviceAccountsEnabled`,
  standard flow kapalı; audience mapper `payment-api`; secret alanı **yok**).
- `scripts/keycloak-smoke.sh`: `service` realm rolünü ve `booking-payment` istemcisini **idempotent**
  uygular (yoksa POST); secret'ı `KEYCLOAK_BOOKING_PAYMENT_SECRET` env'inden sıfırlar (verilmezse
  mevcut secret korunur + uyarı); service account'a `service` rolünü ekler; sonunda client_credentials
  ile token alıp `aud ⊇ payment-api` ve `roles ⊇ service` doğrular. Secret **ekrana yazılmaz**.
- `deploy/compose/compose.yaml`:
  - `payment`: `Auth__Issuers__0=http://keycloak:8081/realms/kirala`,
    `Auth__Issuers__1=http://10.200.0.2:8081/realms/kirala`, `Auth__Audience=payment-api`,
    `KEYCLOAK_BOOKING_PAYMENT_SECRET`'a bağımlılık yok (yalnız doğrulama).
  - `booking`: `Auth__ServiceClients__Payment__ClientId=booking-payment`,
    `Auth__ServiceClients__Payment__ClientSecret=${KEYCLOAK_BOOKING_PAYMENT_SECRET:-change_me_service}`,
    `Auth__ServiceClients__Payment__TokenUrl=http://keycloak:8081/realms/kirala/protocol/openid-connect/token`.
- `.env.example`: `KEYCLOAK_BOOKING_PAYMENT_SECRET=change_me_service` (yer tutucu).
- `scripts/payment-smoke.sh`: admin API'den `booking-payment` secret'ını okur, client_credentials token
  alır; tüm çağrılara `Authorization` ekler; başta **tokensız 401** doğrular; akış aynı kalır.

## 3. AC ↔ kanıt
| AC | Test |
|---|---|
| AC-19 | `PaymentAuthTests.Health_anonim_200` |
| AC-20 | `PaymentAuthTests.{Authorize,Capture,Void,Refund,Get}_tokensiz_401` |
| AC-21 | `PaymentAuthTests.Servis_tokeni_mutlu_yol_201_200` |
| AC-22 | `PaymentAuthTests.Kullanici_tokeni_403_ve_kayit_yok` |
| AC-23 | `PaymentAuthTests.Suresi_gecmis_invalid_token`, `..._yanlis_imza_invalid_token` |
| AC-24 | `ServiceTokenTests.Payment_isteginde_bearer_basligi` |
| AC-25 | `ServiceTokenTests.Cache_tek_fetch`, `..._exp_minus_60_yenile`, `..._eszamanli_tek_ucus` |
| AC-26 | `ServiceTokenTests.Token_hatasi_payment_unavailable_503` |
| AC-27 | `payment-smoke.sh` + `booking-smoke.sh` (desktop, lead) |
| AC-28 | `grep -riE 'client_secret|clientsecret' src deploy scripts infra` (yalnız env adları) |

## 4. Kapılar
```bash
cd /path/to/worktree
DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=<main>/.nuget-packages \
  dotnet build Kirala.slnx          # 0 uyarı/0 hata beklenir (mevcut uyarı politikası)
DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=<main>/.nuget-packages \
KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me' \
KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/' \
KIRALA_TEST_MONGO='mongodb://10.200.0.2:27017' \
  dotnet test Kirala.slnx           # ≥274, 0 kırmızı
bash -n scripts/payment-smoke.sh scripts/keycloak-smoke.sh
python3 -c "import yaml;yaml.safe_load(open('deploy/compose/compose.yaml'))"
jq empty infra/keycloak/realm-kirala.json
```
Canlı (desktop, lead): `keycloak-smoke` → `payment-smoke` → `booking-smoke`.
**Not:** `Auth__Issuers__0` iç adres, `__1` dış adres; `iss` dış adrestir (INC-46/47).

## 5. Durma koşulları (Kural 0)
- Keycloak istemci/rol oluşturma admin API'de beklenenden farklı davranırsa (ör. audience mapper
  eklenemiyor) **dur, sor** — realm elle değiştirilmez.
- `Kirala.Auth` taşıması 3'ten fazla test sınıfını mekanik olmayan değişikliğe zorlarsa **dur, raporla**.
- Payment testlerinde auth'u "kapatma" (bypass) dışında bir çözüm gerekiyorsa **dur, sor**.
- Booking `Payment:Mode=real` testleri için stub dışında Keycloak'a çıkma ihtiyacı doğarsa **dur, sor**.
- Spec'te olmayan bir uç/alan/bağımlılık gerekiyorsa **dur, sor**.

## 6. Rapor
§3 tablosu + build/test çıktısı + `git diff --stat` + AC↔test eşlemesi + mutasyon önerisi
(`RequireAuthorization` kaldır → AC-20; audience kontrolü kaldır → AC-22; cache kaldır → AC-25) +
`git log --oneline` (branch `feature/0010-payment-service-auth`).
