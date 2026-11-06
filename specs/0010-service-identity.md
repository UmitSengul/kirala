# 0010 — Servis kimliği: client-credentials, audience, rol (P6-C)

> Durum: **P6-C1 + P6-C2 uygulandı** (tag `p6c1`, `p6c2`); iç yazma yolları (Payment, Availability) artık kimlikli. Catalog/Search okuma bilinçli anonim.
> Plan: `specs/plans/0010-plan.md` (D-P6C-*).
> Bu dilim, P5'te bilerek bırakılan kimlik borcunu (#35) kapatır: iç çağrılar bugün kimliksiz.

## Intent
Bugün Booking → Payment/Availability/Catalog ve Search → Catalog çağrıları **hiçbir kimlik taşımıyor**.
Tek koruma compose ağ sınırı: ağa girebilen (ya da ele geçirilmiş bir konteyner/sidecar) herkes
`POST /api/payments/{id}/capture` veya `/refund` çağırıp **para hareketi** başlatabilir, hold iptal
edebilir. `docs/security.md` "servisler: client-credentials; her servis kendi audience'ını doğrular"
diyor ama kod bunu uygulamıyor.

P6-C bunu kapatır: her çağıran servis Keycloak'tan **kendi istemcisiyle** token alır, çağrılan servis
imzayı + issuer'ı + **audience**'ı + **rolü** doğrular. Para yolundan başlanır (Payment), çünkü
yanlış kişinin capture/refund çağırması en pahalı senaryodur.

## Requirements (davranış)
1. Booking, **Payment**'a giden her istekte `Authorization: Bearer <servis token>` gönderir.
2. Token, Keycloak `booking-payment` (confidential, service account) istemcisinden
   `grant_type=client_credentials` ile alınır. Ömür dolmadan **60 sn önce** yenilenir; token cache'lenir;
   eşzamanlı çağrılar **tek** token isteği paylaşır.
3. Payment, `/health` dışındaki **tüm** uçlarda kimlik ister: geçerli imza, kabul edilen issuer,
   `aud` içinde `payment-api`, `realm_access.roles` içinde `service`.
4. Kullanıcı token'ı (`aud=kirala-api`) Payment'ta **403 `auth.forbidden`** alır (audience izolasyonu).
5. Token yok → **401 `auth.unauthenticated`**; süresi geçmiş/yanlış imza → **401 `auth.invalid_token`**
   (her ikisi de `WWW-Authenticate: Bearer`).
6. Token alınamazsa (Keycloak down/yanlış secret) Booking mevcut sözleşmeyi bozmaz: müşteri
   **503 `payment.unavailable`** görür; log'da `auth.token_unavailable` (token asla loglanmaz).
7. **Catalog ve Search okuma uçları anonim kalır** (kamuya açık ürün verisi; BFF ve Search backfill
   kullanıcısız okur). Gerekçe ve alternatif plan D-P6C-2'de.
8. **Availability gRPC** (P6-C2): aynı desen, taşıma gRPC metadata'sı; bkz. §C.
9. Sırlar repoda yok: `.env` (git dışı) / env; `keycloak-smoke` istemciyi ve rolü **idempotent** uygular.
10. Ortak doğrulama kodu tek yerde: `src/Shared/Kirala.Auth` (Booking bugünkü `Auth/*` dosyalarını taşır;
    davranış aynı kalır, 268 test korunur).

## Constraints
- Minimal API; `TimeProvider` (token ömrü hesabı dahil); RFC 7807 + `code` + `traceId`; yeni NuGet yok
  (HttpClient + `System.Text.Json` yeterli).
- Mevcut 268 test **korunur**; testler gerçek RS256 imza yolundan geçer (auth bypass yok).
- Keycloak 26; issuer davranışı INC-46/47'de ölçülen yapıya uyar (dış `iss`, iç token/JWKS).
- Para/pazar sözleşmeleri değişmez: Payment yanıt gövdeleri, hata kodları, idempotency semantiği aynı.

## Context (ölçülen)
- `src/Services/Booking/Booking.Api/Program.cs:50-79` Payment HttpClient'ı (5 sn bütçe) kurar;
  `PaymentHttpClient` `Idempotency-Key` ekler, `X-Payment-Simulation` göndermez.
- `src/Services/Payment/Payment.Api/Program.cs` ve `Payments/PaymentEndpoints.cs`: 5 uç, **auth ara katmanı yok**.
- Keycloak: `KC_HOSTNAME=http://10.200.0.2:8081` + `BACKCHANNEL_DYNAMIC` (INC-47) → iç token endpoint'ten
  alınan token'ın `iss`'i **dış** adres; payment/JWKS iç adresten çekilebilir.
