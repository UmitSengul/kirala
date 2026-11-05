# Paket P5-A — Payment servisi (yetki, tahsilat, void, iade)

> Şablon: `docs/agent-brief.md`. Kararlar: `specs/plans/0007-plan.md` (D-P5-1…D-P5-10).
> Bu paket **Booking'e dokunmaz** (B paketi). Yeni NuGet paketi yok (EF/Npgsql/Test/`RabbitMQ.Client` merkezi sürümlerde).

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0007-payment.md` AC-1…AC-12.
- **Yazma izni:** `src/Services/Payment/`, `tests/Payment.Tests/`, `Kirala.slnx`, `deploy/compose/compose.yaml`, `scripts/payment-smoke.sh`.
- **Okuma:** spec 0007, plan 0007, `docs/contracts/openapi/payment.yaml`, `docs/contracts/events/payment-{captured,refunded}.v1.json`, `docs/conventions.md`, P3'ün desenleri: `src/Services/Booking/Booking.Api/Outbox/*`, `tests/Booking.Tests/Infrastructure/*`.

## 2. Ortam
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home
export NUGET_PACKAGES=/home/umit/Belgeler/deepseek-harness/default-workspace/kirala/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
export KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/'
```

## 3. Dosya düzeni (öneri)
```
src/Services/Payment/Payment.Api/
  Program.cs, appsettings.json, appsettings.Development.json, Dockerfile
  Payments/Payment.cs, Refund.cs, PaymentStatus.cs, RefundStatus.cs
  Payments/PaymentService.cs        Authorize, Capture, Void, Refund, Get
  Payments/Result.cs, PaymentErrors.cs, Money.cs (Amount, Currency doğrulaması)
  Payments/Idempotency.cs           request hash (bookingId|customerId|amount|currency)
  Providers/IPaymentProvider.cs     + ProviderOutcome (Approved(ref) | Declined(code) | Unavailable)
  Providers/SimulatedPaymentProvider.cs  (X-Payment-Simulation: ok|decline|timeout)
  Payments/PaymentEndpoints.cs, Problems.cs
  Data/PaymentDbContext.cs, Data/Migrations/*
  Outbox/{IOutboxTransport,RabbitMqOutboxTransport,OutboxDispatcher,OutboxOptions}.cs  (P3b deseninin kopyası)
tests/Payment.Tests/
  Infrastructure/{PaymentDatabase,PaymentFixture,FakeTimeProvider,FakeOutboxTransport}.cs
  PaymentAuthorizeTests.cs AC-1, AC-2, AC-3
  PaymentCaptureTests.cs AC-4, AC-5
  PaymentVoidTests.cs AC-6
  PaymentRefundTests.cs AC-7, AC-8
  PaymentValidationTests.cs AC-9, AC-10
  PaymentSimulationTests.cs AC-11
  PaymentConcurrencyTests.cs AC-12
```

## 4. Tasarım (bağlayıcı)
- **Şema:** plan D-P5-10. `amount numeric(18,2)`, `currency char(3)`, check'ler (`amount > 0`), `unique (idempotency_key)` (payments ve refunds'ta ayrı).
- **Durumlar:** `Authorized → Captured | Voided`; `Captured → Refunded`; `Declined` terminal. Diğer geçişler `409 payment.invalid_transition`.
- **Sağlayıcı:** `IPaymentProvider`; `SimulatedPaymentProvider` başlığa göre `ok|decline|timeout`. `timeout` → `Unavailable` (durum değişmez, `503`). `Payment:Provider:Mode` doğrulaması host kurulurken (D-P5-1); `simulated` + Development değil → startup hatası.
- **Idempotency:** authorize'da aynı anahtar+hash → mevcut kayıt (`200`); farklı hash → `409`. Capture durumla idempotent (`Captured` ikinci capture → aynı yanıt, yeni olay yok). Refund anahtar+hash → aynı `refundId`.
- **Outbox:** capture ve refund, durumla **aynı transaction'da** olay yazar (şemalara birebir uyar). Yayıncı Payment'ın kendi `BackgroundService`'i (P3b kopyası; `Payment:Outbox:Enabled` test host'larında false).
- **Para:** `0.01 ≤ amount ≤ 9.999.999,99`; para birimi `USD|EUR|TRY|RUB`; iade `0.01 ≤ refund ≤ payment.amount`.
- `DateTime.UtcNow` yok; `TimeProvider`.

## 5. Compose
`payment` servisi: `ConnectionStrings__Payment` (postgres/`payment` rolü zaten init-single.sql'de), `MigrateOnStartup`, `ASPNETCORE_ENVIRONMENT: Development`, `Payment__Provider__Mode: simulated`, `RabbitMq__Uri`, `depends_on postgres/rabbitmq healthy`, host portu **5083** (smoke için).

## 6. Test gereksinimleri
- AC-1: 201 + kayıt; replay 200 aynı id; sağlayıcı çağrı sayısı 1 (fake provider sayacı).
- AC-3: `X-Payment-Simulation: decline` → 402, `Declined`, outbox 0.
- AC-4: capture → 200 `Captured`, outbox `payment.captured` (gövde şemaya uygun: `paymentId/bookingId/customerId/amount/providerReference`); ikinci capture → aynı, outbox hâlâ 1.
- AC-5: `timeout` → 503, durum `Authorized`.
- AC-6/7/8: void kuralları, iade + idempotency, aşan iade.
- AC-9/10: para sınırları (teori).
- AC-11: Development'ta başlık; Production host'ta `400 simulation.not_allowed`.
- AC-12: 20 görev aynı anahtar, ayrı scope, bariyer; tek kayıt.
- Mutasyon kanıtı: `payments.idempotency_key` unique index kaldırılınca AC-12 kırmızı; outbox ayrı transaction → AC-4 kırmızı (rapora yaz).

## 7. Kapılar
```bash
dotnet build src/Services/Payment/Payment.Api/Payment.Api.csproj
dotnet test tests/Payment.Tests/Payment.Tests.csproj -v q --nologo
```
`docker compose` smoke'u lead'de (sandbox'ta docker yok).

## 8. Durma koşulları (Kural 0)
Sözleşme/plan çelişkisi, sağlayıcı simülasyon davranışı belirsizliği, yeni paket ihtiyacı, kapsam dışı dosya → **dur ve sor** (en fazla 3 soru).

## 9. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Mutasyon:
Compose:
Açık sorular/riskler:
```
