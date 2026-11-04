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
| DE | EUR | Kamera 45.00 · Çadır 18.00 · Drone 90.00 |
| US | USD | Camera 50.00 · Tent 20.00 |
| TR | TRY | Kamera 1500.00 · Çadır 600.00 |
| RU | RUB | Камера 4500.00 · Палатка 1800.00 |

## Acceptance Criteria
| ID | Kriter |
|---|---|
| AC-1 | `X-Market: DE` + parametresiz → 200; page=1, pageSize=20, totalCount=3 |
| AC-2 | `pageSize=101` → 400 `request.invalid` + `errors.pageSize` |
| AC-3 | `page=0` veya `pageSize=0` → 400 + ilgili `errors` alanı |
| AC-4 | `X-Market` yok → 400 `market.required`; `XX` → 400 `market.unknown` |
| AC-5 | Para `amount` (number) + `currency`; DE:EUR, US:USD, TR:TRY, RU:RUB |
| AC-6 | Yalnız istenen pazar; DE `pageSize=2` → 2 öğe, totalCount=3 |
| AC-7 | Hata `application/problem+json`; `code` + `title`; stack trace yok |
| AC-8 | `X-Market: " de "` → 200 (trim + case-insensitive) |
| AC-9 | `page=abc` veya `pageSize=abc` → 400 + `errors.<alan>` |
| AC-10 | `page=999` ve `page=2147483647` → 200 + boş `items`, totalCount doğru |
| AC-11 | Controller yok; `double`/`float` para yok; testler davranışa dayanır |
| AC-12 | Sınır değer testleri: 0, 1, 100, 101, `int.MaxValue` |

## Definition of Done
- [ ] AC-1…AC-12 testli ve yeşil
- [ ] Build + test yeşil
- [ ] Yalnız `src/Services/Catalog/**` + `tests/Catalog.Tests/**` değişti
- [ ] AC↔test tablosu raporlandı
- [ ] Kanıt: build/test çıktısı + diff

## Verification Evidence
- ...

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | |
| Düzeltme turu | |
| Bulgu gerçek/gürültü | |
| Regresyon | |
| Kaçan hata | |