- `docs/security.md` hedefi zaten yazıyor; `payment.yaml` sözleşmesi auth'u tanımlamıyor.
- Booking testleri `FakePayment` kullanır; `WithRealPayment` TestServer handler'ı ile gerçek istemciyi
  sınar → token sağlayıcı testte **stub**'lanmalı (aksi halde testler Keycloak'a çıkar).
- `tests/Payment.Tests` 21 yerde `CreateClient()`; merkezî fabrika değişikliği tüm testleri kapsar.

## Acceptance Criteria

### A. Payment gelen kimlik
- **AC-19** `GET /health` tokensız **200** (probe/healthcheck kırılmaz).
- **AC-20** İş uçlarının tamamı (`authorize`, `GET {id}`, `capture`, `void`, `refund`) tokensız
  **401 `auth.unauthenticated`** + `WWW-Authenticate: Bearer` döner; gövde `type/title/status/code/traceId`.
- **AC-21** `aud=payment-api`, `role=service`, doğru imza/issuer taşıyan servis token'ı ile mutlu yol
  çalışır (authorize **201**, capture **200**).
- **AC-22** Kullanıcı token'ı (`aud=kirala-api`, `role=customer`) → **403 `auth.forbidden`** (iş kuralı
  çalışmadan reddedilir; DB'de kayıt oluşmaz).
- **AC-23** Süresi geçmiş token → **401 `auth.invalid_token`**; yanlış anahtarla imzalanmış token →
  **401 `auth.invalid_token`**.

