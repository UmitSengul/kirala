# 0007 — Payment: yetkilendirme, tahsilat, iade (P5)

> Durum: **onaylandı rev 2** — P5-A uygulandı; rev 2 (P5-B öncesi): yalnız tam iade + void idempotent (plan: `specs/plans/0007-plan.md`, D-P5-*).
> Bu dilim Booking'deki sahte ödeme yolunu gerçek bir servisle değiştirir. Gerçek PSP (Stripe vb.) kapsam dışı; sağlayıcı **simüle** edilir.

## Intent
Müşteri rezervasyonu kesinleştiğinde para gerçekten "çekilmiş" olsun: önce yetki alınır, sonra tahsil edilir; rezervasyon iptal edilirse para iade edilir. Aynı istek iki kez gelirse müşteri iki kez ödeme yapmasın, iki kez iade almasın. Sağlayıcı hatası para kaybına değil, temiz bir telafiye dönüşsün.
Başarı: 20 eşzamanlı aynı istekte **tek** ödeme; tahsilat hatasında yetki bırakılır ve rezervasyon iptal edilir; iptal edilen rezervasyonun iadesi tek ve tamdır; sağlayıcı reddinde kayıt "reddedildi" olarak kalır (silinmez).

Bilinçli olarak yapılmayacak: gerçek PSP entegrasyonu, 3-D Secure, webhook, taksit, kısmi iade politikaları, vergi (P6), komisyon/satıcı ödemesi.

## Requirements (davranış)
- Rezervasyon için tutar + para birimiyle **yetki** alınır; aynı anahtarla tekrar gelirse yeni yetki açılmaz, ilk sonuç döner.
- Yetkilendirilmiş ödeme **tahsil** edilir; tahsilat başarısız olursa yetki bırakılır ve ödeme "yetkili" kalır (yeniden denenebilir).
- Tahsil edilmiş ödeme **tam olarak iade** edilir; iade idempotenttir, tutarı ya boştur ya ödeme tutarına eşittir (kısmi iade reddedilir) ve ödemeyi aşamaz.
- Zaten iptal edilmiş (void) yetki yeniden iptal edilirse sonuç aynıdır (idempotent), yeni olay yazılmaz.
- Yetkilendirilmiş ama tahsil edilmemiş ödeme **iptal** edilebilir (void); tahsil edilmiş ödeme void edilemez (iade gerekir).
- Sağlayıcı reddederse ödeme `Declined` olur; aynı rezervasyon için yeni yetki yeni bir ödeme kaydı açar.
- Her durum değişikliği dışarıya duyurulacak bir olay bırakır (tahsilat, iade) ve olay durumla **aynı transaction'da** yazılır.
- Geliştirmede sağlayıcı sonucu istek başlığıyla belirlenebilir (başarılı/red/zaman aşımı); bu yol üretimde kapalıdır.

