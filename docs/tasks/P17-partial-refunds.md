# Paket P17 — Payment'ta kısmi iade (`RefundedAmount` + `PartiallyRefunded`)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0023-partial-refunds.md` (AC-1…AC-9).
> Plan: `specs/plans/0023-plan.md` (D-P17-1…7). **P16 merge edilmiş olmalı** (main `p16`, docs `8887fd0`).
> Yeni bağımlılık **yok**; migration **onaylandı** (kullanıcı, 2026-11-06). Booking değişmez.

## 1. Rol ve kapsam
- **Görev:** Payment'a kalan bakiye (`RefundedAmount`) ve `PartiallyRefunded` durumunu ekle; refund ucunda
  tutar opsiyonel (boş = kalan), yarış/idempotency/sağlayıcı hatası kurallarını uygula; olayı ve sözleşmeyi
  güncelle; testleri yaz.
- **Yazma izni (yalnız bunlar):**
  - `src/Services/Payment/Payment.Api/**` (entity, durum, servis, endpoint, modeller, olay, migration)
  - `tests/Payment.Tests/**` (yeni testler + `partial_not_allowed` testinin dönüşümü)
  - `docs/contracts/openapi/payment.yaml`, `docs/contracts/events/payment-refunded.v1.json`
    (sözleşme güncellemesi bu paket için **izinli**; başka docs dosyasına dokunma)
- **Yazma YASAK:** `src/Services/Booking/**`, diğer servisler, `docs/` (contracts hariç), `specs/`,
  `frontend/`, `deploy/`, `infra/`, `scripts/`.
- **Okuma:** `AGENTS.md`, spec/plan 0023, `src/Services/Payment/Payment.Api/**`,
  `tests/Payment.Tests/**`, `docs/contracts/{openapi/payment.yaml,events/payment-refunded.v1.json}`,
  `docs/conventions.md`, `docs/testing.md`.

## 2. Deliverable

### 2.1 Veri + durum
- `Payment.RefundedAmount` (**decimal**, `NOT NULL DEFAULT 0`), `PaymentStatus.PartiallyRefunded`.
- `PaymentTransitions`: `Captured → PartiallyRefunded`, `Captured → Refunded`,
  `PartiallyRefunded → PartiallyRefunded`, `PartiallyRefunded → Refunded`; diğerleri yok.
- EF migration (mevcut migration desenine uy; `MigrateOnStartup` ile uygulanır).

### 2.2 `RefundAsync`
- `amount` null → kalan (`Amount - RefundedAmount`); `amount <= 0` → `amount.invalid`;
  `amount > kalan` → `refund.exceeds_amount`; ödeme `Captured`/`PartiallyRefunded` değil → `invalid_transition`.
- Koşullu güncelleme: `WHERE Id=@id AND RefundedAmount=@expected AND Status IN (Captured, PartiallyRefunded)`;
  etkilenen 0 → durum/bakiye tazelemesiyle 409. Probe yarışın kaybeden tarafı **tek** kez sonuç üretir.
- Sağlayıcı hatası → rollback; `RefundedAmount`/durum değişmez; **503 `payment.unavailable`**.
- İdempotency replay: aynı anahtar → aynı refund (200); farklı tutar/neden → `idempotency.conflict`.
- `refund.partial_not_allowed` **artık üretilmez** (sabit kalabilir; testte kullanılmaz).

### 2.3 Olay + sözleşme
- `payment.refunded` payload: `amount` (bu iade), `refundedAmount` (kümülatif), `remainingAmount` (kalan).
- `docs/contracts/events/payment-refunded.v1.json`: iki alan `required`, `additionalProperties:false` korunur.
- `docs/contracts/openapi/payment.yaml`: refund `amount` açıklaması (boş = kalan; kısmi serbest),
  `Payment.status` enum'una `PartiallyRefunded`, `Payment` şemasına `refundedAmount` (varsa), 409 açıklaması.

### 2.4 Testler (`tests/Payment.Tests`)
- AC-1 kısmi; AC-2 tamamlama + exceeds 409; AC-3 tutarsız (boş = kalan); AC-4 idempotency replay +
  farklı tutarla conflict; AC-5 paralel 60+60 (tek kazanan, kayıp güncelleme yok); AC-6 geçersiz tutar /
  yanlış durum / 404; AC-7 sağlayıcı hatası → 503 + durum değişmez + retry; AC-8 olay alanları.
- Mevcut testler zayıflatılmaz; `partial_not_allowed` testi kısmi kabul testine dönüşür.

### 2.5 Kapılar
```bash
dotnet build Kirala.slnx
DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=$HOME/../.nuget-packages \
KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me' \
  dotnet test tests/Payment.Tests/Payment.Tests.csproj     # kendi süitin
```
Tam süit + canlı doğrulama lead'de (`payment-smoke`, canlı kısmi iade, `booking-smoke`).

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1/AC-2/AC-3 | Payment testleri + canlı curl (kısmi → tamam → exceeds) |
| AC-4 | aynı anahtar replay + conflict testi |
| AC-5 | paralel 60+60 testi (tek kazanır) |
| AC-6 | sınır testleri (0/-1/yanlış durum/404) |
| AC-7 | fake provider `Unavailable` → 503 + değişmezlik + retry |
| AC-8 | olay payload testi + şema doğrulaması + `booking-smoke` |
| AC-9 | tam süit sayısı + `payment-smoke` (lead) |

## 4. Notlar
- Migration adı `AddRefundedAmountAndPartialRefund` gibi anlamlı olsun; geri alma notu rapora yazılır.
- Provider arayüzü kısmi tutarı destekliyor mu kontrol et; simülatörde desteklenmiyorsa **dokunma**,
  raporda soru olarak bildir (Kural 0).
- Kanıt raporunda diff özeti, test çıktıları, AC↔test tablosu ve canlı doğrulanmayan maddeler.
- Commit atma; lead commit'leyecek.
