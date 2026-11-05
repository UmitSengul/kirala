# Paket P5-B — Booking'in gerçek Payment'a bağlanması (capture + iade)

> Şablon: `docs/agent-brief.md`. Kararlar: D-P5-2, D-P5-4, D-P5-8.
> **Bağımlılık: P5-A merge edilmiş olmalı.**

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0007-payment.md` AC-13, AC-14, AC-15, AC-16.
- **Yazma izni:** `src/Services/Booking/`, `tests/Booking.Tests/`, `deploy/compose/compose.yaml`.
- **Okuma:** spec 0007, plan 0007, `docs/contracts/openapi/payment.yaml`, Booking'in mevcut `IPaymentGateway`, `BookingCreateSaga`, `BookingService`, `BookingCompensator`; P5-A kodu (`PaymentEndpoints`, DTO'lar).

## 2. Yapılacak
1. **`PaymentHttpClient : IPaymentGateway`** (`Booking/Clients/`): `POST authorize`, `POST capture`, `POST refund`, `POST void`; `Idempotency-Key` her çağrıda; X-Payment-Simulation **gönderilmez** (testler başlığı doğrudan Payment'a verebilsin diye Booking üzerinden geçirmeyin — gerekirse testte Payment'a ayrı istek atılır).
   - 402 → `Declined`; 5xx/timeout → `Unavailable`; 409 invalid_transition → `InvalidTransition`.
2. **`IPaymentGateway` genişlemesi.** Sonuçları **ayrı record'lara** koy (tek `PaymentOutcome`'a doldurma):
   - `PaymentOutcome`: `Authorized(string Reference)` (gerçek modda `Reference` = Payment `paymentId`), `Declined(string Code)`, `Unavailable` (değişmez).
   - `CaptureOutcome`: `Captured`, `Declined(string Code)`, `InvalidTransition`, `Unavailable`.
   - `RefundOutcome`: `Refunded(string RefundId)`, `InvalidTransition`, `Unavailable`.
   - `VoidOutcome` (mevcut): `Voided`, `NotFound`, `InvalidTransition`, `Unavailable`.
   - Port: `CaptureAsync(string reference, string idempotencyKey, ct)`, `RefundAsync(string reference, string idempotencyKey, ct)` (rev 2: **tutar yok**, tam iade), `VoidAsync` (değişmez imza).
   - HTTP eşlemesi: `402 → Declined`, `409 → InvalidTransition`, `404 → NotFound` (void/refund/capture), `5xx/timeout → Unavailable`.
   - İptalde iade başarısızsa yeni hata kodu: `payment.refund_failed` → HTTP `502` (Booking `Problems`).
3. **Saga (D-P5-2):** `CreateHold → Authorize → ConfirmHold → Capture`. Capture hatası → `Void` (başarısızsa `compensation_failed` kaydı) + `CancelReservation` + booking `Cancelled` + `CancellationReasons.PaymentUnavailable`, `503 payment.unavailable`.
   *Not (lead kararı):* `capture_failed` diye bir iptal nedeni **yok** — sözleşme enum'u tüketiciye dönük ve 6 değer sabit; DB ile event **aynı** değeri (`payment_unavailable`) yazar (INC-31/32 dersi: iki sözlük olmaz).
4. **İptal:** booking `Confirmed` ve `paymentReference` dolu → **önce** `Refund` (idempotent), sonra `CancelReservation`; iade hatası → `502 payment.refund_failed` ve booking `Cancelled` yine yazılır + `compensation_failed` olayı (para iadesi manuel kuyruk).
5. **Compose:** `booking` → `Payment__BaseUrl: http://payment:8080` (**konteyner** portu; host'ta 5083), `depends_on payment: { condition: service_healthy }` (payment imajı kendi `HEALTHCHECK`'ini taşıyor), `Payments__Mode: real`. Test fake'i yalnız testlerde (`Payments:Mode=fake`).
5b. **Deterministik idempotency anahtarları (ZORUNLU).** Rastgele anahtar, retry'da ikinci iade/yetki denemesi üretir; Payment rev 2'de ikinci iade `409 payment.invalid_transition` döner ve gerçek bir hatadan ayırt edilemez.
   - `PaymentIdempotency.Authorize(bookingId)` ve `PaymentIdempotency.Refund(bookingId)`: UUIDv5 benzeri **deterministik** türetme (SHA-256(`kirala:{kind}:{bookingId}`) ilk 16 bayt → `Guid`; RFC 4122 v5 biçimi). Yardımcı sınıf `Booking/Payments/` altında; birim testi: aynı girdi → aynı GUID, farklı kind → farklı GUID.
   - Capture anahtarı rastgele olabilir: capture **durumla** idempotent (D-P5-5).
   - Void anahtarı: void anahtar istemiyor.
5c. **Rev 2 etkisi:** iade **yalnız tam** — `amount` göndermeyin (boş = tam iade). `void` zaten `Voided` ise `200` döner (telafi retry'ı başarılı sayılır); `409 payment.invalid_transition` **gerçek** hata sayılır (compensation failure).
6. **`Payments:Mode` doğrulaması:** `real` iken `Payment:BaseUrl` zorunlu (yoksa startup hatası); `fake` + Production → startup hatası (mevcut desen).

## 3. Testler
- AC-13: gerçek Payment TestServer (`WebApplicationFactory<paymentapi::Program>`, kendi geçici DB'si) + gerçek Availability/Catalog; Booking create → `Confirmed`, Payment `Captured`, Booking `paymentReference` = paymentId.
- AC-14: Payment'a `X-Payment-Simulation: timeout` nasıl enjekte edilir? **Test kancası:** `PaymentApiFactory` istemcisine varsayılan başlık ekleyen `HttpMessageHandler` (yalnız test) — Booking istemcisi başlığı geçirmez, test delegating handler ile ekler. Capture hatası → void + hold serbest + booking `Cancelled` + `503`.
- AC-15: iptal → Payment'ta `Refunded` + refund satırı; ikinci iptal → tek refund (Payment `refunds` sayısı 1), booking 200.
- AC-16: `Payment:BaseUrl` ölü port → `503 payment.unavailable`, Availability'de hold açık kalmaz.
- Mevcut 75 Booking testi korunur; `BookingCreateTests` fake ile aynen geçmeli (fake `IPaymentGateway` korunur).

## 4. Kapılar
```bash
dotnet build src/Services/Booking/Booking.Api/Booking.Api.csproj
dotnet test tests/Booking.Tests/Booking.Tests.csproj -v q --nologo
```
Mevcut Booking testleri + A2'nin gerçek entegrasyon testi (AC-15 spec 0005) yeşil kalmalı.

## 5. Test kancası (AC-14)
Booking'in Payment istemcisi testte **Payment TestServer**'ına yönlenebilmeli: `AddHttpClient<IPaymentGateway, PaymentHttpClient>()` üzerinden `PrimaryHttpMessageHandler` (veya eşdeğeri) testte değiştirilebilir olsun; testte `PaymentApiFactory.Server.CreateHandler()` + varsayılan `X-Payment-Simulation: timeout` başlığı ekleyen bir `DelegatingHandler` kullanılır. Üretim kodunda simülasyon başlığı **hiç** gönderilmez.

## 6. Durma koşulları (Kural 0)
Payment sözleşmesi ile Booking beklentisi çelişirse, iade sırası belirsizse, kapsam dışı dosya → **dur ve sor** (en fazla 3 soru).

## 7. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Compose:
Açık sorular/riskler:
```
