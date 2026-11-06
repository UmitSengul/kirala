# 0023 — Kısmi iade (Payment) — P17

> Durum: **KAPANDI (2026-11-06 22:20)** — merge `ac129b7`, tag `p17`. Plan: `specs/plans/0023-plan.md` (D-P17-*).
> Borç: #25. Önceki spec: `0007-payment.md` (rev 2: yalnız tam iade — D-P5-3). Sözleşme:
> `docs/contracts/openapi/payment.yaml`, `docs/contracts/events/payment-refunded.v1.json`.

## Intent
Bugün iade yalnız **tam** yapılabiliyor (`Captured` → `Refunded`). Bu yüzden ceza/kesinti politikası
uygulanamıyor: hasarlı ekipman, geç iptal, kısmi hizmet bedeli gibi senaryolarda müşteriye tutarın bir
kısmı iade edilemiyor. P17 ödemeye **kalan bakiye** kavramını ekler: birden çok iade, her biri kalan
bakiyeden düşer, bakiye sıfırlanınca ödeme `Refunded` olur. Booking'in mevcut "tam iade" çağrısı
değişmez (boş tutar = kalan bakiye).

## Requirements (davranış)
1. **Veri:** `Payment.RefundedAmount` (decimal, **default 0**, negatif olamaz) + `PaymentStatus.PartiallyRefunded`
   (kalan bakiye > 0 iken). `Amount` başlangıç tutarıdır, değişmez. Kalan = `Amount - RefundedAmount`.
2. **Refund ucu** (`POST /api/payments/{id}/refund`, `Idempotency-Key` zorunlu):
   - `amount` **opsiyonel**; boş/null → **kalan bakiye** (tam kalan iade).
   - `amount` ≤ 0 → **400 `amount.invalid`**; `amount` > kalan → **409 `refund.exceeds_amount`**.
   - Ödeme `Captured`/`PartiallyRefunded` değilse → **409 `payment.invalid_transition`**.
   - Para birimi gövdede yok; ödemenin para birimi kullanılır.
   - Başarı: `RefundedAmount += amount`; kalan 0 → `Refunded`, aksi `PartiallyRefunded`;
     yanıt `Refund` (id, paymentId, status=Refunded, amount, reason, createdAt).
3. **Idempotency:** aynı anahtar tekrarı **aynı** iadeyi döndürür (200), ikinci kez düşmez;
   aynı anahtar farklı gövdeyle → **409 `idempotency.conflict`** (mevcut kural).
4. **Eşzamanlılık:** iki paralel iade toplamı `Amount`'ı aşamaz; kaybeden **409 `refund.exceeds_amount`**.
   Kayıp güncelleme olmaz (`RefundedAmount = expected` koşullu güncelleme + satır kilidi).
5. **Sağlayıcı hatası:** iade sağlayıcıda başarısızsa **hiçbir** durum değişmez (ne `RefundedAmount`
   ne durum) → **503 `payment.unavailable`**; aynı anahtarla tekrar denendiğinde iade gerçekleşir.
6. **Olay:** `payment.refunded` zarfı **v1 kalır** (additive alan): `amount` = bu iadenin tutarı,
   `refundedAmount` = kümülatif iade, `remainingAmount` = kalan. Ek alanlar `required` olur; şema güncellenir.
7. **Sözleşme:** `payment.yaml` refund açıklaması kısmi iadeye göre düzeltilir; `refund.partial_not_allowed`
   kodu **artık üretilmez** (sabit geriye uyumluluk için kalabilir, testlerde kullanılmaz).
8. **Booking etkisi:** Booking iade çağrısında tutar göndermiyor → kalan bakiye iadesi olur; tam iade
   senaryosu birebir korunur (regresyon).

## Constraints
- Para `decimal` + `amount/currency`; `double/float` yasak. Zaman `TimeProvider`.
- **Migration** eklenir (kolon default 0) — onaylandı (kullanıcı, 2026-11-06); geri alma: kolon drop.
- `.NET` minimal API deseni korunur; yeni uç yok, yalnız mevcut ucun sözleşmesi genişler.
- `src/Services/Booking` P17'de **değişmez** (P18 kapsamı). `docs/`+`specs/` ajan yazmaz.
- Testler: mevcut Payment testleri zayıflatılmaz; yeni AC'ler için test eklenir.

## Context (ölçülen)
- `Payment` ve `Refund` entity'leri (Payment.cs/Refund.cs), `PaymentStatus` geçişleri yalnız
  `Captured → Refunded`.
- `PaymentService.RefundAsync`: `refund.partial_not_allowed` guard'ı, sağlayıcı çağrısı, outbox olayı,
  `ResolveRefundRaceAsync`, `ExecuteUpdate` + transaction deseni.
- `RefundResponse` alanları; `PaymentErrors` kodları; `payment-refunded.v1.json` `additionalProperties: false`.
- Booking, Payment'ı `POST /payments/{id}/refund` ile çağırıyor (tutar göndermeden).

## Acceptance Criteria
- **AC-1 (kısmi):** 100 birimlik `Captured` ödemeden **30** iade → 200; `RefundedAmount=30`,
  `Status=PartiallyRefunded`; GET Payment aynı değerleri gösterir.
