# Paket P6-A — Booking JWT kimliği (`X-Customer-Id` kaldırılır)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0009-auth-bff.md` §A (AC-1…AC-9, AC-18).
> Plan: `specs/plans/0009-plan.md` (D-P6-1…4, D-P6-3, D-P6-6, D-P6-10). **Yeni migration yok.**

## 1. Rol ve kapsam
- **Rol:** Developer (güvenlik dilimi).
- **Görev:** Booking uçlarını Bearer JWT ile koru; kimliği `sub`'dan al; `X-Customer-Id`'yi tamamen kaldır;
  testleri gerçek RS256 test issuer'ına taşı; smoke'u token'lı yap.
- **Yazma izni:** `src/Services/Booking/Booking.Api/**`, `tests/Booking.Tests/**`,
  `scripts/booking-smoke.sh`, `Directory.Packages.props` (yalnız JwtBearer paketi),
  `deploy/compose/compose.yaml` (yalnız `keycloak` servisine `KC_HOSTNAME`, `booking` servisine `Auth__*` = `http://keycloak:8081/realms/kirala`).
- **Yazma YASAK:** `docs/`, `specs/`, diğer servisler, `frontend/`, migration.
- **Okuma:** `AGENTS.md`, `docs/conventions.md`, `docs/testing.md`, spec 0009, plan 0009,
  `docs/contracts/openapi/booking.yaml` (lead güncelledi: `bearerAuth`), P3-A2 paketi, `docs/security.md`.

## 2. Deliverable
1. **JwtBearer yapılandırması** (`Program.cs` + yeni `Auth/AuthOptions.cs`, `Auth/AuthSetup.cs`):
   - `Auth:Issuer` (örn. `http://10.200.0.2:8081/realms/kirala`), `Auth:Audience` (`kirala-api`).
   - RS256, `RequireHttpsMetadata=false`, JWKS otomatik yenileme 5 dk.
   - `Auth:TestSigningKeyPem` yalnız Development/Testing'de kullanılır; **Production'da doluysa startup hatası**.
2. **401/403 problem+json** (`OnChallenge`/`OnForbidden`): `auth.unauthenticated` (token yok),
   `auth.invalid_token` (imza/süre/issuer/audience), `auth.invalid_principal` (`sub` yok/UUID değil),
   `auth.forbidden` (`customer` rolü yok). `WWW-Authenticate: Bearer` korunur. Gövde mevcut
   `Problems`/`ApiProblem` deseniyle aynı (`type`, `title`, `status`, `code`, `traceId`).
3. **`BookingEndpoints`:** `ReadCustomer` ve `CustomerHeader` silinir; `sub` okunur. Üç uç
   `RequireAuthorization()`; `POST` ayrıca `customer` rolü ister (`realm_access.roles` claim'i,
   dizi veya boşluklu string — Keycloak biçimine göre). `GET`/iptal sahiplik filtresiyle (mevcut
   `BookingSagaStore.FindAsync(id, customerId)` yolu korunur).
4. **`appsettings.json`:** `Auth` bölümü (Issuer boş → Development'ta açıklayıcı startup hatası;
   compose/laptop env ile dolar). Compose `booking` servisine `Auth__Issuer` + `Auth__Audience`.
