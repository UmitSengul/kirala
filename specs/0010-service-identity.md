# 0010 — Servis kimliği: client-credentials, audience, rol (P6-C)

> Durum: **TASLAK — onay bekliyor** (2026-11-06). Plan: `specs/plans/0010-plan.md` (D-P6C-*).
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
8. **Availability gRPC** bu paketin dışında (P6-C2): ayrı interceptor + metadata + 57 testin taşınması.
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

### C. Yapılandırma ve kanıt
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

## Definition of Done
- [ ] AC-19…AC-28 testli/smoke'lı; Payment ≥ 37 test, Booking ≥ 96 test, toplam ≥ 274 ve yeşil
- [ ] Mevcut 268 test korunur (paylaşılan `Kirala.Auth` taşıması davranış değiştirmez)
- [ ] Mutasyon: `RequireAuthorization` kaldır → AC-20 kırmızı; audience kontrolü kaldır → AC-22 kırmızı; cache kaldır → AC-25 kırmızı
- [ ] `docs/security.md`, `docs/runbook.md`, `docs/contracts/payment.yaml` notları güncel
- [ ] Kanıt paketi + canlı smoke (desktop) lead tarafından koşuldu

## Verification Evidence
- (P6-C1 tamamlanınca doldurulacak)

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | |
| Düzeltme turu sayısı | |
| Bulgu gerçek/gürültü | |
| Regresyon | |
| Kaçan hata | |