## Constraints
- **Para:** `amount` + `currency` (ISO 4217), `decimal(18,2)`; `double`/`float` yasak. Tutar > 0. Para birimi değişmez; dönüşüm yok.
- **Kimlik:** iç API, servisler arası; kullanıcı JWT'si yok (P6). `bookingId` + `customerId` taşınır.
- **Idempotency:** `Idempotency-Key` zorunlu (authorize/capture/refund). Anahtar + istek gövdesi eşleşirse aynı sonuç; farklı gövde → `409 idempotency.conflict`. Capture ve void ayrıca **durumla** idempotenttir (zaten `Captured` → capture aynı yanıt, zaten `Voided` → void aynı yanıt).
- **Sağlayıcı:** `IPaymentProvider` portu + **simüle** uygulama. `Payment:Provider:Mode` = `simulated` (yalnız Development) | `unavailable` (varsayılan/prod) | `real` (P5'te yok → startup hatası).
- **Zaman:** `TimeProvider`; `DateTime.UtcNow` yok.
- **Minimal API**, RFC 7807 + `code`; Türkçe metin yok.
- **KAPSAM DIŞI:** gerçek PSP, webhook, 3DS, kısmi iade, vergi, komisyon, UI.

## Context
- ADR-0002 (senkron/asenkron), ADR-0003 (saga: Authorize → ConfirmHold → Capture), ADR-0004 (veri sahipliği).
- Sözleşmeler: yeni `docs/contracts/openapi/payment.yaml`, `docs/contracts/events/payment-captured.v1.json`, `payment-refunded.v1.json`; `booking.yaml` (Booking tarafı).
- Önceki dilim: `specs/0005-booking.md` (saga, D-P3-3 fake ödeme), `specs/0006-outbox-publisher.md` (outbox).

## Acceptance Criteria

### Payment servisi
| ID | Kriter | Test |
|---|---|---|
| AC-1 | Yetki: geçerli istek → `201 Authorized`, kayıt oluşur; aynı anahtar → `200` aynı `paymentId`, ikinci sağlayıcı çağrısı yok | `PaymentAuthorizeTests.AC_1_yetki_ve_idempotent_replay` |
| AC-2 | Aynı anahtar + farklı gövde → `409 idempotency.conflict`; yeni kayıt yok | `AC_2_ayni_anahtar_farkli_govde_409` |
| AC-3 | Sağlayıcı reddi → `402 payment.declined`, kayıt `Declined`, outbox olayı yok | `AC_3_saglayici_reddi_declined` |
| AC-4 | Tahsilat: `Authorized → Captured`, `payment.captured` outbox'ta (aynı transaction); ikinci capture idempotent, **tek** olay | `PaymentCaptureTests.AC_4_tahsilat_ve_idempotent` |
| AC-5 | Tahsilat hatası (timeout/nack) → `503 payment.unavailable`, durum `Authorized` kalır (yeniden denenebilir) | `AC_5_tahsilat_hatasi_durumu_bozmaz` |
| AC-6 | Void: `Authorized → Voided`; `Captured` için void → `409 payment.invalid_transition`; zaten `Voided` → `200` (idempotent, yeni olay yok); void edilmiş ödemede capture → `409` | `PaymentVoidTests.AC_6_void_kurallari` |
| AC-7 | İade: `Captured → Refunded`, `payment.refunded` olayı; ikinci iade aynı `refundId` (tek kayıt) | `PaymentRefundTests.AC_7_iade_ve_idempotent` |
| AC-8 | İade yalnız tam: `amount` boş veya ödeme tutarına eşit → `Refunded`; kısmi tutar → `400 refund.partial_not_allowed`; ödemeyi aşan tutar → `400 refund.exceeds_amount`; reddedilen iadede durum ve `refund` kaydı değişmez | `AC_8_iade_tutari_asamaz`, `AC_8_kismi_iade_reddedilir` |
| AC-9 | Para doğrulama: tutar 0/negatif → `400 amount.invalid`; desteklenmeyen para birimi → `400 currency.unsupported` | `PaymentValidationTests.AC_9_para_kurallari` |
| AC-10 | Sınır: 0,01 kabul; 9.999.999,99 kabul; 10.000.000,00 red (tavan) | `AC_10_tutar_sinirlari` |
| AC-11 | Simülasyon başlığı yalnız Development: `X-Payment-Simulation: decline/timeout/ok`; Production'da `400 simulation.not_allowed` | `AC_11_simulasyon_yalniz_dev` |
| AC-12 | 20 eşzamanlı aynı anahtar → tek ödeme, tek sağlayıcı çağrısı | `PaymentConcurrencyTests.AC_12_20_paralel_tek_odeme` |

### Booking entegrasyonu
| ID | Kriter | Test |
|---|---|---|
| AC-13 | Booking gerçek Payment ile: create → `Authorized → Captured`, booking `Confirmed`; `paymentId` booking'de saklanır | `BookingPaymentTests.AC_13_gercek_payment_ile_create` |
| AC-14 | Tahsilat hatasında: void + hold bırakılır, booking `Cancelled` (neden `payment_unavailable` — sözleşme enum'u `capture_failed` içermez), istemciye `503 payment.unavailable` | `AC_14_tahsilat_hatasi_telafi` |
| AC-15 | İptal: tam iade + `CancelReservation`; ikinci iptal tek iade (idempotent) | `AC_15_iptal_iade_idempotent` |
| AC-16 | Payment erişilemez → `503 payment.unavailable`; hold açık kalmaz | `AC_16_payment_erisilemez` |

## Sınır değerleri (testte ayrıca)
| Alan | Değerler |
|---|---|
| tutar | 0, 0,01, 9.999.999,99, 10.000.000,00 |
| iade | tam tutar, tam − 0,01 (kısmi → 400), tam + 0,01 (aşım → 400), 0 (`amount.invalid`) |
| eşzamanlılık | 20 aynı anahtar; 2 farklı anahtar aynı booking |
| idempotency anahtarı | yok, `""`, UUID olmayan, geçerli |
| zaman | `expires_at` benzeri yok; `created_at/updated_at` `TimeProvider` |

## Revizyonlar
| Rev | Tarih | Değişiklik | Neden |
|---|---|---|---|
| 1 | 2026-11-05 | İlk taslak | — |
| 2 | 2026-11-05 | AC-6: zaten `Voided` → `200`; AC-8: yalnız tam iade, `refund.partial_not_allowed` | D-P5-3 zaten "tam iade" diyordu; uygulama kısmi tutarı kabul edip ödemeyi `Refunded` işaretliyordu — para durumu yalanı. Void retry'ı telafi akışında 409'a dönüşüyordu. |

## Definition of Done
- [x] AC-1…AC-12 testli ve yeşil (P5-A, 33 test)
- [x] AC-13…AC-16 testli ve yeşil (P5-B)
- [x] `./scripts/test.sh` yeşil; mevcut 193 test zayıflatılmadı → **226/226** (193 + 33)
- [x] Mutasyon: idempotency unique index kaldırılınca AC-12 kırmızı
- [x] Mutasyon: outbox ayrı transaction'a alınınca AC-4 kırmızı
- [x] Mutasyon: kısmi-iade guard'ı kaldırılınca AC-8 kırmızı; capture'ta `Voided → 200` geri konunca AC-6 kırmızı
- [x] `payment` DB + `payments`/`refunds`/`outbox` gerçek Postgres'te
- [x] Booking'deki fake ödeme yolu **kaldırıldı** (compose `Payments__Mode=real` + `Payment__BaseUrl=http://payment:8080`; fake yalnız testlerde)
- [x] `payment.captured`/`payment.refunded` sözleşmeleri + outbox yayını (P3b yayıncısı Payment'ta)
- [x] Compose: `payment` servisi + booking `depends_on payment healthy`; iki smoke da güncel
- [x] Lead: runbook + projectstatus + kalibrasyon

## Verification Evidence
- Build/test: `dotnet build Kirala.slnx` → 0 warning / 0 error. `dotnet test Kirala.slnx` → **226/226** (Catalog 61, Availability 57, Payment 33, Booking 75); P3b sonundaki 193 testin tamamı korundu, hiçbir mevcut teste dokunulmadı (`git diff main...HEAD -- tests/` yalnız `Payment.Tests`). Lead bağımsız koşusu: `Payment.Tests` 33/33 iki kez (ayrı ve tam süitte).
- Mutasyon (dördü de lead tarafından yeniden koşuldu, sonra kod geri yüklendi):
  1. `ux_payments_idempotency_key` migration'dan kaldırıldı → AC-12 kırmızı: `Assert.Single ... contained 20 items`.
  2. Capture'da commit outbox insert'ten öne alındı → `AC_4_outbox_ayni_transactionda` kırmızı: `Expected Authorized, Actual Captured`.
  3. Kısmi-iade guard'ı kaldırıldı → `AC_8_kismi_iade_reddedilir` kırmızı: `Expected BadRequest, Actual OK`.
  4. Capture'ta `Voided → 200` bloğu geri konuldu → `AC_6_void_kurallari` kırmızı (`Expected Conflict`) — bu blok lead bulgusuyla kaldırılmıştı.
- Gerçek DB: `payment` veritabanı migration'la kuruldu; smoke sonrası `payments` = `captured|declined|refunded`, `refunds` = 1 satır (45,00 EUR, `customer_cancelled`), `outbox` = 3 olay (`payment.captured` ×2, `payment.refunded` ×1) ve **üçünün de `published_at` dolu**. `published_at` yalnız broker ack'inden sonra yazıldığı için bu, yayının broker tarafından onaylandığının kanıtı.
- P5-B testleri (lead bağımsız): `Booking.Tests` **83/83** (üç koşu), tam süite **234/234** (Catalog 61 + Availability 57 + Payment 33 + Booking 83).
- P5-B mutasyonları (lead yeniden koştu): `CancelAsync`'teki iade çağrısı kaldırıldı → `AC_15_iptal_iade_idempotent` kırmızı; saga'daki capture kaldırıldı → `AC_13_gercek_payment_ile_create` kırmızı; `PaymentIdempotency.Refund` rastgele GUID'e çevrildi → AC-15 (2 test) kırmızı. Üçü de geri alındı, ağaç temiz.
- Yeni gerçek Payment kablolaması canlı (desktop): booking `Payments__Mode=real` + `Payment__BaseUrl=http://payment:8080`; `scripts/booking-smoke.sh` **PASS** (create → Confirmed, replay, conflict 409, cancel → Cancelled). DB kanıtı: Booking `cancelled|customer_cancelled` + `payment_reference` dolu; Payment `refunded` + **tek** `refund` satırı (deterministik anahtar `a21725d2-84c6-59ee-…`, UUIDv5); `booking.confirmed/booking.cancelled` ve `payment.captured/payment.refunded` olaylarının tamamı `published_at` dolu.
- Canlı iptal idempotency: aynı booking iki kez iptal → `200` + `200`, `payment.refunded` olayı **1**, `refunds` satırı **1**.
- Compose smoke (desktop, gerçek taşıma): `kirala-payment-1` **healthy**, `scripts/payment-smoke.sh` → **SMOKE PASS** (health → authorize 201 → replay 200 → decline 402 → capture 200 → capture replay → refund → refund replay → overpay 400 → get `Refunded`).
- Canlı rev 2 doğrulaması (aynı konteyner): kısmi iade `400 refund.partial_not_allowed` + ödeme `Captured` kalır; iki kez void `200`; void sonrası capture `409 payment.invalid_transition`.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | 2 (rev 2: yalnız tam iade + idempotent void + void'da capture 409) |
| Düzeltme turu | 3 (ajan rev 2; lead capture-after-void; lead Availability bütçesi + zombi test) |
| Bulgu gerçek/gürültü | 5 / 0 (kısmi iade "Refunded" yalanı; void retry 409; capture-after-void 200; 2 sn iç çağrı bütçesi → AC-14 flake; `real` modu için zombi test) |
| Regresyon | 0 (193 mevcut test korundu; 234/234) |
| Kaçan hata | Kısmi iade (AC yalnız üst sınırı yazıyordu); capture-after-void (kopyala-yapıştır blok); zombi test (davranış değişti, test adı/iddiası eskidi ama yeşil kaldı) |
