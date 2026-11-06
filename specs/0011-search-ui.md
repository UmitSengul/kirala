# 0011 — Arama arayüzü (P7)

> Durum: **UYGULANDI** (2026-11-06; merge `632ddf0`, tag `p7`). Plan: `specs/plans/0011-plan.md` (D-P7-*).
> Bu dilim, P4'te bırakılan "arama API'si var, arayüzü yok" boşluğunu kapatır.

## Intent
P4-C'de `/api/search/items` ucu ve Mongo read model'i çalışıyor; `search-smoke` PASS. Ama kullanıcı
arayüzde arama yapamıyor: ana sayfadaki arama formu **dekoratif** (boş `<input>`, işlevsiz `<select>`,
sabit Türkçe şehir listesi — 4 dilli üründe yanlış) ve `/search` sayfası yok. Bu dilim aramayı gerçek
Search API'sine bağlar, sonuç/sayfalama/boş/hata durumlarını gösterir ve dekoratif formu gerçek yapar.

## Requirements (davranış)
1. `/[locale]/search?q=<metin>&page=<n>` sunucu tarafında render edilir (RSC); istemci durumu yok.
2. Sorgu Search API'sine `X-Market` (çerez/edge başlığı) ve `Accept-Language` (locale) ile gider.
3. Boş/boşluk `q` → pazarın tüm ürünleri listelenir + "aramak için bir şey yaz" yönlendirmesi.
4. Sonuç yok → boş durum (mevcut `EmptyState`); çökme/hata yok.
5. `page` doğrulaması ürün listesiyle aynı desen: geçersiz (<1, sayı değil) → 1; aralık dışı → boş durum
   + ilk sayfa bağlantısı. Sayfalama `q`'yu korur.
6. `q` 100 karakterden uzunsa API'ye **gidilmez**, kullanıcıya "sorgu çok uzun" durumu gösterilir (sessiz
   kesme yok; sözleşme `maxLength: 100`).
7. Search API 5xx/ağ hatası → hata durumu + yeniden dene bağlantısı; sayfa yine **200** (sunucu çökmez).
8. Ana sayfa arama formu gerçek `GET /search` formudur; sabit şehir listesi ve işlevsiz alanlar kaldırılır;
   pazar mevcut `MarketSwitcher` ile seçilir (çerez). Tüm metinler 4 dilde (`messages/{en,de,tr,ru}.json`).
9. Header'a `Search` bağlantısı eklenir.
10. Yeni npm bağımlılığı yok; arama istemcisi mevcut `lib/api.ts` desenini kullanır.