- **AC-2 (kalan/tamamlama):** ardından **70** iade → 200, `Status=Refunded`, `RefundedAmount=100`;
  bir sonraki 0,01 iade → **409 `refund.exceeds_amount`**.
- **AC-3 (tutar boş):** 100'lük ödemeden 30 iade sonrası **tutsuz** iade → kalan **70** iade edilir,
  `Status=Refunded`.
- **AC-4 (idempotency):** aynı `Idempotency-Key` ile tekrar → aynı `refund.id`, `RefundedAmount` artmaz.
- **AC-5 (yarış):** 100'lük ödemeye paralel **60+60** → tam biri 200, diğeri **409 `refund.exceeds_amount`**;
  `RefundedAmount=60` (kayıp güncelleme yok).
- **AC-6 (geçersiz):** `amount=0`/`-1` → **400 `amount.invalid`**; `Authorized`/`Voided` ödemede iade →
  **409 `payment.invalid_transition`**; bilinmeyen ödeme → **404 `payment.not_found`**.
- **AC-7 (sağlayıcı hatası):** sağlayıcı `Unavailable` → **503 `payment.unavailable`**, `RefundedAmount`
  ve durum **değişmez**; aynı anahtarla tekrar → 200 ve tek iade satırı.
- **AC-8 (olay/sözleşme):** `payment.refunded` payload'ında `amount`, `refundedAmount`, `remainingAmount`
  doğru; `docs/contracts/events/payment-refunded.v1.json` şeması bu alanları `required` yapar ve doğrular;
  Booking tarafındaki tam-iade akışı bozulmaz (booking smoke PASS).
- **AC-9 (regresyon):** `dotnet test Kirala.slnx` → **301 + yeni testler**; `payment-smoke` PASS;
  canlı uçta kısmi iade + kalan iade + 409 senaryosu doğrulanır.

### Sınır değerleri (kanıtta ayrıca)
- `amount = remaining` (tam), `amount = remaining + 0.01` (409), `amount = 0` (400), `amount = -1` (400).
- İki kısmi iade (30+30) sonra kalan 40 → tutsuz iade 40.
- Aynı anahtar aynı gövde (replay), aynı anahtar farklı tutar (409 `idempotency.conflict`).
- Para birimi: USD ödemede iade tutarı da USD (gövdede currency yok).

## Verification Evidence (2026-11-06 22:00–22:20)
- **Testler:** `Payment.Tests` **52/52** (44 → 52; +8). Tam süit **309/309** (Booking 107, Payment 52,
  Availability 66, Catalog 64, Search 16, Messaging 4). `dotnet ef migrations has-pending-model-changes` →
  "No changes".
- **Migration:** `20261106204500_AddRefundedAmountAndPartialRefund` canlı `payment` DB'sine `MigrateOnStartup`
  ile uygulandı (`Applying migration ...`); `payments.refunded_amount` kolonu ve check constraint mevcut.
- **Canlı (payment-smoke, desktop):** authorize 201 → capture 200 → **kısmi iade 10.00 → 200
  `PartiallyRefunded` + `refundedAmount=10`** → **kalan iade (tutsuz) → 200 `Refunded` + `refundedAmount=45`**
  → replay 200 (aynı refundId) → **aşan iade 0.01 → 409 `refund.exceeds_amount`** → GET 200 `Refunded`.
- **DB:** `refunds` satırları 10.00 + 35.00 (kümülatif 45.00), `payments.refunded_amount` 45.00; outbox
  `payment.refunded` payload'ı `amount`/`refundedAmount`/`remainingAmount` (Money) doğru; yayınlanmamış
  refunded olay **0** (82/82 published).
- **Regresyon:** `booking-smoke` **PASS** (Booking tutar göndermiyor → kalan bakiye = tam iade; davranış aynı).

### DoD
- [x] `RefundedAmount` + `PartiallyRefunded` + migration (AC-1/AC-2)
- [x] Tutsuz iade = kalan bakiye (AC-3); idempotency replay/conflict (AC-4)
- [x] Paralel 60+60 tek kazanır, kayıp güncelleme yok (AC-5); geçersizler 400/409/404 (AC-6)
- [x] Sağlayıcı hatasında değişmezlik + retry (AC-7); olay/şema güncel (AC-8)
- [x] Regresyon: 309/309 + smoke'lar (AC-9)

### Sapmalar / bilinçli sınırlar
- Olayda `refundedAmount`/`remainingAmount` **Money** (`{amount,currency}`) olarak modellendi (Kural 4);
  düz sayı değil.
- `refund.exceeds_amount` HTTP kodu **400 → 409** (sözleşme + smoke güncellendi; eski test beklentisi
  zayıflatılmadan değiştirildi).
- Yarış kaybedeni için plan "doğrudan 409" diyordu; bakiye yeten eşzamanlı iadeleri haksız reddetmemek için
  **en fazla 3 taze deneme** eklendi (60+60'ta sonuç yine tek 200 / tek 409).
- `refund.partial_not_allowed` sabiti geriye uyum için duruyor, **artık üretilmiyor**.
- `payment-smoke` kısmi iade + kalan iade + 409 adımlarına güncellendi (lead).
- Gerçek PSP kısmi iade desteği simülatörde varsayılıyor; gerçek sağlayıcıya geçişte doğrulanmalı (yeni borç notu).
