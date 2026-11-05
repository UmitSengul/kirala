# Paket P4-A — Paylaşılan yayıncı + Catalog `item.upserted` olayı

> Şablon: `docs/agent-brief.md`. Kararlar: D-P4-1, D-P4-2, D-P4-3.
> **Bağımsız başlar** (P4-B/C bunu bekler).

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0008-search-index.md` AC-1…AC-4.
- **Yazma izni:** `src/Shared/Kirala.Messaging/`, `src/Services/Catalog/`, `src/Services/Booking/Booking.Api/Outbox/`, `src/Services/Payment/Payment.Api/Outbox/`, `tests/Catalog.Tests/`, `tests/Booking.Tests/`, `tests/Payment.Tests/`, `tests/Kirala.Messaging.Tests/`, `Kirala.slnx`, `deploy/compose/compose.yaml`.
- **Okuma:** spec/plan 0008, `docs/contracts/events/item-upserted.v1.json`, P3b kodu (`specs/0006-*`, `Booking/Outbox/*`), `Payment/Outbox/*`.

## 2. Yapılacak

**a) `src/Shared/Kirala.Messaging` (yeni class library, `net10.0`)**
- Booking ve Payment'taki **birebir aynı** yayıncı altyapısı buraya taşınır: RabbitMQ bağlantısı, `kirala.events` exchange bildirimi (topic, durable), publisher confirms, `published_at` yalnız ack sonrası, dispatcher döngüsü (head-of-line: ilk hata turu durdurur), `OutboxOptions`, `OutboxMetrics`.
- Servise özgü EF sorguları **paylaşılan kütüphaneye girmez**: bir `IOutboxSource` arayüzü tanımla (`ReadBatchAsync`, `MarkPublishedAsync`, `RecordFailureAsync`) ve Booking/Payment'ta bunu implemente et (mevcut sorgu/eşikler aynı kalsın).
- Davranış değişmeyecek: mevcut Booking/Payment outbox testleri **hiç değiştirilmeden** yeşil kalmalı. Public metrik adları (`Kirala.Booking`, `Kirala.Payment`) korunur.

**b) Catalog: olay üretimi**
- `items` tablosuna `updated_at timestamptz` kolonu (migration; seed `created_at` ile aynı değeri yazar).
- `outbox` tablosu + migration: `id uuid pk`, `type text`, `payload jsonb`, `occurred_at timestamptz`, `published_at timestamptz null`, `attempts int default 0` (Booking/Payment ile aynı şema).
- `CatalogSeed` ürün eklerken `item.upserted` olayını **aynı `SaveChanges`/transaction içinde** outbox'a yazar (AC-1). Payload: `item-upserted.v1.json` (zarf + `itemId, marketId, title, vendorId, price{amount,currency}, imageUrl?, updatedAt`), `producer: "catalog"`, `traceId: "seed"`.
- Paylaşılan yayıncıyı Catalog'a bağla (`Outbox:Enabled`, `RabbitMq:Uri`; test host'unda kapalı).
- Seed zaten çalışmış bir DB'ye ikinci kez olay yazma (idempotent seed ise mevcut idempotency'sini koru).

**c) Testler**
- `CatalogOutboxTests`: AC-1 (ürün + outbox aynı transaction; hata enjekte edilirse ikisi de yok), AC-2 (fake transport ile: ack'ten önce `published_at` null; ack sonrası dolu; başarısız ack'te tekrar denenir), AC-3 (zarf şeması: alan kümesi + `producer=catalog` + `schemaVersion=1`).
- `Kirala.Messaging.Tests`: exchange/kuyruk bildirimi + dispatcher sıralaması (en az 2 test).
- Mevcut 234 test korunur.

## 3. Kapılar
```bash
dotnet build Kirala.slnx
dotnet test Kirala.slnx -v q --nologo     # 234 + yeni testler
```
Env: `DOTNET_CLI_HOME`, `NUGET_PACKAGES`, `KIRALA_TEST_DB`, `KIRALA_TEST_RABBIT` (desktop broker).

## 4. Mutasyon kanıtı (zorunlu)
1. Catalog outbox yazımını transaction dışına al → AC-1 kırmızı.
2. `published_at`'i ack'ten önce yaz → AC-2 kırmızı.
Kodu geri yükle (`git checkout -- <dosya>`), süitenin yeşil olduğunu göster.

## 5. Durma koşulları (Kural 0)
Mevcut Booking/Payment outbox testini değiştirmek gerekirse, şema uyuşmazlığı, paylaşılan kütüphaneye servis-özgü kod girmesi gerekiyorsa → **dur ve sor** (en fazla 3 soru).

## 6. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Mutasyon:
Compose:
Açık sorular/riskler:
```
Commit: `feat(catalog): item.upserted olayı + paylaşılan yayıncı [plan 0008/P4-A]`
