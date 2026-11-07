# 0025 — Satıcı ürün yönetimi — P20-A

> Durum: **KAPANDI (2026-11-07 21:05)** — merge `aeb197d`, tag `p20a`. P20'nin A dilimi.
> Plan: `specs/plans/0025-plan.md` (D-P25-*). Borç: #16'nın bir kısmı (satıcı = tek demo GUID) kapanır;
> çoklu satıcı/komisyon P20-B'de.

## Intent
Bugün katalog **salt okunur**: ürünler seed'den gelir, satıcı GUID'i pazar başına tek demo değerdir ve
kimse ürün ekleyemez/düzenleyemez/kaldıramaz. Platform bu haliyle "vitrin"dir; satıcı tarafı yoktur.
P20-A satıcıya **kendi ürünlerini** yönetme yeteneği verir: giriş yapan `vendor` rolündeki kullanıcı
yalnız kendi ürünlerini oluşturur, günceller ve kaldırır; kaldırma **yumuşaktır** (geçmiş rezervasyonlar
bozulmaz) ve arama indeksi olayla tutarlı kalır. Öğretilen konular: rol tabanlı yetkilendirme, kaynak
sahipliği, doğrulama sınırları, soft delete + event-driven read model tutarlılığı, satıcı arayüzü.
Bilinçli olarak **yapılmayacak**: komisyon/hakediş (P20-B), ödeme (P20-C), görsel yükleme, admin
moderasyonu, çoklu satıcı pazaryeri kuralları.

## Requirements (davranış)
1. **Satıcı kimliği.** Keycloak realm'inde `vendor` rolü ve `vendor@kirala.test` dev kullanıcısı vardır
   (parola `kirala_dev`, dev-only). Kullanıcının sabit `id`'si `aaaaaaaa-0000-0000-0000-000000000001` —
   DE seed ürünlerinin `vendor_id`'si ile aynıdır; böylece demo satıcı hazır 9 DE ürününü görür.
   `demo@kirala.test` bu role sahip **değildir**.
2. **Yetki.** Catalog'daki satıcı uçları JWT ister: token yok → `401 auth.unauthenticated`; token var ama
   `vendor` rolü yok → `403 auth.forbidden`; `vendor` → işlem yapılır. Mevcut public uçlar
   (`GET /api/items`, `GET /api/items/{id}`) **anonim kalır** ve yanıtları değişmez.
3. **Oluşturma.** `POST /api/vendor/items` gövdesi `{title, amount, currency, imageUrl?}`; `vendorId`
   **yalnız token `sub`'ından** gelir (gövdeden alınmaz), pazar `X-Market` başlığından gelir. Başarı:
   `201` + ürün gövdesi + `Location`. Ürün, `item.upserted` v1 olayıyla **aynı transaction'da** yazılır.
4. **Doğrulama.** `title`: trim sonrası 3–120 karakter. `amount`: `0.01`–`1.000.000,00` aralığında,
   en fazla 2 ondalık. `currency`: pazarın para birimine **eşit** olmalı (US `USD`, DE `EUR`, TR `TRY`,
   RU `RUB`); farklıysa `400 currency.mismatch`. `imageUrl` verilirse `/` veya `https://` ile başlamalı,
   en fazla 300 karakter. Tüm doğrulama hataları RFC 7807 + `code` + `errors` alan adlarıyla döner.
   `X-Market` yok/geçersizse mevcut `market.required` / `market.unknown` davranışı korunur.
5. **Güncelleme.** `PUT /api/vendor/items/{id}` gövdesi `{title, amount, currency, imageUrl?}` (tam
   değiştirme; `imageUrl` boş gönderilirse temizlenir). Ürün **yalnız sahibi** tarafından güncellenir;
   pazar ve `vendorId` değişmez. Başarı: `200` + ürün; `item.upserted` yeniden yayınlanır ve
   `updatedAt` ilerler.
6. **Kaldırma (soft delete).** `DELETE /api/vendor/items/{id}` → `204`; ürün `deleted_at` ile işaretlenir,
   satırdan **silinmez**. Aynı transaction'da `item.deleted` v1 olayı yazılır. Silinen ürün public
   listede/detayda görünmez (`GET /api/items/{id}` → `404 item.not_found`); ikinci `DELETE` → `404`.
   Rezervasyon geçmişi `itemId`'ye atıf yapmaya devam eder (Booking tarafı değişmez; sayfa ürün adı
   bulunamazsa yer tutucu gösterir).
