# 0002 — Catalog: Ürün listesi (P1 ilk dilim)

## Intent
Müşteri seçtiği pazardaki ekipmanları sayfalar halinde görebilsin. Bu dilim yalnızca okuma yolunu, pazar filtresini ve doğrulamayı kanıtlar; kalıcılık, arama, kimlik ve detay sonraki dilimlerdedir.

## Requirements (davranış)
- `GET /api/items` minimal API.
- Pazar `X-Market` başlığından gelir; `US`, `DE`, `TR`, `RU`.
- Yanıt: `items[]`, `page`, `pageSize`, `totalCount`.
- Her ürün: `id`, `title`, `price { amount, currency }`.
- Veri kaynağı bu dilimde **in-memory seed** (kalıcılık sonraki dilim).
- Hata: RFC 7807 `application/problem+json` + `code` + `errors`.

## Constraints
- Minimal API; controller yok.
- Para `decimal` + `currency`; `double`/`float` yok.
- `DateTime.UtcNow` yok (bu dilimde zaman kullanılmıyor).
- `X-Market` case-insensitive, trim.
- Sayfalama: `page` ≥1, `pageSize` 1–100; varsayılan 1/20.
- KAPSAM DIŞI: DB/EF, arama, sıralama, detay ucu, kimlik, i18n, görsel.

## Context
- `docs/conventions.md`, `docs/contracts/openapi/catalog.yaml`, ADR-0005 (pazar/dil).

## Seed
| Pazar | Para | Ürünler |
|---|---|---|
| DE | EUR | Kamera 45 · Çadır 18 · Drone 90 · Beamer 35 · Kajak 27 · Fahrrad 24 · Grill 15 · Lautsprecher 9 · Schlafsack 7 |
| US | USD | Camera 50 · Tent 20 · Drone 95 · Tripod 14 · Projector 38 · Kayak 30 · Bike 26 · Grill 16 · Speaker 11 |
| TR | TRY | Kamera 1500 · Çadır 600 · Drone 2800 · Tripod 420 · Projeksiyon 1150 · Kano 900 · Bisiklet 780 · Mangal 350 · Hoparlör 300 |
| RU | RUB | Камера 4500 · Палатка 1800 · Дрон 8500 · Штатив 1300 · Проектор 3400 · Каяк 2700 · Велосипед 2400 · Гриль 1100 · Колонка 950 |

> **rev 3 (P1):** Her pazarda 9 ürün. Gerekçe: `specs/0004-*` liste sayfası gerçek sayfalama göstermeli (6 + 3); 3 ürünle sayfalama testi boş olurdu.

> **rev 4 (P3-C):** `vendorId` eklendi. Gerekçe: `booking-confirmed.v1` olayı `vendorId` **zorunlu** kılıyor, Catalog'da satıcı kavramı yoktu (plan D-P3-8). Pazar başına tek demo satıcı (sabit GUID); gerçek satıcı yönetimi kapsam dışı. Liste ve detay yanıtlarına `vendorId` eklenir; web istemcisi alanı yok sayar.

## Acceptance Criteria
| ID | Kriter |
|---|---|
| AC-1 | `X-Market: DE` + parametresiz → 200; page=1, pageSize=20, totalCount=9 |
| AC-2 | `pageSize=101` → 400 `request.invalid` + `errors.pageSize` |
| AC-3 | `page=0` veya `pageSize=0` → 400 + ilgili `errors` alanı |
| AC-4 | `X-Market` yok → 400 `market.required`; `XX` → 400 `market.unknown` |
| AC-5 | Para `amount` (number) + `currency`; DE:EUR, US:USD, TR:TRY, RU:RUB |
| AC-6 | Yalnız istenen pazar; DE `pageSize=2` → 2 öğe, totalCount=9 |
| AC-7 | Hata `application/problem+json`; `code` + `title`; stack trace yok |
| AC-8 | `X-Market: " de "` → 200 (trim + case-insensitive) |
| AC-9 | `page=abc` veya `pageSize=abc` → 400 + `errors.<alan>` |
| AC-10 | `page=999` ve `page=2147483647` → 200 + boş `items`, totalCount doğru |
| AC-11 | Controller yok; `double`/`float` para yok; testler davranışa dayanır |
| AC-12 | Sınır değer testleri: 0, 1, 100, 101, `int.MaxValue` |
| AC-13 | Her ürün yanıtında `vendorId` (UUID) var; liste ve detayda aynı değer; boş/`0000…` değil |
| AC-14 | `vendorId` pazarın satıcısıyla eşleşir (DE/US/TR/RU ayrı satıcı); iki pazar aynı satıcıyı paylaşmaz |

## Definition of Done
- [x] AC-1…AC-12 testli ve yeşil (P1)
- [x] AC-13/AC-14 testli ve yeşil (P3-C, `0f296c8`)
- [ ] Build + test yeşil
- [ ] Yalnız `src/Services/Catalog/**` + `tests/Catalog.Tests/**` değişti
- [ ] AC↔test tablosu raporlandı
- [ ] Kanıt: build/test çıktısı + diff

## Verification Evidence
- P1: `./scripts/test.sh` → 46/46; `/items` sayfası gerçek veriyle (06-03-2026 kaydı §3).
- P3-C (`0f296c8`, merge `7f0db7a`): Catalog **61/61** (46 → 61, +15). Bağımsız lead koşusu: 61/61, 20 s.
- Migration gerçek Postgres'te: `\d items` → `vendor_id uuid NOT NULL`; backfill 9/9/9/9 (36); Down → kolon yok; `has-pending-model-changes` temiz.
- Pazar satıcıları: DE `…0001`, US `…0002`, TR `…0003`, RU `…0004` (sabit).

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | 4 (rev 3: 9 ürün; rev 4: `vendorId`) |
| Düzeltme turu | 0 (P3-C) |
| Bulgu gerçek/gürültü | 0 / 0 (P3-C) |
| Regresyon | 0 (46 mevcut test değişmeden) |
| Kaçan hata | 0 |
