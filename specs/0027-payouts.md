# 0027 — Hakediş özeti ve payout simülasyonu — P20-C

> Durum: **AÇIK** (2026-11-07) — P20'nin C dilimi. Plan: `specs/plans/0027-plan.md` (D-P27-*).
> Bağımlılık: P20-B (Settlement defteri, `vendor_amount` işaretli satırlar, admin uçları) merge edilmiş
> olmalı. Borç: #16'nın son parçası (hakediş görünürlüğü + payout simülasyonu).

## Intent
Satıcı panelinde ürünler var ama **kazanç** yok; Settlement defteri yalnız admin'e açık. P20-C satıcıya
kendi hakedişini gösterir (para birimi başına brüt satış, komisyon, iade, **kullanılabilir bakiye**),
geçmiş defter satırlarını listeler ve **payout talebi** açmasını sağlar. Payout **simülasyondur**:
gerçek para transferi yok; admin talebi "ödendi" veya "reddedildi" olarak işaretler, bakiye buna göre
güncellenir. Öğretilen konular: bakiye = defter − rezerve payout, durum makinesi + yetki ayrımı
(satıcı talebi / admin kararı), idempotent ve yarışa dayanıklı para işlemi, satıcı arayüzü.
Bilinçli olarak **yapılmayacak**: gerçek transfer/PSP entegrasyonu, KYC/vergi/fatura, çoklu para birimi
dönüşümü, otomatik/planlı ödeme, satıcıya e-posta bildirimi, admin UI (uçlar yeterli).

## Requirements (davranış)
1. **Satıcı özeti.** Settlement'a `vendor` rolüyle açık uçlar: `GET /api/settlement/me/summary` ve
   `GET /api/settlement/me/ledger?page&pageSize&currency`. Satıcı kimliği **yalnız token `sub`'ından**
   gelir; başka satıcının verisi istenemez (uç parametre almaz). Yanıt şekli B'deki admin uçlarıyla
   aynıdır (para birimi başına toplamlar + satırlar).
2. **Kullanılabilir bakiye.** `available = Σ ledger.vendor_amount − Σ payout.amount`
   (`payout.status ∈ {requested, paid}`), para birimi başına. Satış +, iade − etkiler (P20-B işaret
   kuralı). Özet yanıtı her para birimi için `availableAmount` alanını taşır.
3. **Payout talebi.** `POST /api/settlement/me/payouts` gövdesi `{amount, currency}`:
   - `amount > 0`, en fazla 2 ondalık; `currency` satıcının bakiyesinde olan bir para birimi.
   - `amount ≤ available` değilse **409 `payout.insufficient_balance`** (sessiz kırpma yok).
   - Aynı satıcı+para birimi için **tek** açık (`requested`) talep: ikinci talep **409
     `payout.already_requested`**.
   - Başarı: **201** + `{id, vendorId, amount, currency, status:"requested", requestedAt}`.
   - `Idempotency-Key` **zorunlu**; aynı anahtar + aynı gövde tekrarında **200** aynı talep döner,
     farklı gövdeyle **409 `idempotency.conflict`**.
4. **Karar (admin).** `GET /api/settlement/payouts?status=requested|paid|rejected` (default
   `requested`) ve `POST /api/settlement/payouts/{id}/paid`, `POST /api/settlement/payouts/{id}/rejected`
   (gövde `{note?}`). Yalnız `admin` rolü. Yalnız `requested` durumundan geçiş yapılır; başka durumdan
   geçiş **409 `payout.invalid_state`**. Bilinmeyen talep **404 `payout.not_found`**.
   Kararlar `decided_at` + `decided_by` (admin `sub`) taşır.
5. **Bakiye etkisi.** `requested` bakiyeyi **rezerve eder** (available düşer); `rejected` rezervi
   **geri bırakır** (available yükselir); `paid` kalıcı olarak düşük kalır (defter değişmez — payout
   bir defter satırı değildir).
6. **Yarış/tekrar.** İki paralel payout talebi aynı satıcı+para birimi için → yalnız biri 201, diğeri
   409 (`payout.already_requested`) veya idempotency anahtarı aynıysa 200. Bakiye kontrolü **tek
   transaction'da** (satır kilidi/koşullu insert) yapılır; negatif bakiyeye izin veren yarış yok.
7. **Satıcı arayüzü.** `/[locale]/seller` sayfasına "Hakediş" bölümü: para birimi başına
   `brüt satış / komisyon / iade / kullanılabilir bakiye`, son 10 defter satırı, açık payout talebi ve
   **talep formu** (tutar + para birimi). Talep BFF `/api/seller/payouts` (POST) üzerinden gider;
   hata `code`'ları kullanıcıya anlaşılır metinle gösterilir (TR/EN/DE/RU). Admin kararı için UI yok.
8. **Yetki.** Satıcı uçları `vendor` rolü ister: tokensız 401, `customer` 403 `auth.forbidden`.
   Admin uçları `admin` ister. Satıcı, admin payout uçlarını çağırırsa 403. Admin, satıcı `/me/*`
   uçlarını çağırırsa 403 (rol ayrımı net).
