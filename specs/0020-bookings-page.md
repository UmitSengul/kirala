# 0020 — "Rezervasyonlarım" sayfası + listeleme uç noktası (P14)

> Durum: **TASLAK — onay bekliyor** (2026-11-06). Plan: `specs/plans/0020-plan.md` (D-P14-*).
> Kullanıcı isteği: "rezervasyonlarımı göreceğim bir sayfa yok" (P6-B'de yalnız oluşturma paneli vardı).

## Intent
Kullanıcı giriş yapıp rezervasyon oluşturabiliyor ama sonradan **hiçbir yerde listesini göremiyor**:
`GET /api/bookings/{id}` var, `GET /api/bookings` (liste) yok; frontend'de `/bookings` sayfası yok.
Bu, ürünün temel döngüsünü yarım bırakıyor (oluştur → gör → iptal et). P14 listeleme ucunu, sayfayı ve
iptal akışını ekler; #36 ekran görüntüsü kanıtını da tamamlar.

## Requirements (davranış)
1. **Booking API:** `GET /api/bookings` — çağıranın (`sub`) rezervasyonlarını **yeniden eskiye** döndürür.
   - Kimlik: `AuthPolicies.Customer` (tokensız **401**; başka kullanıcının kaydı asla dönmez).
   - `limit` opsiyonel (varsayılan 50, izinli 1…100; dışı/geçersiz → **400 `request.invalid`**).
   - Yanıt: mevcut `BookingResponse` dizisi (`Id, Status, ItemId, Market, Currency, Period, Total`);
     iç alanlar (`customerId`, `holdId`, `paymentReference`, `idempotencyKey`) **sızmaz**.
   - Boş liste → `200 []`.
2. **Frontend `/[locale]/bookings`:** sunucu bileşeni.
   - Oturum yoksa/expired ise giriş yönlendirmesi (returnTo `/bookings`); 4 dilde metin.
   - Satır: ürün başlığı (Catalog'dan, booking.market ile), dönem (tarih aralığı), durum rozeti, toplam;
     satır `/items/{id}`'ye bağlanır.
   - Boş durum metni; yüklenemezse hata paneli.
   - İptal edilebilir durumda (`PendingPayment`/`Confirmed`) **Cancel** düğmesi → BFF
     `/api/bookings/{id}/cancel` (mevcut route) → liste tazelenir; `Cancelled` satırda düğme yok.
   - Header'da oturum açıkken **"Bookings"** bağlantısı.
3. **Doküman/kapsam dışı:** sayfalama/sonsuz kaydırma, arama/filtre, liste için yeni BFF GET ucu
   (sayfa Booking API'sini doğrudan çağırır; item sayfasındaki Catalog deseniyle aynı). Yeni bağımlılık yok.

## Constraints
- Spec'siz alan/uç yok; yalnız yukarıdaki sözleşme.
- `TimeProvider` dışında zaman kaynağı yok; para `amount + currency`.
- İptal yalnız mevcut `cancel` uç noktasını kullanır (yeni iş kuralı yok).
- Test sayısı artar (Booking testleri +4); **mevcut 297 zayıflatılmaz**.

## Context (ölçülen)
- `BookingEndpoints.cs`: `POST /api/bookings`, `GET /api/bookings/{id}`, `POST /api/bookings/{id}/cancel`.
- `Booking.CreatedAt` var; `BookingResponse` iç alanları dışarıda bırakıyor.
- Frontend: `/[locale]/items/[id]` + `booking-form.tsx`; `site-header.tsx` oturum durumunu biliyor;
  `lib/catalog.fetchItem(id, market, locale)` ürün başlığı/görseli için hazır.
- `lib/auth/session.ts` oturum adı/`signedIn` verir; `kirala.at` httpOnly çerezde.
- BFF `/api/bookings/{id}/cancel` route'u mevcut (CSRF Origin + refresh).

## Acceptance Criteria
- **AC-1** Tokensız `GET /api/bookings` → **401 `auth.unauthenticated`**.
- **AC-2** İki müşteri A/B: A yalnız kendi kayıtlarını görür; B'nin kaydı A'nın yanıtında **yok**.
- **AC-3** Sıralama **yeniden eskiye** (`CreatedAt` desc); `limit=1` en yeni kaydı döndürür;
  `limit=0`/`limit=101`/`limit=abc` → **400 `request.invalid`**; `limit` yoksa ≤50.
- **AC-4** Hiç rezervasyonu olmayan kullanıcı → **200 `[]`**.
- **AC-5** UI: oturumsuz `/en/bookings` → giriş akışı; oturumlu → başlık/dönem/durum/toplam görünür;
  boş kullanıcıda boş durum metni; 4 dilde anahtarlar; header'da "Bookings" (oturum açıkken).
- **AC-6** Listeden iptal: **200**, satır `Cancelled`, düğme kaybolur; sayfa yenilenince durum kalıcı.
- **AC-7** Regresyon: `dotnet test Kirala.slnx` → **297 + 4 yeni = 301/301**; `tsc --noEmit` 0;
  `next build` başarılı; `booking-smoke`/`auth-smoke` PASS.

### Sınır değerleri (kanıtta ayrıca)
- `limit=1` (en yeni), `limit=100` (üst sınır), `limit=101` (400), `limit=abc` (400).
- Aynı `CreatedAt`'e sahip iki kayıt → `Id` ile deterministik ikincil sıralama.
- 50'den fazla kayıt → varsayılan yanıt 50.
- İptal edilmiş rezervasyon listede görünür, düğme yok; ikinci iptal denemesi yok (UI).

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.

## Definition of Done
- [x] AC-1…AC-7 kanıtlı; 301 test
- [x] `GET /api/bookings` + 4 test (401, sahiplik, sıralama/limit, boş)
- [x] `/[locale]/bookings` sayfası + iptal + header bağlantısı + 4 dil
- [x] `docs/runbook.md` kısa not; `docs/projectstatus.md` kapanış; sayfa #36 ekran görüntüsüne hazır

## Verification Evidence
- **Test:** `dotnet test Kirala.slnx` (DB+Rabbit+Mongo env ile) **301/301**, exit 0 — Booking **107** (4 yeni), Catalog 64, Availability 66, Payment 44, Search 16, Messaging 4. Lead'in bağımsız koşusu da 301/301.
- **Frontend:** `npx tsc --noEmit` exit 0; `npm run build` exit 0; çıktıda `ƒ /[locale]/bookings`.
- **Canlı API** (`http://10.200.0.2:5082`): tokensız `401 auth.unauthenticated`; demo token `200` (dizi); `limit=0|101|abc` → `400 request.invalid`; `limit=1|100` → `200`; support kullanıcı (customer değil) `403 auth.forbidden`.
- **Canlı sayfa** (`https://10.200.0.2`, gerçek Keycloak formu + BFF çerezi): oturumlu `200` — satır `Kamera` / `Nov 12, 2026` / `Confirmed` / **€45.00** / `/en/items/…` linki + `data-booking-cancel`; oturumsuz `200` + giriş bağlantısı (`returnTo=%2Fen%2Fbookings`); `tr/bookings` `200` "Rezervasyonlarım"; header'da `href="/en/bookings"`; geçersiz access çerezi → "oturum süresi doldu" paneli.
- **İptal (canlı):** ajan doğrulamasında Confirmed satırda BFF `POST /api/bookings/{id}/cancel` (Origin ile) `200` → satır `Cancelled`, düğme yok, yeniden çekimde kalıcı.
- **Smoke:** `booking-smoke` **PASS** (10/10), `auth-smoke` **PASS** (BFF create/get/cancel, CSRF, refresh, logout).
- **Sapmalar/olay:** paketteki düz `docker build` komutu geçersiz (borç #54); canlı doğrulama sırasında stack yeniden oluşturulunca Keycloak realm'i sıfırlandı → giriş/secret kırıldı, `keycloak-smoke` ile onarıldı (**INC-54**, kalıcı çözüm borç #53).

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 1 |
| Düzeltme turu sayısı | 1 (ajan ilk test koşusunu env'siz çalıştırdı; doğru env ile tekrar → 301/301) |
| Bulgu gerçek/gürültü | 2 gerçek (INC-54 Keycloak sıfırlanması, borç #54 imaj komutu) / 0 gürültü |
| Regresyon | 0 (301/301, iki smoke PASS, tsc+build 0) |
| Kaçan hata | 0 (limit sınırları, sahiplik, iç alan sızmaması ve oturum/boş/hata panelleri canlı doğrulandı) |