7. **Sahiplik.** Başka bir satıcının ürününde `PUT`/`DELETE` → **`404 item.not_found`** (varlık
   sızdırılmaz; `403` değil). Var olmayan/silinmiş id de aynı yanıtı verir.
8. **Satıcı listesi.** `GET /api/vendor/items?page&pageSize` (sayfalama public uçla aynı: default 20,
   max 100) yalnız **çağıranın** ve **`X-Market` pazarının** ürünlerini döner; silinenler hariç.
9. **Arama tutarlılığı.** Search servisi `item.deleted` olayını tüketir ve Mongo dokümanını siler;
   inbox idempotenttir (aynı olay iki kez → tek silme, `duplicate`). `item.upserted` davranışı ve
   backfill değişmez; silinen ürün aramada da görünmez.
10. **Satıcı paneli.** Web'de `/[locale]/seller` sayfası:
    - Oturum yok → giriş çağrısı (mevcut desen).
    - Oturum var, `vendor` rolü yok → "bu sayfa satıcılar içindir" paneli (sayfa düşmez).
    - `vendor` → kendi ürünleri (seçili pazar), **oluştur / düzenle / kaldır** formları; hatalar
      kullanıcıya alan bazında gösterilir; başarılı işlemden sonra liste tazelenir.
    - İstekler BFF üzerinden gider (`/api/seller/items`, `/api/seller/items/{id}`); access token
      tarayıcıya sızmaz, Catalog'a sunucudan `Bearer` olarak eklenir.
    - Metinler EN/TR (mevcut `messages/*.json` deseni).

## Constraints
- **Migration** gerekir: `catalog.items.deleted_at` (`timestamptz`, null). Onay: lead, 2026-11-07
  (P20-A kapsamı). Mevcut kolonlar/semantik değişmez.
- Para `decimal` + `currency`; zaman yalnız `TimeProvider`. Para birimi dönüşümü yok.
- Yeni bağımlılık yok; Razor/controller yok (minimal API).
- `item.upserted` v1 sözleşmesi **değişmez**; yeni olay `docs/contracts/events/item-deleted.v1.json`
  (lead yazar) ile tanımlıdır.
- Kapsam dışı (bilinçli): komisyon/hakediş (P20-B), payout (P20-C), görsel dosya yükleme, kategori/
  açıklama/stok alanları, admin moderasyonu/onay akışı, çoklu görsel, ürün silmeyi engelleyen
  rezervasyon kontrolü, soft delete geri alma ucu.
- `docs/`+`specs/` ajan tarafından düzenlenmez; realm JSON ve sözleşme dosyası lead tarafından yazılır.

## Context (ölçülen)
- `src/Services/Catalog/Catalog.Api/Items/{Item,ItemsEndpoints}.cs`: salt okunur GET'ler, `X-Market`
  doğrulaması, sayfalama; `CatalogDbContext`, `CatalogSeed` (pazar→satıcı GUID eşlemesi).
- `src/Services/Catalog/Catalog.Api/Outbox/*`: `item.upserted` zarfı + `CatalogOutboxSource` (outbox
  aynı `SaveChanges` içinde yazılır, `OutboxDispatcher` yayınlar).
- `src/Shared/Kirala.Auth/*`: `AddKiralaAuth`, `AuthPolicies`, `AuthClaims.HasRole`; Booking
  (`customer`), Payment (`service`) aynı yolu kullanır. Catalog bugün auth'suz.
- `src/Services/Search/Search.Api/Events/ItemUpsertedHandler.cs`, `Data/ItemIndexStore.cs`,
  `Configuration/SearchOptions.cs` (tek `RoutingKey`), `Program.cs` (tek `IConsumerHandler`).
