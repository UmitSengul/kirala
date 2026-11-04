# 0004 — Ürün listesi sayfası ve sayfalama (P1)

> Durum: UYGULANDI (P1). Kanıt aşağıda.

## Intent
Müşteri ana sayfadaki vitrinin ötesine geçip **tüm** ekipmanları sayfa sayfa gezebilsin. Liste yalnız seçili pazarın ürünlerini gösterir; sayfa numarası URL'de yaşar (paylaşılabilir, geri tuşuyla uyumlu).

## Requirements (davranış)
- `/[locale]/items` 6 ürün gösterir; her kart detay sayfasına bağlanır.
- `?page=N` ile sayfalar arası gezinilir; geçersiz `N` → 1. sayfa.
- Aralık dışı sayfa → boş durum + 1. sayfaya dönüş bağlantısı.
- Yalnız aktif pazarın ürünleri listelenir (pazar çerezden gelir).
- Dört dilde metin.

## Constraints
- Sunucu bileşeni; veri `fetchItems` ile, `cache: "no-store"`.
- Yeni paket yok; mevcut Tailwind + next-intl deseni.
- **`items/` altına `loading.tsx` konmaz**: `items/[id]` 404'ünü 200'e çevirir (bkz. INC-12). Liste için ayrı iskelet gerekirse route group ile yapılır.
- KAPSAM DIŞI: arama, filtre, sıralama, sayfa boyutu seçici, sonsuz kaydırma.

## Context
- `specs/0002-catalog-items.md` (API), `docs/frontend.md`, ADR-0005 (pazar/dil).
- Seed: her pazarda 9 ürün → 6 + 3 (iki sayfa).

## Acceptance Criteria
| ID | Kriter | Doğrulama |
|---|---|---|
| AC-1 | `/de/items` → 200, 6 kart, "Sayfa 1 / 2" | curl + DOM |
| AC-2 | `/de/items?page=2` → 3 kart, "Sayfa 2 / 2", "sonraki" pasif | curl + DOM |
| AC-3 | `?page=0`, `?page=abc`, `?page=-1` → 1. sayfa içeriği (200, 6 kart) | curl |
| AC-4 | `?page=99` → boş durum + "1. sayfaya dön" bağlantısı (`?page=1`) | curl |
| AC-5 | Kartlar `/de/items/<guid>` bağlantısı taşır | curl |
| AC-6 | Yalnız pazarın ürünleri: DE listesinde tüm fiyatlar `€`, `/en/items`'te `$` | curl |
| AC-7 | 4 dilde başlık/etiket metinleri (`/en`,`/de`,`/tr`,`/ru`) | curl |
| AC-8 | Sayfalama bağlantıları `?page=` taşır; 1. sayfada "önceki" pasif | curl |

## Definition of Done
- [x] AC-1…AC-8 doğrulandı (kanıt: curl çıktıları)
- [x] `npm run build` hatasız (`/[locale]/items` dinamik rota olarak listelendi)
- [x] Yalnız `frontend/` (+ sayfalama için seed, bkz. 0002 rev 3)
- [x] Mevcut sayfalar bozulmadı (ana sayfa 200, detay 200/404)

## Verification Evidence
`curl` (Next.js `:3000`, Catalog API `10.200.0.2:5080`, `market` çerezi ile):

| İstek | Durum | Kart | Etiket |
|---|---|---|---|
| `/de/items` | 200 | 6 | `Seite 1 von 2` |
| `/de/items?page=2` | 200 | 3 | `Seite 2 von 2` |
| `/de/items?page=0` / `abc` / `-1` | 200 | 6 | `Seite 1 von 2` |
| `/de/items?page=99` | 200 | 0 | "Keine Ausrüstung auf dieser Seite" + "Zurück zu Seite 1" |
| `/en/items`, `/tr/items`, `/ru/items` | 200 | 6 | `Page 1 of 2`, `Sayfa 1 / 2`, `Страница 1 из 2` |

- Pazar filtresi: `market=DE` çerezinde linkler `1111…`, `market=US` çerezinde `2222…`.
- Para biçimi: `de` → `45,00 €`, `tr` → `€45,00`, `us` → `50,00 $` (pazar para birimi, çeviri yok).
- Sayfalama linkleri: `href="/de/items?page=2"`, 1. sayfada "← Zurück" pasif (`aria-disabled`).
- Regresyon: detay `200`, yanlış pazarda detay `404`, ana sayfa `200`.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | 1 (ilk yazımda tamamlandı) |
| Düzeltme turu | 0 |
| Bulgu gerçek/gürültü | 1 / 0 (seed 3→9 zorunlu oldu; P_4 görsel testi varsayımı kırıldı) |
| Regresyon | 0 |
| Kaçan hata | 0 |
