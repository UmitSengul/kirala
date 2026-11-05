# Paket P3b-A — Outbox yayıncısı (RabbitMQ) + metrikler

> Şablon: `docs/agent-brief.md`. Kararlar: `specs/plans/0006-plan.md` (D-P3b-1…D-P3b-8).
> Paket **reaper içermez** (P3b-B). `RabbitMQ.Client` sürümü merkezi dosyada **zaten eklendi**; sürüm yazma.

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0006-outbox-publisher.md` AC-1, AC-2, AC-3, AC-8, AC-9, AC-10.
- **Yazma izni:** `src/Services/Booking/`, `tests/Booking.Tests/`, `deploy/compose/compose.yaml`.
- **Okuma:** spec 0006, plan 0006, `specs/0005-booking.md` (AC-11), `src/Services/Booking/Booking.Api/Booking/BookingSagaStore.cs` (`OutboxMessage` yazımı), `docs/contracts/events/*.json`, `docs/conventions.md`.

## 2. Ortam
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home
export NUGET_PACKAGES=/home/umit/Belgeler/deepseek-harness/default-workspace/kirala/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
# Parola compose .env'den gelir (varsayılan kirala_dev, bu ortamda change_me).
export KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/'
```
`RabbitMQ.Client` 7.2.2 `Directory.Packages.props`'ta hazır; `.csproj`'a `<PackageReference Include="RabbitMQ.Client" />` (sürümsüz) ekle.

## 3. Dosya düzeni (öneri)
```
src/Services/Booking/Booking.Api/Outbox/
  IOutboxTransport.cs        PublishAsync(type, payloadJson, ct)
  RabbitMqOutboxTransport.cs exchange bildirimi, publisher confirms, 5 sn confirm timeout, hata → OutboxPublishException
  OutboxDispatcher.cs        BackgroundService + public RunOnceAsync(ct) (batch, sıra, işaretleme)
  OutboxMetrics.cs           Meter("Kirala.Booking"): counter outbox.published_total, gauge outbox.pending_age_seconds
  OutboxOptions.cs           PollIntervalSeconds=5, BatchSize=20, Enabled=true
tests/Booking.Tests/
  OutboxPublisherTests.cs      AC-1/2/3/10 (FakeOutboxTransport + gerçek DB)
  OutboxMetricsTests.cs        AC-8 (MeterListener)
  RabbitMqOutboxTransportTests.cs AC-9 (gerçek broker, tekil kuyruk, sonunda sil)
  Infrastructure/FakeOutboxTransport.cs
```

## 4. Tasarım (bağlayıcı)
- **Exchange:** `kirala.events` (topic, durable); transport bağlanınca bildirir (idempotent). Kuyruk **açılmaz** (D-P3b-2).
- **Yayın:** gövde DB'deki JSON **aynen** `ReadOnlyMemory<byte>` olarak gider (yeniden serileştirme yok). `published_at` yalnız **confirm sonrası** yazılır (D-P3b-3).
- **`RunOnceAsync`:** `published_at IS NULL ORDER BY occurred_at LIMIT BatchSize`; sırayla yayınla; ilk hatada turu bitir (head-of-line), hata loglanır, sonraki tur yeniden dener; başarılanları tek `ExecuteUpdate` ile işaretle.
- **Metrik:** counter her başarılı yayında `type` etiketiyle artar; gauge koleksiyon anında DB'den `now - min(occurred_at)` (bekleyen yoksa 0). `Meter` singleton; `IServiceScopeFactory` ile taze DbContext.
- **Dayanıklılık (D-P3b-7):** arka plan hatası host'u düşürmez; yeniden bağlanma üstel geri çekilme (1→30 sn).
- **Kapı:** `Outbox:Enabled=false` iken `OutboxDispatcher` hiç çalışmaz; test host'ları bunu kullanır, testler `RunOnceAsync`'i doğrudan çağırır (D-P3b-6).
- `DateTime.UtcNow` yok; `TimeProvider` kullan.

## 5. Compose
```yaml
booking:
  environment:
    RabbitMq__Uri: amqp://kirala:${RABBITMQ_PASSWORD:-kirala_dev}@rabbitmq:5672/
  depends_on:
    rabbitmq: { condition: service_healthy }
```

## 6. Test gereksinimleri
- AC-1: 2 satır → `published_at` dolar; ikinci `RunOnceAsync` 0 yayın.
- AC-2: transport ilk turda hata → satırlar işaretsiz; ikinci turda başarı → aynı `eventId`.
- AC-3: 25 satır, `BatchSize=20` → 20 + 5.
- AC-8: `MeterListener` ile counter ≥1; bekleyen satır varken gauge > 0.
- AC-9: gerçek broker; `Assert` ile mesaj gövdesinde `eventId`, `type`, `schemaVersion`.
- AC-10: boş outbox → yayın 0, exception yok.
- Mutasyon kanıtı: `published_at` yayından **önce** yazılırsa AC-2 kırmızı (rapora yaz).

## 7. Kapılar
```bash
dotnet build src/Services/Booking/Booking.Api/Booking.Api.csproj
dotnet test tests/Booking.Tests/Booking.Tests.csproj -v q --nologo
```
Mevcut 57 Booking testi kırılmamalı.

## 8. Durma koşulları (Kural 0)
Broker erişimi yoksa, RabbitMQ.Client API'si beklendiği gibi değilse, kapsam dışı dosya → **dur ve sor** (en fazla 3 soru).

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
