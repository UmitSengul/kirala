# Paket P4-C — Arama API'si + compose + smoke

> Şablon: `docs/agent-brief.md`. Kararlar: D-P4-8, D-P4-9, D-P4-11.
> **Bağımlılık: P4-B merge edilmiş olmalı** (Mongo indeksi + backfill).

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0008-search-index.md` AC-11…AC-16.
- **Yazma izni:** `src/Services/Search/` (API kısmı), `tests/Search.Tests/`, `deploy/compose/compose.yaml`, `scripts/search-smoke.sh` (yeni), `Kirala.slnx`.
- **Okuma:** `docs/contracts/openapi/search.yaml`, spec/plan 0008, Catalog `ItemsEndpoints` (pazar/doğrulama deseni).

## 2. Yapılacak
1. **`GET /api/search/items`** — `X-Market` (zorunlu), `q` (≤100), `page` (≥1), `pageSize` (1…50); `updatedAt` azalan; `{items, page, pageSize, totalCount}`. `q` boş/verilmezse pazarın tümü (`$text` kullanılmaz).
2. **`GET /api/search/items/{id}`** — pazar kontrolü; başka pazarın ürünü veya yok → `404 item.not_found` (varlık sızdırmaz).
3. **Doğrulama** — Catalog deseniyle: `X-Market` yok/geçersiz → `400 market.invalid`; sayısal sınırlar → `400 request.invalid` (alan adları `details` içinde).
4. **Metrikler** — `search.indexed_total`, `search.inbox_duplicates_total`, `search.dlq_total`, `search.backfill_items_total` (Meter adı `Kirala.Search`).
5. **Compose** — `search` servisi: `ConnectionStrings__Search=mongodb://mongo:27017`, `RabbitMq__Uri`, `Catalog__BaseUrl=http://catalog:8080`, `Search__BackfillOnStartup=true`, `depends_on mongo/rabbitmq/catalog healthy`, host portu **5086**; Dockerfile (`EXPOSE 8080`).
6. **`scripts/search-smoke.sh`** — `health` → `q=kamera` (DE) sonuç var → pazar filtresi (US'ta aynı sorgu DE ürünü döndürmüyor) → `page=0` 400 → bilinmeyen pazar 400 → tekrar koşu güvenli.

## 3. Testler
- AC-11/12/13/14: `SearchQueryTests` — gerçek Mongo (P4-B'nin test altyapısı), TestServer; sınır değerleri tablosu eksiksiz (0/1/max/max+1).
- AC-16: tam süite (234 + yeni) yeşil; mevcut testler değişmez.
- Compose smoke AC-15 lead'de koşulacak; script `bash -n` temiz olmalı.

## 4. Mutasyon kanıtı (zorunlu)
1. Pazar filtresini kaldır → AC-12 kırmızı.
2. `pageSize` üst sınırını kaldır → AC-13 kırmızı.
Kodu geri yükle (`git checkout -- <dosya>`), süitenin yeşil olduğunu göster.

## 5. Durma koşulları (Kural 0)
Sözleşme ile çelişki, compose port çakışması (host 5086/container 8080), kapsam dışı dosya → **dur ve sor** (en fazla 3 soru).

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
Commit: `feat(search): arama API'si ve compose kablolaması [plan 0008/P4-C]`
