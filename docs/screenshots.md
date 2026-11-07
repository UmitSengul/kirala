# Ekran görüntüleri

Canlı stack'in gerçek sayfa çıktıları (`https://10.200.0.2`, demo oturumu `demo@kirala.test`).
PNG'ler `docs/images/` altındadır; her görüntünün altında **neyi kanıtladığı** yazılıdır.

Nasıl alındı: sayfa sunucudan render edildiği için (RSC) HTML doğrudan canlı edge'den çekilir,
istekler yerel bir vekil üzerinden geçirilerek opak oturum çerezi (`kirala.sid`, P16) eklenir ve sayfa
headless Firefox ile 1400×1000 PNG'ye alınır. Yani görüntüler elle çizilmiş maket değil,
**çalışan uygulamanın** çıktısıdır; yalnız taşıma katmanı yereldir.

## P14 — "Rezervasyonlarım" (`/[locale]/bookings`)

### 1. Oturumlu liste — onaylı ve iptal edilmiş satır bir arada
![Rezervasyonlarım — İngilizce, iki satır](images/p14-bookings-en.png)

- İki satır: **Cancelled** (20 Kas 2026, iptal düğmesi **yok**) ve **Confirmed** (12 Kas 2026, **iptal düğmesi var**).
- Sıralama `createdAt desc` (en yeni üstte); para birimi `€45,00` biçiminde, pazar/para birimi `DE · EUR` olarak satırda.
- Ürün adı **Kamera** Catalog'dan çözülür (pazar + `itemId` başına tek çağrı, önbellekli); Catalog erişilemezse yer tutucu gösterilir.
- Header'da oturum açıkken **My bookings** bağlantısı görünür.

### 2. Boş liste
![Rezervasyonlarım — boş liste](images/p14-bookings-empty.png)

- Hiç rezervasyonu olmayan müşteride hata değil, **boş durum** panosu: "You have not booked any gear yet."
- Görüntü için geçici bir `customer` kullanıcı açıldı, görüntü alındıktan sonra silindi (realm temiz).

### 3. Türkçe yerelleştirme
![Rezervasyonlarım — Türkçe](images/p14-bookings-tr.png)

- Başlık **Rezervasyonlarım**, durum rozetleri **Onaylandı / İptal edildi**, düğme **Rezervasyonu iptal et**.
- Tarih ve para biçimi dile göre (`12 Kas 2026`, `€45,00`) — `Intl` ile, sunucuda.

### 4. Oturumsuz ziyaret
![Rezervasyonlarım — oturum yok](images/p14-bookings-anon.png)

- Sayfa 200 döner (hata değil); "Sign in to see your bookings." + giriş düğmesi.
- Giriş bağlantısı `returnTo=%2Fbookings` taşır: giriş sonrası kullanıcı aynı sayfaya döner.

## P20-A — Satıcı paneli (`/[locale]/seller`)

Oturum: `vendor@kirala.test` (`vendor` rolü, sabit id `aaaaaaaa-…0001` — DE seed ürünlerinin sahibi).
Pazar `DE` (çerez `market=DE`), yani panel ilk açılışta **boş değil**: 9 seed ürünü listeler.

### 1. Satıcı paneli — İngilizce, DE pazarı
![Satıcı paneli — İngilizce](images/p20a-seller-de-en.png)

- Form: **Title / Price per day / Currency (sabit EUR) / Image URL**; "Create listing" düğmesi.
- "Your gear": satıcının kendi ürünleri — Kamera €45,00, Çadır €18,00, Drone €90,00 … (her satırda **Edit** ve **Remove**).
- Para birimi pazarınkidir; istemci farklı gönderirse Catalog `400 currency.mismatch` döner (spec AC-4).
- Başlıkta para birimi notu: "Prices are in EUR for this market."

### 2. Türkçe yerelleştirme
![Satıcı paneli — Türkçe](images/p20a-seller-de-tr.png)

- **Satıcı paneli**, "Yeni ekipman listele", "Ekipmanların", **Düzenle / Kaldır**; para biçimi `€45,00`.
- Header'da "Satıcı paneli" bağlantısı yalnız `vendor` rolünde görünür (D-P25-6).

### 3. `vendor` rolü olmayan oturum (demo@kirala.test)
![Satıcı paneli — yetki yok](images/p20a-seller-forbidden.png)

- Sayfa **200** döner, 403 sayfası değil: "This page is for vendors" + "Your account does not have the vendor role."
- Header'da "Seller panel" bağlantısı **yok**. Gerçek yetki kararı Catalog'da: aynı token `/api/vendor/items`'ta **403 `auth.forbidden`** alır.

### 4. Oturumsuz ziyaret
![Satıcı paneli — oturum yok](images/p20a-seller-anon.png)

- 200 + "Sign in to manage your gear." + giriş düğmesi; `returnTo=%2Fen%2Fseller`.

## Notlar

- Görüntüler P14 kapanışından sonra alındı; P14 canlı doğrulamasının sayısal kanıtı
  `docs/projectstatus.md` §1'de (uç davranışları, `limit` sınırları, 401/400 gövdeleri).
- Bu turda **INC-55** bulundu: nginx varsayılan 4 KB başlık tamponu, BFF callback'inin
  ~4 KB'lık `Set-Cookie` bloğuyla çakışıyordu → bazı kullanıcılarda giriş 502. Ayrıntı ve
  düzeltme `docs/projectstatus.md` (INC-55) ve `docs/runbook.md` ("Sık sorunlar") içinde.
