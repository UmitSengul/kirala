# Paket P3-A1 — Booking çekirdeği (saga + idempotency + outbox)

> Şablon: `docs/agent-brief.md`. Kararlar: `specs/plans/0005-plan.md` (D-P3-1…D-P3-12).
> Bu paket **HTTP yüzeyi yazmaz** (A2'ye ait), **yeni paket eklemez**, **gerçek Catalog/Availability istemcisi yazmaz** (port + test fake'i).

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0005-booking.md` AC-1…AC-9, AC-11…AC-13, AC-16 (servis düzeyi).
- **Yazma izni:** `src/Services/Booking/`, `tests/Booking.Tests/`, `Kirala.slnx`.
- **Okuma:** `AGENTS.md`, `docs/agent-brief.md`, spec 0005, plan 0005, `docs/conventions.md`, `docs/contracts/openapi/booking.yaml`, `docs/contracts/events/booking-{confirmed,cancelled}.v1.json`, `docs/contracts/availability.proto`, `src/Services/Availability/Availability.Api/Availability/HoldService.cs` (hata kodları), `tests/Availability.Tests/Infrastructure/` (desen).

## 2. Ortam
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=$PWD/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
```
`tests/Availability.Tests/Infrastructure/AvailabilityDatabase.cs` desenini uyarla: geçici DB `booking_test_<12hex>`, migrate, `DROP DATABASE ... WITH (FORCE)`.

## 3. Dosya düzeni
```
src/Services/Booking/Booking.Api/
  Booking.Api.csproj                 Web SDK, net10.0; ProjectReference → Kirala.Contracts.Availability
  Program.cs                         DbContext + TimeProvider + portlar + /health + MigrateOnStartup
  appsettings.json                   Payments:Mode = unavailable
  appsettings.Development.json       ConnectionStrings:Booking; Payments:Mode = fake
  Booking/BookingStatus.cs           enum: PendingPayment, Confirmed, PickedUp, Returned, Completed, Cancelled, Expired, LateReturned
  Booking/Booking.cs                 entity (+ CanTransitionTo)
  Booking/BookingEvent.cs            entity
  Booking/OutboxMessage.cs           entity
  Booking/Pricing.cs                 Days(start, end) + Total(daily, days) — saf fonksiyon
  Booking/RequestHash.cs             sha256(itemId|start|end|market)
  Booking/Ports/ICatalogClient.cs    + CatalogItem(Id, Title, Money Price, VendorId) + CatalogUnavailableException
  Booking/Ports/IAvailabilityGateway.cs + HoldOutcome (Created(holdId, expiresAt) | AlreadyExists | InvalidPeriod | Unavailable)
  Booking/Ports/IPaymentGateway.cs   + PaymentOutcome (Authorized(reference) | Declined(code) | Unavailable)
  Booking/BookingService.cs          CreateAsync, GetAsync, CancelAsync (Result<T> deseni Availability'deki gibi)
  Booking/Payments/{UnavailablePaymentGateway,FakePaymentGateway}.cs
  Data/BookingDbContext.cs, Data/BookingDbContextFactory.cs, Data/Migrations/*
tests/Booking.Tests/
  Infrastructure/{FakeTimeProvider,BookingDatabase,BookingFixture}.cs
  Infrastructure/{FakeCatalog,FakeAvailability,FakePayment}.cs
  BookingCreateTests.cs      AC-1, AC-2, AC-3
  BookingConcurrencyTests.cs AC-4
  BookingCompensationTests.cs AC-5, AC-6, AC-7
  BookingCancelTests.cs      AC-8
  BookingOutboxTests.cs      AC-11
  BookingStateTests.cs       AC-12
  BookingValidationTests.cs  AC-13 + sınırlar
  (AC-16 → BookingCancelTests)
  PaymentsModeTests.cs       D-P3-3 (fake + non-Development → startup hatası)
```