### B. Booking giden kimlik
- **AC-24** Gerçek Payment istemcisiyle yapılan çağrıda giden istek `Authorization: Bearer <token>`
  taşır (TestServer handler'ı başlığı gözlemler); token **uydurma** değil, sağlayıcıdan gelir.
- **AC-25** Token cache: (a) iki ardışık çağrı **tek** token fetch eder; (b) `exp - 60 sn` geçince
  yenilenir; (c) 10 eşzamanlı çağrı **tek** fetch paylaşır; (d) fetch hatasında sonraki çağrı yeniden dener.
- **AC-26** Token endpoint 5xx/timeout → Payment çağrısı **503 `payment.unavailable`** döner, log'da
  `auth.token_unavailable`; token/secret log'a **yazılmaz**.

### C. Availability gRPC kimliği (P6-C2)
- **AC-29** Availability `/health` tokensız **200**; gRPC uçları tokensız **`Unauthenticated`** +
  `www-authenticate: Bearer` (HTTP/2 yanıtı).
- **AC-30** `aud=availability-api`, `role=service` servis token'ı ile `CheckAvailability` ve `CreateHold`
  normal çalışır (mevcut davranış/iş kuralları değişmez).
- **AC-31** Kullanıcı token'ı (`aud=kirala-api`) → gRPC **`PermissionDenied`** (iş kuralı çalışmaz).
- **AC-32** Süresi geçmiş/yanlış imza → **`Unauthenticated`**.
- **AC-33** Booking'in gerçek gRPC kanalı her çağrıda `authorization: Bearer <token>` metadata'sı taşır
  (test, kanal handler'ında başlığı gözlemler); token sağlayıcı "Availability" istemcisini kullanır.
- **AC-34** Canlı: `booking-smoke` **değişmeden** PASS (Booking→Availability gerçek gRPC, token'lı);
  tokensız gRPC çağrısı canlıda `Unauthenticated`/401 kanıtlanır.

### D. Yapılandırma ve kanıt
- **AC-27** `scripts/payment-smoke.sh` servis token'ı ile **PASS** (token'sız 401 + tam iş akışı);
  `scripts/booking-smoke.sh` **değişmeden** PASS (Booking token'ı kendi alır).
- **AC-28** Repoda secret yok: `grep -riE 'client_secret|clientsecret' src deploy scripts infra` yalnız
  env **adlarını** gösterir; `.env.example` yer tutucu taşır.

### Sınır değerleri (testte ayrıca)
- `aud` string **ve** dizi biçiminde; `realm_access.roles` dizi **ve** boşluklu string biçiminde.
- Süre sınırı: `now-1 sn` reddedilir, `now+1 sn` kabul edilir (`ClockSkew=Zero` mirası).
- Token yenileme sınırı: `exp-61 sn` → cache, `exp-59 sn` → yenile (fake `TimeProvider`).

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak; kapsam C1=Payment, C2=Availability gRPC.
- rev 2 (2026-11-06): P6-C1 kapandı; §C C2 acceptance criteria eklendi (AC-29…AC-34).

## Definition of Done
- [x] AC-19…AC-28 testli/smoke'lı; Payment 44, Booking 100, toplam **285** yeşil
- [x] Mevcut 268 test korunur (paylaşılan `Kirala.Auth` taşıması davranış değiştirmedi)
- [x] Mutasyon: `RequireAuthorization` kaldır → 8 kırmızı (AC-20×5, AC-22, AC-23×2); audience kontrolü kaldır → AC-22 kırmızı; cache kaldır → AC-25×3 kırmızı
- [x] `docs/security.md`, `docs/runbook.md`, `docs/contracts/openapi/payment.yaml` güncel
- [x] Kanıt paketi + canlı smoke (desktop) lead tarafından koşuldu

## Verification Evidence
- Build: `dotnet build Kirala.slnx` **0 warning / 0 error**.
- Test: `dotnet test Kirala.slnx` → **285/285** (Payment 44, Booking 100, Availability 57, Catalog 64, Search 16, Messaging 4); lead bağımsız koştu.
- Mutasyon (lead): `RequireAuthorization` kaldırıldı → 8 test kırmızı (AC-20×5, AC-22, AC-23×2); `HasAudience` kaldırıldı → yalnız AC-22 kırmızı; token cache devre dışı → AC-25×3 kırmızı. Hepsi geri alındı, süit yeniden yeşil.
- Canlı (desktop): `keycloak-smoke` PASS — `service` rolü + `booking-payment` istemcisi oluşturuldu, secret env'den yazıldı, client_credentials token'ında `aud ⊇ payment-api` ve `roles ⊇ service` doğrulandı.
- Canlı: `payment-smoke` PASS — tokensız authorize **401 `auth.unauthenticated`** + `WWW-Authenticate`, ardından authorize 201 → replay 200 → decline 402 → capture/refund 200 → aşan iade 400 → GET 200.
- Canlı: `booking-smoke` PASS — Booking içeride servis token'ı aldı; 201/200/409/404/200 akışı değişmedi.
- Canlı AC-22: kullanıcı token'ı (`aud=kirala-api`, `role=customer`) ile `POST /api/payments/authorize` → **403 `auth.forbidden`**.
- Log denetimi: Booking/Payment log'larında `Bearer`/`access_token`/`client_secret` eşleşmesi yok.
- Bulgu: INC-48 — `PUT /clients/{id}/client-secret` Keycloak'ta yok (404); secret `PUT /clients/{id}` + `secret` ile yazılır. `keycloak-smoke` düzeltildi ve canlıda doğrulandı.

### P6-C2 (Availability gRPC)
- Build 0/0; `dotnet test Kirala.slnx` → **297/297** (Availability 66, Booking 103); lead bağımsız koştu.
- Mutasyon (lead): `MapGrpcService<...>().RequireAuthorization` kaldırıldı → 6 kırmızı; `HasAudience` kaldırıldı → yalnız `AC_31_Service_rolu_ama_yanlis_aud` kırmızı. Geri alındı, yeniden yeşil.
- Canlı: `keycloak-smoke` iki servis istemcisini de doğruladı (`booking-payment`/`payment-api`, `booking-availability`/`availability-api`, rol `service`).
- Canlı: `booking-smoke` **değişmeden** PASS — Booking gerçek gRPC'ye token'la gidiyor, hold oluşuyor (AC-34 pozitif).
- Canlı negatif (AC-34): web konteynerinden ham HTTP/2 gRPC isteği (tokensız) → **HTTP 401 + `www-authenticate: Bearer`**.
- Canlı AC-31: kullanıcı token'ı (`aud=kirala-api`) ile aynı istek → **HTTP 403** (`PermissionDenied`).
- Log denetimi: token/secret sızıntısı yok (yalnız yetkilendirme reddi satırı).
- Sapma (lead onaylı): h2c kanalda `CallCredentials` için `UnsafeUseInsecureChannelCallCredentials = true` zorunlu; borç #39 (P8 TLS/mTLS ile kalkacak).

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 2 (rev 1 C1, rev 2 C2) |
| Düzeltme turu sayısı | 0 (ajan) + 1 canlı script düzeltmesi (INC-48) + 1 plan sapması (h2c bayrağı) |
| Bulgu gerçek/gürültü | 1 / 0 |
| Regresyon | 0 |
| Kaçan hata | 0 (AC-22 canlıda ayrıca doğrulandı) |
