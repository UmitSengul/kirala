# Paket P6-C2 — Availability gRPC servis kimliği (Booking → Availability)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0010-service-identity.md` §C (AC-29…AC-34, rev 2).
> Plan: `specs/plans/0010-plan.md` (D-P6C-13…D-P6C-17). **P6-C1 merge edilmiş olmalı** (main `p6c1`).
> Yeni NuGet **yok**.

## 1. Rol ve kapsam
- **Görev:** Availability gRPC uçlarını `aud=availability-api` + rol `service` ile korumak; Booking'in gRPC
  kanalına token eklemek; Keycloak `booking-availability` istemcisi; testler.
- **Yazma izni:** `src/Services/Availability/**`, `src/Services/Booking/**` (yalnız gRPC kanalı/token
  istemcisi dosyaları), `src/Shared/Kirala.Auth/**` (yalnız gerekiyorsa), `tests/Availability.Tests/**`,
  `tests/Booking.Tests/**` (yalnız kanal kuran testler + yeni testler), `scripts/keycloak-smoke.sh`,
  `deploy/compose/compose.yaml`, `deploy/compose/.env.example`, `infra/keycloak/realm-kirala.json`.
- **Yazma YASAK:** `docs/`, `specs/`, frontend, Payment, Catalog, Search.
- **Okuma:** `AGENTS.md`, `docs/conventions.md`, `docs/testing.md`, spec/plan 0010, `docs/contracts/availability.proto`,
  `src/Services/Availability/Availability.Api/{Program.cs,Grpc/AvailabilityGrpcService.cs,Grpc/DeadlineInterceptor.cs}`,
  `src/Services/Booking/Booking.Api/{Program.cs,Booking/Clients/AvailabilityGrpcGateway.cs,Auth/Client/*}`,
  `tests/Availability.Tests/Infrastructure/AvailabilityApiFactory.cs`, `tests/Availability.Tests/GrpcSurfaceTests.cs`,
  `tests/Booking.Tests/BookingIntegrationTests.cs` (AC-15), `scripts/keycloak-smoke.sh`, `deploy/compose/compose.yaml`.

## 2. Deliverable

### 2.1 Availability
- `Program.cs`: `AddKiralaAuth(o => o.AddPolicy(AuthPolicies.Service, p => p.RequireAuthenticatedUser()
  .RequireAssertion(c => AuthClaims.HasRole(c.User, AuthRoles.Service)
                        && AuthClaims.HasAudience(c.User, availabilityAudience))))`
  (`availabilityAudience = configuration["Auth:Audience"] ?? "availability-api"`).
  **JwtBearer audience doğrulaması politikaya taşınır** (P6-C1'deki gibi: `PostConfigure<JwtBearerOptions>`
  ile `ValidateAudience=false`), aksi halde kullanıcı token'ı `Unauthenticated` olur; AC-31 `PermissionDenied` ister.
- `AuthSetup.ValidateConfiguration`; `app.UseAuthentication(); app.UseAuthorization();` (health'ten **önce**,
  ama `/health` `.AllowAnonymous()`).
- `app.MapGrpcService<AvailabilityGrpcService>().RequireAuthorization(AuthPolicies.Service)`.
- `appsettings.json`: `Auth:Issuer=http://10.200.0.2:8081/realms/kirala`, `Auth:Audience=availability-api`.
- `DeadlineInterceptor` **değişmez**; auth ile sırası: kimlik doğrulama → deadline davranışı.

### 2.2 Booking (giden)
- `Program.cs`: gRPC kanalı
  `GrpcChannel.ForAddress(address, new GrpcChannelOptions { Credentials = ChannelCredentials.Create(
   ChannelCredentials.Insecure, CallCredentials.FromInterceptor(async (context, metadata) =>
   metadata.Add("authorization", "Bearer " + await provider.GetTokenAsync("Availability", context.CancellationToken)))) })`.
  Kanal singleton kalır; `IServiceTokenProvider` zaten kayıtlı (P6-C1).
- `Auth:ServiceClients:Availability` (ClientId/Target/TokenUrl) — P6-C1'deki `ServiceClientOptions` kullanılır.
  Startup doğrulaması: kanal kurulurken değil, ilk token isteğinde (mevcut `auth.service_client_missing`).
- **Token yoksa** gRPC çağrısı `Unauthenticated` alır → `AvailabilityGrpcGateway` bunu mevcut eşlemeyle
  `Unavailable`'a çevirir (davranış değişmez); log'da `availability.unavailable` (mevcut) korunur.

### 2.3 Keycloak + compose
- `infra/keycloak/realm-kirala.json`: `booking-availability` istemcisi (`booking-payment` ile aynı şema:
  confidential, service account, standart/direct flow kapalı, audience mapper `availability-api`; secret alanı yok).
