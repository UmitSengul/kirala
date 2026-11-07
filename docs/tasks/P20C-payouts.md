# P20-C — Hakediş özeti ve payout simülasyonu

> Spec: `specs/0027-payouts.md` (rev 1) · Plan: `specs/plans/0027-plan.md` (D-P27-*)
> Rol: **Developer** · Dal: `p20c-payouts` · Yazma izni: `src/Services/Settlement/**`, `tests/Settlement.Tests/**`,
> `frontend/**`, `scripts/payout-smoke.sh`; `deploy/compose/compose.yaml` yalnız gerekirse.

## 1. Bağlam
P20-B defteri kurdu (satış + komisyon + net; iade ters kaydı) ama yalnız admin görebiliyor ve para
çıkışı yok. Bu paket: (a) satıcının **kendi** hakedişini gördüğü `/me/*` uçları + bakiye,
(b) **payout talebi** (simülasyon) + admin "ödendi/reddedildi" kararı, (c) satıcı panelinde hakediş
bölümü. Gerçek transfer yok. Lead dosyaları: `specs/0027-*`, `specs/plans/0027-plan.md`,
`docs/tasks/P20C-payouts.md` — dokunma.

## 2. Yapılacak
1. **Şema (AC-2/AC-4/AC-5):** `settlement` DB migration'ı — `payout_requests`:
   `id PK`, `vendor_id`, `currency` (3), `amount numeric(18,2)`, `status` (`requested|paid|rejected`),
   `idempotency_key` (unique), `note` (nullable), `requested_at`, `decided_at` (nullable),
   `decided_by` (uuid, nullable), `created_at`. **Kısmi unique** indeks:
   `(vendor_id, currency) WHERE status='requested'`; ayrıca `(vendor_id, created_at)`.
2. **Bakiye (AC-2):** `available = Σ ledger.vendor_amount − Σ payout.amount (status in requested,paid)`
   para birimi başına; özet yanıtı `availableAmount` alanını taşır (B'deki `{vendorId, currencies[]}`
   şekli korunur, alan eklenir). İade negatif etki, `rejected` rezervi geri bırakır.
3. **Satıcı uçları (AC-1):** Settlement'a `vendor` policy; `GET /api/settlement/me/summary`,
   `GET /api/settlement/me/ledger?page&pageSize&currency` (sayfalama B ile aynı: default 50, max 200).
   Kimlik **yalnız** token `sub`; parametre yok. `POST /api/settlement/me/payouts`
   (`{amount, currency}` + **zorunlu** `Idempotency-Key`): 201; `amount<=0`/3 ondalık → 400
   `request.invalid`; bakiye aşımı **409 `payout.insufficient_balance`**; aynı satıcı+para birimi açık
   talep **409 `payout.already_requested`**; aynı anahtar+gövde → **200** aynı talep; farklı gövde →
   **409 `idempotency.conflict`**.
4. **Admin uçları (AC-5):** `GET /api/settlement/payouts?status=requested|paid|rejected`
   (default `requested`), `POST /api/settlement/payouts/{id}/paid`, `.../rejected` (`{note?}`) —
   yalnız `admin`. Koşullu geçiş (`WHERE status='requested'`); etkilenen 0 → mevcut duruma göre
   **409 `payout.invalid_state`**; bilinmeyen **404 `payout.not_found`**; `decided_by` = admin `sub`,
   `decided_at` = `TimeProvider`.
5. **Yarış (AC-6):** talep oluşturma tek transaction; kısmi unique ihlali → 409; paralel iki istekte
   tek 201. Bakiye kontrolü ile insert arasında yarış yok (aynı transaction + kısmi unique).
6. **Web (AC-7):** `/[locale]/seller` sayfasına **Hakediş** bölümü (mevcut `SellerPanel` yanına):
   para birimi başına brüt satış / komisyon / iade / kullanılabilir bakiye, son 10 defter satırı,
   açık talep ve **talep formu** (tutar + para birimi). Sunucu fetch: `lib/settlement.ts` (satıcının
   access token'ı, `lib/seller.ts` deseni; 401 → "oturum süresi doldu" paneli). Mutasyon: BFF
   `app/api/seller/payouts/route.ts` → `lib/seller-proxy.ts` genişletmesi (POST, `Origin` CSRF,
   `Idempotency-Key` üretimi — istemci `crypto.randomUUID()`). Hata `code` → 4 dilde metin
   (`payout.insufficient_balance`, `payout.already_requested`, `idempotency.conflict`,
   `payout.invalid_state`, `auth.csrf`, genel). Settlement erişilemezse panel hata gösterir, ürün
   yönetimi bölümü çalışmaya devam eder.
7. **Smoke (AC-8):** `scripts/payout-smoke.sh`: satıcı token → `/me/summary` (bakiye) → talep 201 →
   bakiye düşer → ikinci talep 409 → admin `/payouts?status=requested` → `/paid` 200 → bakiye kalıcı
   düşük → customer token ile `/me/summary` 403, tokensız 401 → PASS/FAIL.
8. **Testler:** `Settlement.Tests` içine `SellerSummaryTests`, `PayoutBalanceTests`,
   `PayoutRequestTests`, `PayoutAdminTests`, `PayoutConcurrencyTests`. Mevcut 58 test zayıflatılmaz.

## 3. Yapılmayacak
- `docs/`, `specs/`, `AGENTS.md`, `infra/keycloak/*`, `infra/nginx/*`; B'nin admin uçları ve defter
  semantiği; Booking/Payment/Catalog/Search kaynakları; yeni NuGet paketi.
- Gerçek transfer/PSP, KYC/vergi/fatura, para birimi dönüşümü, satıcı tarafı payout iptali, admin UI,
  otomatik payout, e-posta.

## 4. Doğrulama (laptop)
```bash
DOTNET_CLI_HOME=<repo>/.dotnet-home NUGET_PACKAGES=<main>/.nuget-packages \
KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me' \
KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/' \
KIRALA_TEST_MONGO='mongodb://10.200.0.2:27017' dotnet test Kirala.slnx
cd frontend && npm ci --cache ../.npm-cache && npm run build
```
Canlı (lead): sync → settlement + web imajı → `compose up -d settlement web` → `payout-smoke.sh` →
`settlement-smoke`/`seller-smoke`/`auth-smoke` regresyonu → ekran görüntüsü (EN+TR). **`dotnet test`
ile canlı smoke'u aynı anda koşma (INC-51).**

## 5. Kanıt formatı
```
Değişen dosyalar:
AC↔test:
build: (0 warning)
test: (sayılar; önce 465)
smoke: (komut + PASS satırları)
Açık sorular/riskler:
```
