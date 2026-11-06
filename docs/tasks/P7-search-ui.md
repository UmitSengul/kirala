# Paket P7 — Arama arayüzü

> Şablon: `docs/agent-brief.md`. Spec: `specs/0011-search-ui.md` (AC-1…AC-8).
> Plan: `specs/plans/0011-plan.md` (D-P7-1…D-P7-8). **P6-C2 merge edilmiş olmalı** (main `p6c2`).
> Yeni npm bağımlılığı **yok**; yeni backend ucu **yok**.

## 1. Rol ve kapsam
- **Rol:** Frontend developer (Next.js App Router + next-intl).
- **Görev:** `/search` sayfası (gerçek Search API), arama istemcisi, ana sayfa formu, header bağlantısı,
  4 dil metinleri, compose `SEARCH_API_URL`.
- **Yazma izni:** `frontend/**`, `deploy/compose/compose.yaml` (yalnız `web` env).
- **Yazma YASAK:** `docs/`, `specs/`, backend servisleri, `scripts/` (smoke değişmez).
- **Okuma:** `AGENTS.md`, `docs/frontend.md`, `docs/conventions.md`, spec/plan 0011,
  `docs/contracts/openapi/search.yaml`, `frontend/src/lib/{api,catalog,market}.ts`,
  `frontend/src/app/[locale]/items/page.tsx` (desen), `frontend/src/components/{pagination,item-card,ui/*}.tsx`,
  `frontend/src/messages` → `frontend/messages/{en,de,tr,ru}.json`.

## 2. Deliverable

### 2.1 `frontend/src/lib/search.ts`
- `SEARCH_API_URL` (varsayılan `http://localhost:5086`); **`cat` istemcisinden bağımsız** kendi fetch'i
  (base URL farklı). `AbortSignal.timeout(3000)`.
- Tipler: `SearchItem { id, title, price:{amount,currency}, imageUrl, marketId }`,
  `SearchPage { items, page, pageSize, totalCount }`.
- `searchItems(market, locale, q, page)` →
  `{ ok: true; data: SearchPage } | { ok: false; reason: "unavailable" | "too_long" }`.
  - `q` trim; uzunluk > 100 → `too_long` (**fetch yok**, AC-5).
  - Boş `q` → query'ye **eklenmez** (API tüm pazarı döner, AC-2).
  - `X-Market` + `Accept-Language` başlıkları; 5xx/ağ/parse hatası → `unavailable`; 400 → `unavailable`
    (kullanıcıya hata durumu; sessiz boş liste yok).

### 2.2 `frontend/src/app/[locale]/search/page.tsx` (yeni)
- `searchParams: Promise<{ q?: string|string[]; page?: string|string[] }>`.
- `parsePage` items sayfasındaki desenle **birebir** (geçersiz → 1).
- `q` normalize: dizi ise ilk eleman; `trim`.
- Durumlar: sonuç var → `ItemCard` grid + `Pagination` (query'de `q` korunur) + sonuç sayısı metni;
  boş sorgu → ipucu + tüm liste; sonuç yok → `EmptyState`; `too_long` → hata paneli; `unavailable` →
  `ErrorState` + `retry` bağlantısı (aynı URL).
- Sayfa **her durumda 200** döner (AC-6); `notFound()` yalnız geçersiz locale için (mevcut middleware).
- `export const dynamic = "force-dynamic"` (arama sonucu cache'lenmesin).

### 2.3 `frontend/src/components/pagination.tsx` (genişletme)
- Yeni opsiyonel prop `query?: Record<string, string>`; bağlantılar `/items?page=` yerine
  **`basePath` + `URLSearchParams({ ...query, page })}`** üretir.
- Geriye dönük uyum: `basePath` varsayılan `/items`, `query` varsayılan `{}` → mevcut kullanım aynı çıktı.
- `q` boşsa URL'de `q=` görünmesin.

### 2.4 Ana sayfa formu `frontend/src/app/[locale]/(home)/page.tsx`
- Dekoratif alanlar **kaldırılır** (sabit `İstanbul/Berlin/Moscow/New York` `<select>`, işlevsiz
  "nerede/ne zaman" alanları). Yerine: `<form action="/search" method="get">` + `<input name="q">` +
  submit düğmesi. Metinler `hero`/`search` anahtarlarından.
- `grep -rn 'İstanbul' frontend/src` → **eşleşme yok** (AC-7).

### 2.5 Header + metinler
- `site-header.tsx`: nav'a `Search` bağlantısı (`/search`).
- `frontend/messages/{en,de,tr,ru}.json`: yeni `search` namespace'i —
  `title, subtitle, placeholder, submit, hint, noResults, tooLong, error, retry, resultsCount, page, prev, next`.
  Mevcut anahtarları **silme/değiştirme**; yalnız ekleme.
- `nav.search` anahtarı 4 dilde.

### 2.6 Compose
- `deploy/compose/compose.yaml` `web.environment`: `SEARCH_API_URL: http://search:8080`.

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | canlı: `curl 'http://10.200.0.2:8080/en/search?q=kamera'` → 200 + ürün başlıkları |
| AC-2 | canlı: `?q=` boş → tüm liste + ipucu metni |
| AC-3 | canlı: `?q=zzz-yok-boyle-urun` → 200 + boş durum |
| AC-4 | canlı: `?q=kamera&page=2`, `?page=abc`, `?page=999`; HTML'de `q=kamera` korunmuş |
| AC-5 | canlı: 101 karakter `q` → 200 + "çok uzun"; Search API log/erişim sayacı artmaz |
| AC-6 | canlı: `SEARCH_API_URL` yanlış porta çekilip web yeniden başlatılır → 200 + hata paneli (lead yapar) |
| AC-7 | `grep 'İstanbul'` boş; `de/tr/ru` sayfalarında yerelleşmiş metin |
| AC-8 | `npx tsc --noEmit`, `npm run build`; canlı home/items/item/auth 200 |

## 4. Kapılar
```bash
cd frontend
npx tsc --noEmit
npm run build
cd ..
python3 -c "import json;[json.load(open(f'frontend/messages/{l}.json')) for l in ('en','de','tr','ru')]"
python3 -c "import yaml;yaml.safe_load(open('deploy/compose/compose.yaml'))"
grep -rn 'İstanbul' frontend/src && echo "HATA: hardcoded" || echo "ok: hardcoded yok"
```
Beklenen: `tsc` ve `build` temiz; 4 mesaj dosyası geçerli JSON; hardcoded metin yok.

## 5. Durma koşulları (Kural 0)
- `Pagination`'ı genişletmek `items` sayfasını değiştirmeyi gerektiriyorsa **dur, sor** (geriye dönük
  uyum şart).
- Search API `q` parametresini `X-Market` olmadan reddediyorsa veya beklenmeyen kod dönerse **dur, ölçümü raporla**.
- i18n anahtar şeması mevcut dosyalarla çakışırsa (namespace/kebab) **dur, sor**.
- Kapsam dışı (yeni sayfa/bileşen/bağımlılık, backend değişikliği) gerekiyorsa **dur, sor**.

## 6. Rapor
`tsc`/`build` çıktısı, `git diff --stat main...HEAD`, `git log --oneline main..HEAD`, AC↔kanıt tablosu,
canlı doğrulama için lead'e komutlar (env dahil), sapmalar/riskler. Ekran görüntüsü alınamaz (borç #36).