## 4. Tasarım (bağlayıcı)
- **Şema:** plan D-P3-12. `ck_bookings_period`, `ck_bookings_days`, `unique (customer_id, idempotency_key)`. Para `numeric(18,2)`; `decimal` property + `HasPrecision(18,2)`.
- **Gün:** `days = max(1, ceil((end - start) / 24h))`; `end > start`, süre ≤ 90 gün, `start >= now` (D-P3-1).
- **Akış (D-P3-5):** `CreateHold` başarısızsa tx1 satırı telafi ile silinir (AC-5, `PendingPayment` guard'ı, `booking.aborted` log). tx1 → `bookings(PendingPayment)` + `booking_events(booking.created)`; dış çağrılar (catalog → hold → authorize → confirm); tx2 → durum + event + outbox. Telafi matrisi D-P3-4'te; telafi hatası yutulmaz (`compensation_failed` event + log).
- **Idempotency (D-P3-6):** `(customer_id, idempotency_key)` unique; aynı hash → mevcut kayıt; farklı hash → `idempotency.conflict`. `23505` → mevcut satırı oku → replay. Availability'ye anahtar: `booking:{bookingId}` (≤128 karakter).
- **Durum:** D-P3-7; `Cancelled` terminal; tekrar iptal yan etkisiz 200. İptal yalnız `period.start > now` iken; başladıysa `booking.cancel_window_closed` (hold **bırakılmaz**).
- **Result kodları:** `period.invalid`, `period.in_past`, `item.not_found`, `catalog.unavailable`, `availability.conflict`, `availability.unavailable`, `payment.declined`, `payment.unavailable`, `hold.expired`, `idempotency.conflict`, `booking.not_found`, `booking.invalid_transition`.
- **Outbox payload:** `booking.confirmed` / `booking.cancelled` v1 şemalarına **birebir** uyar (`eventId`, `type`, `schemaVersion`, `occurredAt`, `producer:"booking"`, `traceId`, `payload`). `vendorId` Catalog'dan gelir (C paketi; A1'de fake Catalog döndürür).
- **Ödeme modu (D-P3-3):** `unavailable` varsayılan; `fake` yalnız Development, aksi halde startup `InvalidOperationException`. `real` şimdilik startup hatası.
- `DateTime.UtcNow` yok; her yerde `TimeProvider.GetUtcNow()`.

## 5. Test gereksinimleri
- `AC_<no>_<davranış>`; xUnit `Assert` (FluentAssertions **yok**).
- Fake Availability gerçek `holds` semantiğini taklit eder: item+period→tek hold, `Release` sonrası aralık yeniden müsait, `Confirm` sonrası kapalı. AC-6/7/8'de "aralık yeniden müsait" bu fake ile kanıtlanır.
- AC-1: yanıt gövdesi `booking.yaml` `Booking` şemasıyla sınırlı (`holdId`/`paymentReference` **yanıtta yok**); iç alanlar DB'de doğrulanır.
- AC-4: 20 görev, **aynı** anahtar, ayrı DI scope, `SemaphoreSlim` bariyeri; beklenen tek booking, tek hold, hepsi aynı `id`.
- AC-11: `DbCommandInterceptor` ile `outbox` INSERT'ini patlat → `CancelAsync` sonrası durum **değişmemiş**, `outbox` ve `booking_events` satırı **yok**.
- AC-13 sınır matrisi: 0 dk, 1 dk, 24 sa, 24 sa + 1 sn, 90 gün, 90 gün + 1 sn, geçmiş `start`.
- D-P3-3 testi: `Payments:Mode=fake` + `Environment=Production` → host kurulurken hata.

## 6. Kapılar
```bash
dotnet build src/Services/Booking/Booking.Api/Booking.Api.csproj
dotnet test tests/Booking.Tests/Booking.Tests.csproj -v q --nologo
```
Mutasyon kanıtı (rapora yaz): unique idempotency index kaldırılınca AC-4 kırmızı.

## 7. Durma koşulları (Kural 0)
Spec/plan çelişkisi, `vendorId`/olay alanı belirsizliği, yeni paket ihtiyacı, kapsam dışı dosya → **dur ve sor** (en fazla 3 soru).

## 8. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Mutasyon:
Açık sorular/riskler:
```