## Constraints
- Next.js App Router + next-intl mevcut desen; client component eklenmez (form GET + RSC yeterli).
- Para gösterimi mevcut `ItemCard`/`Intl.NumberFormat` ile; `double` yok (JSON'dan `number` okunur, biçimlendirme Intl).
- Backend değişmez; Search sözleşmesi (`docs/contracts/openapi/search.yaml`) aynen kullanılır.
- Frontend test çerçevesi yok (borç #3): kanıt `tsc` + `next build` + canlı HTML doğrulamaları ile verilir.

## Context (ölçülen)
- `frontend/src/app/[locale]/(home)/page.tsx` hero formu: `<input>` placeholder "Kamera, çadır, drone…",
  `<select>` içinde **sabit Türkçe** şehirler (İstanbul/Berlin/Moscow/New York) — işlevsiz.
- `frontend/src/app/[locale]/items/page.tsx`: sayfalama/`parsePage`/boş durum deseni hazır; aynısı arama için geçerli.
- `frontend/src/components/pagination.tsx` `?page=` üretir; `q` korunmalı.
- `frontend/src/lib/catalog.ts` `fetchItems` deseni: `X-Market` + `Accept-Language` + hata yönetimi.
- Search ucu: `GET /api/search/items?q&page&pageSize`; `X-Market` zorunlu; `q` max 100; hata `400 problem+json`.
- Compose'da `search` servisi iç ağda `http://search:8080`; host'a 5086 yayınlı (smoke için).

## Acceptance Criteria
- **AC-1** `GET /en/search?q=kamera` → 200; gövdede gerçek Search API sonuçları (ürün başlıkları) ve
  `X-Market` başlığı çerezden gelen pazar (DE) ile aynı.
- **AC-2** `q` boş/boşluk → pazarın tüm ürünleri listelenir; arama ipucu metni görünür.
- **AC-3** Sonuçsuz sorgu (`q=zzz-yok-boyle-urun`) → 200 + boş durum metni; hata paneli yok.
- **AC-4** `?q=kamera&page=2` → ikinci sayfa; sayfalama bağlantıları `q=kamera` korur; `page=abc` → 1. sayfa;
  aralık dışı `page=999` → boş durum + ilk sayfa bağlantısı.
- **AC-5** `q` 101 karakter → 200 + "sorgu çok uzun" durumu; Search API'ye istek **gitmez** (API log/ölçüm).
- **AC-6** Search API kapalı/5xx → sayfa **200** + hata durumu + yeniden dene bağlantısı (500 yok).
- **AC-7** Ana sayfa formu `/search`'e GET eder (`name="q"`), sabit şehir/`İstanbul` metni **yok**;
  `de/tr/ru` sayfalarında yerelleşmiş metinler.
- **AC-8** Compose: `web` `SEARCH_API_URL=http://search:8080`; canlı `http://10.200.0.2:8080/en/search?q=kamera`
  sonuç döner; `npx tsc --noEmit` + `npm run build` temiz; mevcut sayfalar (home, items, item detay, auth) 200.

### Sınır değerleri (kanıtta ayrıca)
- `q` tam 100 karakter → API'ye gider; 101 → gitmez.
- `page=0`, `page=-1`, `page=1.5`, `page=` → 1.
- `q` yalnız boşluk `"   "` → tüm liste (boş sorgu).
- `q` Türkçe karakter/URL-encoded (`çadır`) → doğru iletilir.

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.

## Definition of Done
- [x] AC-1…AC-8 kanıtlı; `tsc` 0, `next build` başarılı; yeni npm bağımlılığı yok
- [x] `messages/{en,de,tr,ru}.json` yeni `search` anahtarlarıyla güncel (`noResultsText` dahil); `grep 'İstanbul'` boş
- [x] Sayfalama `q` koruyor; boş/hata/uzun-sorgu/sonuçsuz/aralık-dışı durumları ayrı ayrı gösteriliyor
- [x] Canlı doğrulama: compose `10.200.0.2:8080` üzerinden arama + sayfalama + boş durum + hata (yanlış port) + geri dönüş
- [x] `search-smoke.sh` regresyonsuz PASS; mevcut sayfalar 200

## Verification Evidence
- `npx tsc --noEmit` → 0; `npm run build` → başarılı, `/ [locale]/search` dinamik rota (lead bağımsız koştu).
- AC-1: `DE` çereziyle `/en/search?q=kamera` → **200**, `data-search-count="1"`, başlık **Kamera**.
- AC-2: `/en/search` (boş q) → **200**, `count="9"`, ipucu metni görünür.
- AC-3: `?q=zzz-yok-boyle-urun` → **200**, `data-search-state="no-results"`, "No gear matched your search."
- AC-4: `?page=2` (boş q, 9 ürün, sayfa boyu 6) → 3 ürün (Grill, Lautsprecher, Schlafsack) + `prev` → `?page=1`;
  `q=kamera&page=abc` → "Page 1 of 1"; `q=kamera&page=999` → `out-of-range` + `?q=kamera` ilk sayfa;
  `q=kamera&page=2` çıktısında tüm sayfalama bağlantıları `q=kamera` koruyor.
- AC-5: 101 karakter → **200** + `too-long`; 100 karakter → API'ye gidiyor (`no-results`). API kapalıyken 101
  karakter yine `too-long` (fetch **yok**), kısa sorgu `unavailable` → ayrım kanıtlandı.
- AC-6: `SEARCH_API_URL=http://search:5999` ile web yeniden başlatıldı → `?q=kamera&page=2` **200** +
  `data-search-state="unavailable"` + "Search is temporarily unavailable." + retry linki **aynı URL**;
  sonra env geri alındı, web healthy, arama yine 1 sonuç.
- AC-7: ana sayfa formu `action="/en/search" method="get"`, İstanbul **0**; de/tr/ru `/search` h1: "Ausrüstung suchen",
  "Ekipman ara", "Поиск снаряжения".
- AC-8: `/en`, `/en/items`, `/en/items/{id}` **200**; oturumsuz `/api/auth/login` **302** (mevcut davranış);
  `search-smoke.sh` **PASS**.
- Not: ekran görüntüsü alınamadı (borç #36); kanıt HTML/curl düzeyinde.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 1 |
| Düzeltme turu sayısı | 1 (sayfa boyu 6 + `noResultsText`) |
| Bulgu gerçek/gürültü | 1 gerçek (AC-4 canlıda üretilemiyordu: API varsayılan sayfa boyu 20) / 1 gürültü (metin ödünç) |
| Regresyon | 0 |
| Kaçan hata | 0 |