9. **Kapsam dışı:** gerçek transfer, PSP, vergi/fatura, para birimi dönüşümü, payout iptali (satıcı
   tarafından), e-posta, admin UI, otomatik payout.

## Constraints
- **Migration** onaylı (lead, 2026-11-07): `payout_requests` tablosu + indeksler. Settlement DB'sine
  eklenir; başka servisin DB'si değişmez.
- Para `decimal` + `currency`; `double/float` yasak. Zaman yalnız `TimeProvider`.
- Yeni NuGet paketi yok; minimal API; controller yok. B/C aynı servis (Settlement) içinde kalır.
- `payout` **defter satırı değildir**; defter append-only kalır (D-P26-3). Bakiye iki kaynaktan hesaplanır.
- `docs/`+`specs/` ajan tarafından düzenlenmez; mevcut `item.upserted`/`payment.*` sözleşmeleri değişmez.

## Context (ölçülen)
- `src/Services/Settlement/Settlement.Api`: `LedgerEntry.VendorAmount` (satış +, iade −),
  `SettlementQueries.GetSummaryAsync` (para birimi bazlı toplamlar), `SettlementEndpoints` (admin grubu),
  `AuthPolicies.Admin` (P20-B).
- `docs/contracts` — payout için olay sözleşmesi **yok** (bilinçli; servis içi işlem).
- Web: `/[locale]/seller` (P20-A) sunucu bileşeni + `SellerPanel`; BFF `lib/seller-proxy.ts` +
  `/api/seller/items[/{id}]`; `lib/seller.ts` sunucu fetch deseni; `Session.roles` vendor kapısı.
- Test desenleri: `tests/Settlement.Tests/Infrastructure/*` (gerçek Postgres, RS256 token,
  `SettlementApiFactory`).

## Acceptance Criteria
| ID | Kriter (tek başına test edilebilir) | Test |
|---|---|---|
| AC-1 | Satıcı özeti/ledger yalnız kendi `sub`'ını görür; başka satıcının toplamları görünmez; tokensız 401, `customer` 403, `vendor` 200 | `SellerSummaryTests` |
| AC-2 | `availableAmount` = defter − (requested+paid) para birimi başına; satış/iade/payout senaryoları | `PayoutBalanceTests` |
| AC-3 | Talep doğrulama: `amount` 0, negatif, 3 ondalık, bakiye+0.01 → 400/409; tam bakiye 201; `currency` yok/geçersiz → 400 | `PayoutRequestTests` |
| AC-4 | Tek açık talep: ikinci talep (farklı anahtar) 409 `payout.already_requested`; aynı anahtar+gövde 200 aynı id; farklı gövde 409 `idempotency.conflict` | `PayoutRequestTests` |
| AC-5 | Admin kararı: `requested→paid` 200 (available kalıcı düşer), `requested→rejected` 200 (available geri gelir); tekrar karar 409; bilinmeyen 404; admin olmayan 403 | `PayoutAdminTests` |
| AC-6 | Yarış: iki paralel talep bakiye sınırında → tek 201, diğeri 409; bakiye negatife düşmez | `PayoutConcurrencyTests` |
| AC-7 | Satıcı paneli: hakediş bölümü EN/TR'de görünür, bakiye/talep formu çalışır, hatalar (`insufficient_balance`, `already_requested`) anlaşılır metne çevrilir | Canlı UI + `payout-smoke` |
| AC-8 | Regresyon: tam süit yeşil (465 + yeni); `booking-smoke`, `settlement-smoke`, `seller-smoke`, `auth-smoke` PASS; settlement healthy | Tam süit + canlı smoke |

### Sınır değerleri (kanıtta ayrıca)
- `amount`: 0.01, tam bakiye, tam bakiye + 0.01, 0, negatif, 1.234 (3 ondalık), 1e6 (bakiye yok).
- Aynı `Idempotency-Key` 3 kez; aynı anahtar farklı gövde; iki para birimi (EUR/USD) ayrı bakiyeler.
- `requested` varken ikinci talep; `paid` sonrası; `rejected` sonrası yeniden talep.
- Admin kararı iki kez; `paid` talebi `rejected` yapmaya çalışmak.

## Definition of Done
- [ ] Her AC'nin testi yeşil (birim + Postgres entegrasyonu + yarış testi)
- [ ] Sınır değerler testte
- [ ] Migration canlı `settlement` DB'sinde uygulandı
- [ ] Satıcı paneli canlıda EN/TR ekran görüntüsüyle doğrulandı; runbook/projectstatus kapanışta
- [ ] Kanıt paketi tamam

## Verification Evidence
- Build/test çıktısı:
- Migration notu:
- Canlı kanıt (satış → bakiye → talep → admin paid → bakiye):
- Ekran görüntüsü (`/[locale]/seller` hakediş bölümü EN+TR):
- Trace/log:

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | |
| Düzeltme turu sayısı | |
| Bulgu gerçek/gürültü | |
| Regresyon | |
| Kaçan hata | |