- `scripts/keycloak-smoke.sh`: `booking-payment` bloğunu **fonksiyona** çıkar — `ensure_service_client <clientId> <audience>`
  — iki istemci için çağır (`booking-payment`/`payment-api`, `booking-availability`/`availability-api`).
  Secret'lar: `KEYCLOAK_BOOKING_PAYMENT_SECRET`, `KEYCLOAK_BOOKING_AVAILABILITY_SECRET` (verilmezse mevcut korunur).
  Her istemci için client_credentials token'ında `aud` ve `service` rolü doğrulanır. Secret ekrana yazılmaz.
- `deploy/compose/compose.yaml`:
  - `availability`: `Auth__Issuers__0` (iç), `Auth__Issuers__1` (dış), `Auth__Audience=availability-api`.
  - `booking`: `Auth__ServiceClients__Availability__ClientId=booking-availability`,
    `...__ClientSecret=${KEYCLOAK_BOOKING_AVAILABILITY_SECRET:-change_me_service}`,
    `...__TokenUrl=http://keycloak:8081/realms/kirala/protocol/openid-connect/token`.
- `deploy/compose/.env.example`: `KEYCLOAK_BOOKING_AVAILABILITY_SECRET=change_me_service`.

### 2.4 Testler
- `tests/Availability.Tests/Infrastructure/ServiceTokenChannel.cs`: `Create(factory, string? token)` →
  kanal + (token verilirse) `CallCredentials` ile `authorization` metadata.
- `GrpcSurfaceTests`: kanalı bu yardımcıyla kur (token = `TestServiceTokens.Create(...)`); **test gövdeleri değişmez**.
- `AvailabilityAuthTests.cs` (yeni): AC-29 health anonim 200 + tokensız gRPC `Unauthenticated`; AC-30 servis
  token'ı ile CheckAvailability/CreateHold; AC-31 kullanıcı token'ı (`aud=kirala-api`) `PermissionDenied`;
  AC-32 expired/yanlış imza `Unauthenticated` + iş kuralı çalışmadı (DB'de hold yok).
- `tests/Booking.Tests`: AC-15 testindeki kanal auth'lu yardımcıya geçer; yeni
  `AvailabilityTokenTests.AC_33_gRPC_metadata_bearer` (TestServer handler'da `authorization` başlığını gözlemler).
- Test infra: `AvailabilityApiFactory`'ye `Auth:Issuer`, `Auth:Audience=availability-api`,
  `Auth:TestSigningKeyPem` (yalnız Development/Testing) eklenir; `TestServiceTokens` Payment.Tests'teki
  yardımcının Availability'ye uyarlanmış kopyası (`tests/Availability.Tests/Infrastructure/TestServiceTokens.cs`).

## 3. AC ↔ kanıt
| AC | Test / kanıt |
|---|---|
| AC-29 | `AvailabilityAuthTests.Health_anonim_200`, `..._Tokensiz_gRPC_unauthenticated` |
| AC-30 | `..._Servis_tokeni_mutlu_yol` |
| AC-31 | `..._Kullanici_tokeni_permission_denied` |
| AC-32 | `..._Suresi_gecmis_unauthenticated`, `..._Yanlis_imza_unauthenticated` |
| AC-33 | `AvailabilityTokenTests.AC_33_gRPC_metadata_bearer` |
| AC-34 | canlı `booking-smoke` + tokensız gRPC kanıtı (lead) |

## 4. Kapılar
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home
export NUGET_PACKAGES=/home/umit/Belgeler/deepseek-harness/default-workspace/kirala/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
export KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/'
export KIRALA_TEST_MONGO='mongodb://10.200.0.2:27017'
dotnet build Kirala.slnx
dotnet test Kirala.slnx
bash -n scripts/keycloak-smoke.sh
python3 -c "import yaml;yaml.safe_load(open('deploy/compose/compose.yaml'))"
jq empty infra/keycloak/realm-kirala.json
```
Beklenen: toplam **≥292** (Availability ≥63, Booking ≥102), 0 kırmızı, 0 skip; mevcut 285 korunur.

## 5. Durma koşulları (Kural 0)
- `MapGrpcService` üzerinde `RequireAuthorization` desteklenmiyorsa veya gRPC auth durum kodu beklenenden
  farklıysa (401/Unauthenticated vs PermissionDenied) **dur, ölçümü raporla**.
- Kullanıcı token'ının `PermissionDenied` alması için audience'ı politikaya taşımak gerekiyorsa (C1'deki desen)
  uygula; başka bir yol gerekiyorsa **dur, sor**.
- Availability testlerinde kanal kurulumu 1'den fazla dosyada değişiyorsa **dur, raporla** (beklenen: 1 + AC-15).
- Kapsam dışı (yeni uç/alan/bağımlılık) gerekiyorsa **dur, sor**.

## 6. Rapor
Build/test sayıları, AC↔test tablosu, `git diff --stat main...HEAD`, `git log --oneline main..HEAD`,
mutasyon önerisi (`RequireAuthorization` kaldır → AC-29; audience assertion kaldır → AC-31),
lead'in koşacağı canlı komutlar. Token/secret yazma.