5. **Compose `keycloak`:** `KC_HOSTNAME` **yok** (D-P6-6 rev 3). Compose `booking`:
   `Auth__Issuers__0: http://keycloak:8081/realms/kirala` (JWKS/discovery),
   `Auth__Issuers__1: http://10.200.0.2:8081/realms/kirala` (tarayıcı/smoke token'ları).
6. **Testler** (`tests/Booking.Tests`):
   - `Infrastructure/TestTokens.cs`: tek seferlik RSA 2048 anahtar çifti; `PublicKeyPem`, `Create(sub, roller, süre)`.
   - `BookingApiFactory`: `Auth:Issuer=http://test-issuer`, `Auth:Audience=kirala-api`,
     `Auth:TestSigningKeyPem=TestTokens.PublicKeyPem` ekler.
   - Yeni `AuthTests.cs`: AC-1…AC-8 (aşağıdaki tablo). Sınır değerleri: boş `Bearer `, süresi 1 sn geçmiş,
     `aud=other`, `iss=other`, `sub=abc`, rol yok.
   - **Tüm mevcut HTTP testleri** `X-Customer-Id` yerine `TestTokens.Create(...)` ile `Authorization` gönderir.
     Davranış/iddialar değişmez; yalnız kimlik kaynağı değişir.
7. **`scripts/booking-smoke.sh`:** `kirala-smoke` istemcisiyle token alır (client secret'ı Keycloak admin
   API'sinden okur; `keycloak-smoke.sh` desenini kullanır), `X-Customer-Id` yerine `Authorization: Bearer`.
   Token'suz çağrıda 401 beklentisi eklenir. Env: `KC_URL` (varsayılan `http://10.200.0.2:8081`),
   `KC_ADMIN_PASSWORD`, `KC_USER` (varsayılan `demo@kirala.test`), `KC_USER_PASSWORD` (varsayılan `kirala_dev`).
8. **`X-Customer-Id` hiçbir yerde kalmaz** (`src/` içinde grep boş; docs tarihçesi hariç).

## 3. AC ↔ test (özet)
| AC | Test |
|---|---|
| AC-1 | `AuthTests.AC_1_tokensiz_401` (üç uç + `WWW-Authenticate`) |
| AC-2 | `AuthTests.AC_2_gecersiz_token_401` (imza, süre, issuer, audience) |
| AC-3 | `AuthTests.AC_3_sub_uuid_degil` |
| AC-4 | `AuthTests.AC_4_rol_yok_403` (+ `GET` sahiplikle 200) |
| AC-5 | `AuthTests.AC_5_baslik_yok_sayilir` (DB'de `customer_id == sub`) |
| AC-6 | `AuthTests.AC_6_baska_musteri_404` (detay + iptal) |
| AC-7 | `AuthTests.AC_7_idempotency_musteri_bazli` |
| AC-8 | `AuthTests.AC_8_mutlu_yol` (201, `pending_payment`) |
| AC-18 | `grep -rn "X-Customer-Id" src/` → yalnız yok; smoke token'lı |

## 4. Kapılar
```bash
dotnet build Kirala.slnx
dotnet test Kirala.slnx            # mevcut 257 + yeni; hepsi yeşil
grep -rn "X-Customer-Id" src/      # çıktı yok
# Desktop'ta:
docker -c default compose -f deploy/compose/compose.yaml config -q
KC_URL=http://10.200.0.2:8081 KC_ADMIN_PASSWORD=change_me ./scripts/keycloak-smoke.sh
BASE_URL=http://localhost:5082 ./scripts/booking-smoke.sh   # token'lı, 401 + 201 + 404 adımları
```
Sandbox'ta docker yok; smoke'lar desktop'ta lead ile birlikte koşulur. Test env:
`KIRALA_TEST_DB` desktop Postgres. Token'sız 401 kanıtı smoke'ta ayrı adım.

## 5. Durma koşulları (Kural 0)
- Keycloak access token'ında `realm_access.roles` veya `sub` beklenen biçimde gelmiyorsa (realm/mapper
  değişikliği gerekiyorsa) → dur, sor (realm lead'in).
- `Auth:TestSigningKeyPem` yaklaşımı Production korumasıyla çelişirse → dur.
- Testleri token'a taşırken mevcut bir iddiayı değiştirmek gerekiyorsa (davranış değişikliği) → dur, sor.
- Yeni NuGet sürümü mevcut framework ile çakışırsa → dur, sor.

## 6. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test: (<n>/<n>, önce/sonra)
Smoke: keycloak-smoke / booking-smoke (token'lı) çıktısı
Mutasyon: auth kaldır → AC-1 kırmızı; sahiplik filtresi kaldır → AC-6 kırmızı (git checkout ile geri al)
Açık sorular/riskler:
```
