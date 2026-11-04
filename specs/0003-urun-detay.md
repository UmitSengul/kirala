# Spec 0003 — Ürün detayı

> Durum: **taslak** (insan onayı bekliyor). Uygulama: Developer; inceleme: QA.

## Amaç
Vitrindeki bir karta tıklandığında ürünün detay sayfası açılır. Detay, liste ile aynı pazar kuralına uyar: pazar başlığı (`X-Market`) zorunludur ve ürün yalnızca kendi pazarında görünür.

## Sözleşme
`GET /api/items/{id}`

| Girdi | Kural |
|---|---|
| `X-Market` | Zorunlu; `US`, `DE`, `TR`, `RU` (trim + büyük/küçük harf duyarsız) |
| `id` | GUID; geçersizse 404 |

| Durum | Gövde |
|---|---|
| 200 | `{ id, title, price: { amount, currency }, imageUrl }` |
| 400 | ProblemDetails + `code`: `market.required` \| `market.unknown` |
| 404 | ProblemDetails + `code`: `item.not_found` (başka pazarın ürünü de buraya düşer) |

## Kabul kriterleri

| ID | Kriter |
|---|---|
| AC-13 | Kendi pazarında istenen ürün 200 döner; `id`, `title`, `price.amount`, `price.currency`, `imageUrl` alanları doludur. |
| AC-14 | Başka pazarın ürünü istenirse **404** `item.not_found` döner (varlık sızdırılmaz). |
| AC-15 | Var olmayan GUID → 404 `item.not_found`; gövde `application/problem+json`, yığın izi yok. |
| AC-16 | `X-Market` yok → 400 `market.required`; bilinmeyen pazar → 400 `market.unknown`. |
| AC-17 | GUID olmayan `id` (`abc`, boş segment) → 404 `item.not_found`. |
| AC-18 | GUID büyük/küçük harf ve `{}` biçimiyle de çözümlenir (aynı ürün, 200). |

## Kapsam dışı
- Müsaitlik/tarih, rezervasyon, satıcı bilgisi (Availability + Booking servisleri).
- Görsel galerisi; tek `imageUrl`.
- SEO meta etiketleri (ayrı dilim).

## Testler
`ItemDetailTests`: AC başına bir test; AC-16 ve AC-17 teori (teori) olarak sınır değerlerle.
