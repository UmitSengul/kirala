# Paket P4-B — Search tüketicisi: Mongo read model + inbox + DLQ

> Şablon: `docs/agent-brief.md`. Kararlar: D-P4-4…D-P4-7, D-P4-9, D-P4-10, D-P4-12.
> **Bağımlılık: P4-A merge edilmiş olmalı** (`item.upserted` olayı + `Kirala.Messaging`).

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0008-search-index.md` AC-5…AC-10.
- **Yazma izni:** `src/Services/Search/`, `tests/Search.Tests/`, `src/Shared/Kirala.Messaging/Consumer/` (yalnız tüketici altyapısı eklemek için), `Kirala.slnx`, `Directory.Packages.props` (yalnız `MongoDB.Driver` — onaylı).
- **Okuma:** spec/plan 0008, `docs/contracts/events/item-upserted.v1.json`, `Kirala.Messaging` yayıncı tarafı, P3b dispatcher deseni, Catalog `ItemsEndpoints` (backfill kaynağı).

## 2. Yapılacak

**a) Servis iskeleti `Search.Api`**
- Minimal API + `MongoDB.Driver`; `MongoDbContext` (koleksiyonlar: `items`, `inbox`).
- `Money` Mongo'da **`Decimal128`** (asla `double`); okurken `decimal`'e çevir.
- `TimeProvider` (asla `DateTime.UtcNow`); ISO pazar kodları (`US/DE/TR/RU`).
- `/health` (liveness) + `Search__...` ayarları; `Catalog__BaseUrl`, `RabbitMq__Uri`, `ConnectionStrings__Search`, `Search__BackfillOnStartup`.

**b) Tüketici (D-P4-5)**
- Kuyruk `search.item-upserted`, `kirala.events` exchange'ine `item.upserted` routing key ile bağlı; `basicQos(prefetch=10)`; manuel ack.
- Akış: payload deserialize → **`updatedAt` guard'lı upsert** (`items._id = itemId`; mevcut doküman daha yeni ise yazma) → `inbox` insert (`_id = eventId`) → ack.
- Inbox'ta `eventId` varsa işleme **yok**, ack + `search.inbox_duplicates_total`.
- Deserialize/işleme hatası: `attempts` başlığı +1, ana kuyruğa yeniden (kısa bekleme); `attempts >= 3` → `search.item-upserted.dlq` (header: `x-original-queue`, `x-reason`), `search.dlq_total`.

**c) DLQ replay (yalnız Development)**
- `POST /api/search/admin/replay-dlq`: DLQ'daki tüm mesajları ana kuyruğa taşır, `{ "replayed": n }`. Production'da `400 admin.not_allowed` (D-P4-6).
- Replay edilen mesajda `attempts` **sıfırlanır** (plan D-P4-6'daki tuzak: aynı bozuk mesaj süresiz dönebilir — kabul, dev-only).

**d) Backfill (D-P4-7)**
- `Search__BackfillOnStartup=true` ve `items` boşsa: dört pazar için `GET {Catalog__BaseUrl}/api/items?page=N&pageSize=100` (+`X-Market`) sayfaları çekilir, `updatedAt = created_at` kabul edilir, idempotent upsert; `search.backfill_items_total`.
- Catalog erişilemezse servis **ayakta kalır**, hata loglanır, boş indeksle devam eder (ikinci fırsat: bir sonraki açılış).

**e) Testler (gerçek Mongo + gerçek RabbitMQ)**
- `KIRALA_TEST_MONGO` (yoksa **açık hata**, sessiz atlama yok): test başına `search_test_<12hex>` DB, sonunda drop.
- Kuyruk adlarına test son eki; DLQ testi kendi kuyruğunu kurar ve temizler.
- AC-5…AC-10 için birer test; AC-6'da ayrıca `inbox` koleksiyonunda not sayısı; AC-7'de eski `updatedAt` ile yayınlayıp indeksin değişmediğini doğrula.

## 3. Kapılar
```bash
dotnet build Kirala.slnx
dotnet test tests/Search.Tests/Search.Tests.csproj -v q --nologo
dotnet test Kirala.slnx -v q --nologo     # 234 + yeni testler
```
Env: `KIRALA_TEST_DB`, `KIRALA_TEST_RABBIT`, `KIRALA_TEST_MONGO=mongodb://10.200.0.2:27017`.

## 4. Mutasyon kanıtı (zorunlu)
1. Inbox unique index'i kaldır → AC-6 kırmızı.
2. `updatedAt` guard'ını kaldır → AC-7 kırmızı.
3. DLQ eşiğini 3'ten 1'e indir → AC-8 kırmızı (mesaj ilk denemede DLQ'ya düşer, test "sonraki mesaj işlendi" beklentisini bozar).
Kodu geri yükle (`git checkout -- <dosya>`), süitenin yeşil olduğunu göster.

## 5. Durma koşulları (Kural 0)
Mongo'da para/`Decimal128` davranışı belirsizliği, kuyruk adı çakışması, `Kirala.Messaging`'e yayıncı-tarafı değişikliği gerektiren bir ihtiyaç → **dur ve sor** (en fazla 3 soru).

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
Commit: `feat(search): item.upserted tüketicisi, inbox ve DLQ [plan 0008/P4-B]`
