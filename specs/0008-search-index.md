# 0008 — Search: arama read model'i, tüketici + inbox, DLQ (P4)

> Durum: **taslak rev 1** — insan onayı bekliyor (plan: `specs/plans/0008-plan.md`, D-P4-*).
> Bu dilim, P3b'de yazılan olayların **ilk gerçek tüketicisini** ve P3b'de söz verilen
> `inbox`/DLQ/replay parçalarını getirir. Aynı zamanda **ilk Catalog olayını** üretir.

## Intent
Müşteri "kamera" yazınca o pazardaki ekipmanı bulabilsin. Arama, Catalog'a her istekte yük bindirmeden,
**olaylarla beslenen bir read model** üzerinden çalışsın; aynı olay iki kez gelse bile sonuç değişmesin,
bozuk bir mesaj tüketiciyi kilitlemesin (ölü mektup kuyruğu + geri oynatma).

Başarı: Catalog ürünü yayınlandığında arama indeksine düşer (aynı transaction'dan çıkan olayla); aynı olay 20 kez
gelse de indekste tek doküman ve tek inbox kaydı olur; bozuk mesaj servisi durdurmaz, DLQ'ya düşer ve
düzeltildikten sonra geri oynatıldığında indekse işlenir; pazar dışı ürün hiçbir sorguda görünmez.

Bilinçli olarak yapılmayacak: müsaitlik (tarih aralığı) filtresi, sıralama seçenekleri, eş anlamlı/öneri,
Meilisearch/Elastic, UI arama kutusu (P7), çoklu dilde ürün çevirisi (Catalog'da yok), Catalog yazma API'si.

## Requirements (davranış)
- Ürün oluşturulduğunda/güncellendiğinde Catalog `item.upserted` olayını **kendi outbox'ına, aynı transaction'da** yazar; ayrı yayıncı gönderir.
- Search bu olayı tüketip Mongo'daki `items` koleksiyonuna **tam anlık görüntü** olarak yazar (upsert by `itemId`).
- Tüketici **idempotenttir**: `eventId` inbox'ta tekildir; aynı olay ikinci kez işlenmez.
- **Son yazan kazanır:** `updatedAt` daha eski olan olay indeksi geriye çekmez (olay sırası garanti değil).
- İşlenemeyen mesaj 3 denemeden sonra `search.item-upserted.dlq` kuyruğuna taşınır; ana kuyruk akmaya devam eder.
- DLQ'daki mesajlar (yalnız Development) bir uçla ana kuyruğa geri oynatılabilir.
- Servis ilk açılışta indeks boşsa Catalog REST'inden **backfill** yapar (pazar pazar, sayfalı).
- Arama REST ile sunulur: metin (`q`), pazar (`X-Market`), sayfalama; pazar dışı ürün sorgu sonucuna **girmez**.

## Constraints
- **Depo:** Search yalnız **MongoDB 8** kullanır (ADR-0004, `docs/architecture.md` §5); Postgres/EF yok.
- **Para:** `amount` + `currency`, Mongo'da `decimal` (Bson `Decimal128`); `double`/`float` yasak.
- **Zaman:** `TimeProvider`; `DateTime.UtcNow` yasak.
- **Mesajlaşma:** RabbitMQ 4, exchange `kirala.events` (topic, durable), routing key = olay tipi, at-least-once, publisher confirms.
- **Paylaşım:** Yayıncı/tüketici altyapısı `src/Shared/Kirala.Messaging` altında; servisler kopya taşımaz (borç #22 kapanır).
- **Minimal API**, RFC 7807 + `code`; Türkçe metin yok.
- **KAPSAM DIŞI:** müsaitlik filtresi, sıralama, öneri/eş anlamlı, UI, ürün çevirisi, Catalog yazma API'si, Meilisearch.

## Context
- ADR-0002 (senkron/asenkron), ADR-0004 (veri sahipliği).
- P3b: `specs/0006-outbox-publisher.md` — "tüketici servisleri ve inbox (P4), DLQ/replay (P4)" sözü burada yerine getirilir.
- Sözleşmeler: yeni `docs/contracts/events/item-upserted.v1.json`, `docs/contracts/openapi/search.yaml`.
- Mevcut olaylar: `booking.confirmed/cancelled`, `payment.captured/refunded` (Search bunları **tüketmez**; kapsam dışı).

## Acceptance Criteria

### Catalog olayı (P4-A)
| ID | Kriter | Test |
|---|---|---|
| AC-1 | Seed çalıştığında her ürün için `item.upserted` outbox satırı **ürünle aynı transaction'da** yazılır | `CatalogOutboxTests.AC_1_seed_ile_ayni_transactionda` |
| AC-2 | Yayıncı olayı `kirala.events`'e routing key = tip ile gönderir; `published_at` yalnız broker ack'inden sonra yazılır | `CatalogOutboxTests.AC_2_yayin_ack_sonrasi` |
| AC-3 | Zarf/payload `item-upserted.v1.json` şemasına birebir uyar (alan kümesi + `producer=catalog`) | `CatalogOutboxTests.AC_3_zarf_semaya_uyar` |
| AC-4 | Paylaşılan `Kirala.Messaging` kullanılır; Booking/Payment'taki kopya yayıncı kodu kaldırılır ve **mevcut 234 test** bozulmaz | `Kirala.Messaging.Tests` + tam süite |

### Tüketici + inbox + DLQ (P4-B)
| ID | Kriter | Test |
|---|---|---|
| AC-5 | Olay tüketilir → Mongo `items` dokümanı yazılır (`marketId`, `title`, `price`, `updatedAt`, `indexedAt`) | `SearchConsumerTests.AC_5_olay_indekse_yazilir` |
| AC-6 | Aynı olay iki kez → tek doküman, tek inbox kaydı; ikinci işleme yok (`inbox_duplicates_total`) | `AC_6_ayni_olay_tek_kez` |
| AC-7 | `updatedAt` daha eski olan olay indeksi geriye çekmez | `AC_7_eski_olay_yok_sayilir` |
| AC-8 | Zehirli mesaj 3 denemede `search.item-upserted.dlq`'ya düşer; sonraki mesaj işlenir; servis ayakta | `AC_8_zehirli_mesaj_dlq` |
| AC-9 | DLQ replay (Development) → mesaj ana kuyruğa döner ve indekse işlenir; Production'da `400 admin.not_allowed` | `AC_9_dlq_replay`, `AC_9_replay_production_yok` |
| AC-10 | İndeks boşken açılışta Catalog REST'ten backfill: her pazarın tüm ürünleri indekste, tekrar açılışta çoğalmaz | `AC_10_backfill_bos_indeks` |

### Arama API'si (P4-C)
| ID | Kriter | Test |
|---|---|---|
| AC-11 | `GET /api/search/items?q=` başlıkta eşleşen ürünleri döner; `totalCount` doğru | `SearchQueryTests.AC_11_metin_aramasi` |
| AC-12 | Pazar filtresi: `X-Market: DE` iken US ürünü **hiçbir** sorguda dönmez; `q` boşsa pazarın tümü | `AC_12_pazar_filtresi` |
| AC-13 | Sınır değerler: `page=0/-1`, `pageSize=0/51`, `q` 101 karakter → `400 request.invalid` (`errors` alanında); `X-Market` yok/boş/bilinmeyen → `400 market.invalid`; `us` kabul (Catalog deseni) | `AC_13_sinir_degerler` |
| AC-14 | `GET /api/search/items/{id}`: yok → `404 item.not_found`; başka pazarın ürünü → `404` (varlık sızmaz) | `AC_14_detay_404` |
| AC-15 | Compose: `search` servisi healthy; uçtan uca Catalog seed → olay → indeks → arama sonucu | Lead canlı smoke |
| AC-16 | Mevcut 234 test korunur (Catalog 61 + Availability 57 + Payment 33 + Booking 83) | Tam süite |

## Sınır değerleri (testte ayrıca)
| Alan | Değerler |
|---|---|
| `page` | 0, 1, -1, `abc`, 999 |
| `pageSize` | 0, 1, 50, 51 |
| `q` | `""`, tek karakter, 100, 101 karakter, Türkçe/umlaut (`kamera`, `Küche`) |
| `X-Market` | yok, boş, `US/DE/TR/RU`, `us`, `GB` |
| event | aynı `eventId` ×2, aynı `itemId` farklı `updatedAt`, bozuk payload |
| deneme | 1, 2, 3 (DLQ eşiği) |

## Revizyonlar
| Rev | Tarih | Değişiklik | Neden |
|---|---|---|---|
| 1 | 2026-11-05 | İlk taslak | — |

## Definition of Done
- [x] AC-1…AC-16 testli ve yeşil
- [x] `dotnet test Kirala.slnx` yeşil; mevcut 234 test zayıflatılmadı → P4 sonunda **257/257**
- [x] Mutasyon: inbox dedupe kaldırılınca AC-6 kırmızı (`_id = eventId` olduğu için index literal drop edilemez — eşdeğer mutasyon kabul)
- [x] Mutasyon: `updatedAt` guard'ı kaldırılınca AC-7 kırmızı; inbox dedupe kaldırılınca AC-6 kırmızı; DLQ eşiği 1 olunca AC-8 kırmızı
- [x] Mutasyon: `published_at` ack öncesine alınınca AC-2 kırmızı; head-of-line kaldırılınca `AC_4_yayin_sirasi` kırmızı
- [x] Mutasyon: Catalog outbox yazımı transaction dışına alınınca AC-1 kırmızı
- [x] Mongo 8'de gerçek `items`/`inbox` koleksiyonları; `decimal` Decimal128, tarihler **BSON date** (INC-41)
- [x] `Kirala.Messaging` paylaşımlı; Booking/Payment kopyaları kaldırıldı (borç #22 kapandı)
- [x] Compose: `search` servisi + mongo/rabbitmq/catalog healthy bağımlılığı; host portu **5086**; `scripts/search-smoke.sh` PASS
- [x] Lead: runbook + projectstatus + kalibrasyon + tag `p4a`/`p4b`/`p4c`

## Verification Evidence
### P4-C (arama API'si + smoke, 2026-11-05)
- Build/test: lead bağımsız **257/257** (Catalog 64 + Availability 57 + Payment 33 + Booking 83 + Messaging 4 + Search 16).
- Mutasyon (lead yeniden koştu): pazar filtresi `Filter.Empty` → AC-12'nin iki testi kırmızı; `MaxPageSize = int.MaxValue` → AC-13 kırmızı.
- Gerçek uçtan uca (desktop, canlı): `scripts/search-smoke.sh` **PASS** — health → DE indeksi 9 → `q=kamera` 1 sonuç → `q=kamera` (US) 0 (DE sızmıyor) → `q=` pazarın tümü 9 → `page=0` 400 `request.invalid` → `X-Market: GB` 400 `market.invalid` → DE detay 200 → US detay 404. İkinci koşu (temiz indeks) yine PASS.
- Canlı olay→arama zinciri: `kirala.events`'e yayınlanan `item.upserted` → tüketici indekse yazdı → `GET /api/search/items?q=Uctan` **1 sonuç**, tutar `33.3` (Decimal128→decimal), detay 200 ISO-8601 tarihli; hata gövdesi `errors.pageSize=[out_of_range]`.
- **Lead bulgusu:** hata ayrıntıları `details` alanındaydı; `docs/conventions.md` ve Catalog deseni `errors` kullanıyor → `errors`'a çekildi, testler güncellendi (`7371035`).
- AC-13 spec metni `market.invalid` olarak netleştirildi (pazar hataları ayrı kod; sayısal sınırlar `request.invalid`).

### P4-B (tüketici + inbox + DLQ, 2026-11-05)
- Build/test: lead bağımsız koşusu **252/252** (Catalog 64 + Availability 57 + Payment 33 + Booking 83 + Messaging 4 + Search 11).
- Mutasyon (lead yeniden koştu, `git checkout --` ile geri alındı):
  1. Inbox dedupe kapatıldı (`InboxContainsAsync → false`) → `AC_6_ayni_olay_tek_kez` kırmızı.
  2. `updatedAt` guard'ı (`Filter.Lte`) kaldırıldı → `AC_7_eski_olay_yok_sayilir` kırmızı.
  3. `Search:MaxAttempts` 3→1 (appsettings; options varsayılanı yetmiyor, config eziyor) → `AC_8_zehirli_mesaj_dlq` kırmızı.
  4. **Lead bulgusu:** tarih serializer'ı kaldırıldı → yeni `BsonType.DateTime` iddiası kırmızı (aşağıdaki INC-41).
- Gerçek Mongo + broker (desktop, canlı): `kirala_search` boşaltılıp servis yeniden başlatıldı → backfill **36 ürün** (dört pazar), `price.amount` `$numberDecimal`, tarihler `ISODate`. Aynı `eventId` iki kez yayınlandı → **1 item, 1 inbox** (dedupe). Bozuk mesaj 3 denemede DLQ'ya (`attempts=3`, `x-original-queue`, `x-reason`); `POST /admin/replay-dlq` → `{"replayed":1}`, mesaj yine bozuk olduğu için DLQ'ya döndü. DLQ temizlendi.
- Compose: `search` bloğu mongo/rabbitmq/catalog healthy bağımlılığıyla ayağa kalktı (`healthy`, `/health` 200) — host portu P4-C'de kalıcı olacak.

### P4-A (Catalog olayı + paylaşılan yayıncı, 2026-11-05)
- Build/test: `dotnet build Kirala.slnx` 0/0. Lead bağımsız koşusu: **241/241** (Catalog 64 + Availability 57 + Payment 33 + Booking 83 + Messaging 4). Mevcut 234 testin hiçbirine dokunulmadı.
- Mutasyon (lead yeniden koştu, `git checkout --` ile geri alındı):
  1. Seed'de ürünler ayrı, olaylar ayrı `SaveChanges` → `AC_1_seed_ile_ayni_transactionda` kırmızı.
  2. Dispatcher `published_at`'i yayından önce yazdı → `AC_2_yayin_ack_sonrasi` kırmızı (`BeforeAck` kontrolü: satır null olmalıydı).
  3. Head-of-line `break` kaldırıldı → `AC_4_yayin_sirasi_ve_ilk_hata_turu_durdurur` kırmızı.
- Gerçek DB + broker (desktop, canlı): `kirala.events`'e geçici kuyruk bağlandı (`verify-item-upserted`, routing key `item.upserted`) → Catalog yeni imajla yeniden başlatıldı → `catalog.seed.completed events=36` → `outbox.published count=20` + `count=16` → DB'de `outbox` 36 satır, **36'sının `published_at` dolu** → geçici kuyrukta **36 mesaj**. Kuyruktan alınan bir zarf sözleşmeyle birebir: `type=item.upserted`, `producer=catalog`, `schemaVersion=1`, `occurredAt`=üretim anı, `payload.updatedAt=2026-01-01` (seed), `price{amount,currency}`, `marketId=TR`. Kuyruk silindi (temizlik).
- Regresyon: Catalog refactor'ından sonra `booking-smoke.sh` **PASS** (create → Confirmed → cancel → Cancelled).
- **Bulunan hata (lead):** seed olaylarının `occurredAt`'i `item.UpdatedAt` (2026-01-01) kullanıyordu → `outbox.pending_age_seconds` ~10 ay raporlardı. Düzeltildi: `occurredAt`=TimeProvider `now`, `payload.updatedAt`=kaynak değişiklik zamanı (INC-39).

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | 2 (rev 2: AC-13'te `market.invalid` ayrımı) |
| Düzeltme turu | 4 (P4-A occurredAt; P4-B tarih tipi + test izolasyonu; P4-C `errors` alanı) |
| Bulgu gerçek/gürültü | 5 / 0 (INC-39 occurredAt, INC-41 BSON tarih, INC-42 test kirliliği, `errors` alanı, AC-13 çelişkisi) |
| Regresyon | 0 (234 → 257, mevcut testler korundu) |
| Kaçan hata | Tarihlerin alt belge olarak saklanması (testler tip kontrol etmiyordu); test trafiğinin canlı kuyruğu kirletmesi |