- Web: `lib/auth/session.ts` (`getSession`), `lib/bookings.ts` (token'lı sunucu çağrısı deseni),
  `app/api/bookings/*` (BFF relay deseni), `components/site-header.tsx`.
- INC-55/56/57: nginx header, realm JSON katılığı, ilk istek 401 — satıcı akışında tekrar etmemeli.

## Acceptance Criteria
| ID | Kriter (tek başına test edilebilir) | Test |
|---|---|---|
| AC-1 | Realm'de `vendor` rolü + sabit id'li `vendor@kirala.test`; `demo@` bu rolde değil; `keycloak-smoke` kullanıcıyı/rolü idempotent kurar | `keycloak-smoke` + canlı token (`realm_access.roles`), `keycloak-persistence-check` |
| AC-2 | Catalog satıcı uçları: tokensız 401 `auth.unauthenticated`, `customer` token 403 `auth.forbidden`, `vendor` 201/200; public GET'ler anonim | `VendorAuthTests` (RS256 test anahtarı) |
| AC-3 | `POST /api/vendor/items` → 201, `vendorId` = token `sub`, `market` = başlık; ürün + `item.upserted` **aynı transaction'da** (outbox failure → ikisi de yok) | `VendorItemsTests` (interceptor) |
| AC-4 | Doğrulama sınırları: title 2/3/120/121; amount 0/0.01/1.000.000/1.000.000,01/3 ondalık; currency uyuşmazlığı; `imageUrl` şeması/uzunluğu; `X-Market` yok/geçersiz | `VendorValidationTests` (theory) |
| AC-5 | Sahiplik: yabancı/silinmiş/var olmayan id'de `PUT`/`DELETE` → 404 `item.not_found`; kendi ürününde 200/204 | `VendorOwnershipTests` |
| AC-6 | `PUT` → 200, alanlar güncel, `vendorId`/`market` değişmez, `updatedAt` ilerler, yeni `item.upserted` outbox'a yazılır | `VendorItemsTests` |
| AC-7 | `DELETE` → 204 + `deleted_at` dolu + `item.deleted` outbox; public liste/detayda yok, ikinci DELETE 404 | `VendorItemsTests` |
| AC-8 | Search `item.deleted` tüketicisi dokümanı siler; aynı `eventId` iki kez → tek işlem (`duplicate`); `item.*` binding'i `item.upserted`'i de alır | `Search.Tests` (`ItemDeletedHandlerTests`) |
| AC-9 | `/[locale]/seller` EN/TR: oturum yok → giriş; `customer` → yetki paneli; `vendor` → liste + oluştur/düzenle/kaldır; BFF 401/403/400'ü kullanıcıya taşır | Canlı + `seller-smoke` (BFF üzerinden) |
| AC-10 | Regresyon: `dotnet test Kirala.slnx` yeşil (mevcut 323 + yeni); `booking-smoke`, `catalog` sayfaları, arama ve P14/P16/P18 akışları etkilenmez; build 0 warning | Tam süit + canlı smoke |
| AC-11 | Satıcı listesi (Requirement 8): yalnız çağıranın + `X-Market` pazarının aktif ürünleri; sayfalama sınırları public ile aynı (0/1/100/101, page 0/1) | `VendorItemsTests.REQ_8_*` (9) |

### Sınır değerleri (kanıtta ayrıca)
- `title` 2/3/120/121; boşluklardan oluşan başlık (trim sonrası 0) → 400.
- `amount` 0; 0.01; 1.000.000,00; 1.000.000,01; 1.234,567 (3 ondalık) → 400.
- `pageSize` 0/1/100/101; `page` 0/1.
- Aynı ürün iki kez `DELETE`; iki farklı vendor aynı ürünü güncellemeye çalışır.
- `item.deleted` aynı `eventId` ile iki kez; silme olayı hiç gelmemiş ürün için de olay (no-op, hata yok).

## Definition of Done
- [ ] Her AC'nin testi yeşil (birim + entegrasyon + canlı smoke)
- [ ] Sınır değerler testte
- [ ] Migration canlı `catalog` DB'sinde uygulandı (ve testlerde otomatik)
- [ ] Realm + sözleşme dosyası lead tarafından merge edildi; runbook/projectstatus kapanışta güncel
- [ ] Kanıt paketi tamam (aşağıdaki bölümler)

## Verification Evidence (2026-11-07 20:10–21:00)
- **Testler:** tam süit **403/403** (bağımsız lead koşusu; Failed 0, Skipped 0) — Messaging 4,
  Catalog **138** (64 → +74), Availability 66, Search **22** (16 → +6), Payment 52, Booking 121.
  Build **0 warning / 0 error**. Frontend `npm ci` + `npm run build` başarılı (sayfa + iki BFF route
  derlendi); `npm run lint` bu repoda tanımlı değil (borç #57).
- **Migration:** `20261107191537_AddItemDeletedAt` — yalnız `items.deleted_at timestamptz null`;
  canlı `catalog` DB'sine `MigrateOnStartup` ile uygulandı (kolon mevcut, veri kaybı yok).
- **Realm (AC-1):** `keycloak-smoke` rolü/kullanıcıyı idempotent kurdu; `keycloak-persistence-check`
  **4/4 sabit ID** PASS — `vendor@kirala.test` = `aaaaaaaa-0000-0000-0000-000000000001` (DE seed
  satıcısı), demo `customer` (vendor değil). Keycloak DB'si P15 yoluna göre sıfırlanıp yeniden
  import edildi (INC-60); demo'nun **32 rezervasyonu** korundu.
- **Canlı Catalog (AC-2…AC-8):** `seller-smoke.sh` **PASS** — tokensız **401 `auth.unauthenticated`**,
  customer **403 `auth.forbidden`**, vendor **201** (public + satıcı listesinde), **200** update,
  **204** delete, public detay **404 `item.not_found`**, ikinci delete **404**, BFF oturumsuz **401**.
- **Arama tutarlılığı (AC-8):** yeni ürün **3 sn** içinde `GET /api/search/items` sonucunda; silme
  sonrası doküman **6 sn** içinde kayboldu; Search log'unda `search.event.deleted … applied=True`.
- **BFF (AC-9):** gerçek PKCE login ile `POST /api/seller/items` → **201**, `PUT` → **200**, `DELETE`
  → **204**, sayfa yeni başlığı gösterdi/kaldırdı, `Origin`'siz POST → **403 `auth.csrf`**.
- **Ekran görüntüleri:** `docs/screenshots.md` §P20-A — DE pazarı satıcı paneli (EN + TR, seed ürünler
  + Edit/Remove), `customer` oturumunda yetki paneli, oturumsuz giriş çağrısı.
- **Regresyon:** `keycloak-persistence-check` PASS (32 rezervasyon), `booking-smoke` PASS,
  `search-smoke` PASS, `auth-smoke` **PASS** (P16/AC-1…AC-7 dahil); sayfalar `/en`, `/en/items`,
  `/en/search`, `/en/bookings`, `/en/seller`, `/tr` → 200; ürün detayı doğru pazarda 200.
- **Dağıtım:** catalog/search/web imajları desktop'ta `--network=host` ile derlendi;
  `compose up -d --no-recreate` sonrası 12 konteyner healthy.

### DoD
- [x] Her AC'nin testi yeşil (birim + entegrasyon + canlı smoke)
- [x] Sınır değerler testte (title 2/3/120/121, amount 0/0.01/1e6/1e6+0.01/3 hane, pageSize 0/1/100/101)
- [x] Migration canlı `catalog` DB'sinde uygulandı
- [x] Realm + sözleşme dosyası lead tarafından merge edildi; runbook/projectstatus/screenshots güncel
- [x] Kanıt paketi tamam

### Sapmalar / bilinçli sınırlar
- **AC-11 kapanışta eklendi:** Requirement 8 (satıcı listesi) AC tablosunda ayrı ID taşımıyordu; testler
  `REQ_8_*` adıyla yazıldı, kapanışta AC-11 olarak kayda geçirildi (davranış değişmedi).
- **Silme yumuşak (`deleted_at`), tombstone yok:** Çok gecikmiş eski bir `item.upserted` delete'ten
  sonra gelirse doküman yeniden eklenebilir; outbox sırası bunu pratikte engelliyor. Bilinçli kabul,
  borç #56.
- **Görsel doğrulama:** `imageUrl` yalnız `/` veya `https://` öneki + ≤300 karakter; dosya yükleme ve
  sunucu tarafı görsel doğrulama yok (kapsam dışı).
- **`vendor` rolü `customer` değildir:** satıcı kullanıcı rezervasyon yapamaz (403); bilinçli.
- **Catalog fail-fast:** `Auth:*` eksikse host açılmaz (Booking/Payment deseni); compose + appsettings
  varsayılanı mevcut.
- **INC-59:** Catalog imajı ilk derlemede `NETSDK1004` ile düştü — Dockerfile restore katmanına
  `Kirala.Auth.csproj` eklenmemişti; lead düzeltti (birim testleri bu sınıfı yakalamıyor).
- **INC-60:** Keycloak admin API `POST /users` verilen `id`'yi yok saydı (vendor rastgele ID aldı);
  sabit ID yalnız realm **import**'unda oluşuyor → P15 DB sıfırlama yoluyla düzeltildi.
- **`seller-smoke` ilk koşuda** web HTTPS çağrılarında CA geçirmediği için düştü; `call()`'a
  `--cacert "$CA_FILE"` eklendi (lead düzeltmesi, script'e işlendi).

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 1 (AC-11 kapanışta eklendi) |
| Düzeltme turu sayısı | 2 (Dockerfile restore, smoke CA) |
| Bulgu gerçek/gürültü | 2 gerçek (INC-59, INC-60) / 1 gürültü (Search duplicate flake, 3 tekrarda yeşil) |
| Regresyon | Yok — 403/403 + 5 smoke PASS |
| Kaçan hata | Dockerfile restore katmanı (testler kapsamı dışıydı) |
