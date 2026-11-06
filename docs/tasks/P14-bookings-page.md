# Paket P14 — "Rezervasyonlarım" sayfası + listeleme ucu

> Şablon: `docs/agent-brief.md`. Spec: `specs/0020-bookings-page.md` (AC-1…AC-7).
> Plan: `specs/plans/0020-plan.md` (D-P14-*). **P13 merge edilmiş olmalı** (main `p13`).
> Yeni bağımlılık **yok**. Kapsam dışı: sayfalama/filtre, BFF GET ucu, yeni iş kuralı.

## 1. Rol ve kapsam
- **Görev:** Booking'e `GET /api/bookings` (sahiplik + sıralama + limit) ekle; frontend'de
  `/[locale]/bookings` sayfası + iptal + header bağlantısı + 4 dil metni; 4 test.
- **Yazma izni:** `src/Services/Booking/Booking.Api/Booking/BookingEndpoints.cs`,
  `src/Services/Booking/Booking.Api/Booking/BookingService.cs` (gerekirse yeni sorgu metodu),
  `src/Services/Booking/Booking.Api/Booking/BookingApiModels.cs` (yalnız gerekirse),
  `tests/Booking.Tests/BookingsListTests.cs` (yeni), `frontend/src/app/[locale]/bookings/page.tsx` (yeni),
  `frontend/src/components/booking-cancel-button.tsx` (yeni), `frontend/src/components/site-header.tsx`,
  `frontend/src/lib/bookings.ts` (yeni, sunucu fetch yardımcısı), `frontend/messages/{en,de,tr,ru}.json`.
- **Yazma YASAK:** `docs/`, `specs/`, diğer servisler, `deploy/`, script'ler, diğer frontend dosyaları.
- **Okuma:** `AGENTS.md`, spec/plan 0020, `BookingEndpoints.cs`, `BookingService.cs`, `BookingApiModels.cs`,
  `Booking.cs`, `BookingDbContext.cs`, mevcut Booking testleri, `frontend/src/lib/{catalog,auth/session}.ts`,
  `frontend/src/app/[locale]/items/[id]/page.tsx`, `frontend/src/components/{booking-form,site-header}.tsx`,
  `frontend/messages/en.json`.

## 2. Deliverable
### 2.1 Booking API
- `GET /api/bookings` → `RequireAuthorization(AuthPolicies.Customer)`.
- `limit` query: yok → 50; `int.TryParse` invariant; 1…100 dışı veya parse hatası → `Problems.RequestInvalid`
  (400 `request.invalid`).
- `sub` → `customerId`; `Where`, `OrderByDescending(CreatedAt)`, `ThenByDescending(Id)`, `Take(limit)`;
  `AsNoTracking`. Yanıt: `BookingResponse[]` (mevcut record; iç alan yok).
- 401 tokensız; başka müşterinin kaydı dönmez.

### 2.2 Testler (`tests/Booking.Tests/BookingsListTests.cs`)
- AC-1 tokensız 401; AC-2 A/B sahiplik; AC-3 sıralama + `limit=1`/`101`/`abc` (400); AC-4 boş `[]`.
- Mevcut test stili/fixture'ları kullan (BookingApiFactory, gerçek DB). Testleri zayıflatma/skip yok.

### 2.3 Frontend
- `/[locale]/bookings/page.tsx` (sunucu bileşeni): `getSession`; değilse giriş bağlantısı (returnTo
  `/{locale}/bookings`). `kirala.at` çerezinden Bearer ile `${BOOKING_API_URL}/api/bookings` çağır
  (yeni `lib/bookings.ts`). 401 → "oturum süresi doldu" + giriş; hata → hata paneli.
- Her satır: ürün başlığı (`fetchItem(itemId, booking.market, locale)`; yoksa yer tutucu), dönem
  (`Intl.DateTimeFormat(locale)`), durum rozeti, toplam (`Intl.NumberFormat` + para birimi), `/items/{id}` linki.
  `PendingPayment`/`Confirmed` → `BookingCancelButton`.
- `BookingCancelButton` (client): `POST /api/bookings/{id}/cancel`; başarıda `router.refresh()`, hatada
  satır içi hata; beklerken disabled + "Cancelling…".
- `site-header.tsx`: oturum açıkken `nav`'a "Bookings" linki (`/{locale}/bookings`).
- `messages/{en,de,tr,ru}.json`: `bookings` namespace (title, empty, cancel, cancelling, cancelled,
  error, sessionExpired, signIn, itemFallback, status etiketleri) — 4 dilde doğal çeviri.

### 2.4 Kapılar
```bash
dotnet test Kirala.slnx            # 297 + 4 = 301/301 (yüksüz; canlı smoke koşma — INC-51)
(cd frontend && npx tsc --noEmit && npm run build)
# canlı: imajlar yeniden derlenir (booking + web), smoke:
#   auth-smoke (giriş) + booking-smoke; UI: /en/bookings boş/dolu/iptal
```
Worktree notu: `frontend/node_modules` yoksa main checkout'tan hardlink kopya (Turbopack symlink reddeder);
commit'e girmez.

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | Test: 401 `auth.unauthenticated` |
| AC-2 | Test: A/B sahiplik; B'nin id'si A yanıtında yok |
| AC-3 | Test: sıralama + limit sınırları (1/100/101/abc) |
| AC-4 | Test: boş `[]` |
| AC-5 | `tsc`/build + canlı `/en/bookings` (boş + dolu), 4 dil, header linki |
| AC-6 | Canlı: listeden iptal → 200, satır Cancelled, düğme yok |
| AC-7 | 301/301; booking/auth smoke PASS; build |

## 4. Durma koşulları (Kural 0)
- `BookingResponse` şekli değişmek zorunda kalırsa (mevcut testler kırılırsa) **dur, sor**.
- Sayfa için yeni BFF ucu veya yeni Catalog ucu gerekiyorsa **dur, sor** (kapsam dışı).
- İptal için yeni iş kuralı gerekiyorsa **dur, sor**.
- 301 dışı süit (flake dışında) → **dur, raporla**.
- Kapsam `docs/`/`specs/`e taşarsa **dur** (doküman lead'de).

## 5. Rapor
`git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0020/P14]`), AC↔kanıt, komut çıktıları
(test 301/301, tsc/build, canlı sayfa adımları), sapmalar. Secret yazma.
