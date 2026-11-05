# 0005 — Booking: hold → rezervasyon (saga + outbox)

> Durum: **taslak rev 1** — insan onayı bekliyor (plan: `specs/plans/0005-plan.md`, D-P3-*).
> Kapsam: **P3a** (Booking çekirdeği + saga + outbox yazımı). Ödeme servisi, outbox yayını, JWT: sonraki dilimler.

## Intent
Müşteri seçtiği ekipmanı seçtiği tarih aralığı için kiralasın. Bunun için önce ekipman kısa süreliğine kilitlenir (hold), sonra ödeme yetkilendirilir, sonra kilit rezervasyona dönüşür. Herhangi bir adım patlarsa alınan kilit geri bırakılır; müşteri iki kez ödeme yapmaz, aynı isteği tekrar gönderse de tek rezervasyon oluşur.
Başarı: aynı `Idempotency-Key` ile gelen 20 eşzamanlı istekte **tek** booking; ödeme reddinde hold serbest kalır ve aralık yeniden müsait olur; süreç yarıda çökse bile geride "sahipsiz kilit" kalmaz.

Bilinçli olarak yapılmayacak: gerçek ödeme tahsilatı (capture), iade, komisyon, satıcı ödemesi, outbox'ın RabbitMQ'ya yayını, JWT doğrulaması, takvim.

## Requirements (davranış)
- Rezervasyon isteği ekipman + tarih aralığı ile gelir; müşteri kimliği ve pazar bilgisi isteğe eşlik eder.
- İstek en fazla bir kez işlenir: aynı anahtarla gelen tekrar istek yeni rezervasyon üretmez, ilk sonucu döner; aynı anahtarla **farklı** içerik gelirse reddedilir.
- Fiyat, istek anındaki günlük ücret ve gün sayısından hesaplanır ve rezervasyona **snapshot** edilir (sonradan ürün fiyatı değişse de rezervasyon değişmez).
- Adımlar: kilitle → yetkilendir → rezervasyona dönüştür. Kilitleme başarısızsa (çakışma) rezervasyon oluşmaz; yetkilendirme başarısız/hatalıysa kilit geri bırakılır ve rezervasyon iptal edilmiş olarak kalır (kayıt silinmez).
- Rezervasyon iptal edilebilir; iptal kilidi geri bırakır ve tekrar çağrılabilir (idempotent).
- Her durum değişikliği kalıcı bir olay kaydı ve dışarıya duyurulacak bir olay bırakır; ikisi durumla **aynı transaction'da** yazılır.
- Müşteri yalnız kendi rezervasyonunu görebilir/iptal edebilir; başkasınınki "yok" gibi davranır (varlık sızdırılmaz).

## Constraints
- **Para:** `amount` + `currency`; `decimal(18,2)`; `double`/`float` yasak. Günlük ücret Catalog'dan gelir (Booking fiyat sahibi değil), para birimi pazarın para birimidir. Dönüşüm yok.
- **Gün sayısı:** `ceil((end - start) / 24 saat)`, en az **1**. `end > start`, süre ≤ **90 gün** (Availability ile aynı sınır). `start` geçmişte olamaz (`now`; `TimeProvider`).
- **Zaman:** tüm saklama UTC (`timestamptz`); `DateTime.UtcNow` yok.
- **Pazar:** `X-Market` zorunlu (`US|DE|TR|RU`, trim + case-insensitive). Ürün, isteğin pazarında yoksa rezervasyon oluşmaz.
- **Kimlik:** P3a'da `X-Customer-Id` başlığı (UUID). *Dev-only*; P6'da JWT `sub` ile değişecek (D-P3-2).
- **Envanter kararı yalnız Availability'de**; Booking hold/confirm çağırır, çakışma kuralını kopyalamaz (ADR-0004).
- **Idempotency:** `Idempotency-Key` zorunlu (UUID). Availability'ye türetilmiş anahtar geçirilir (`booking:{bookingId}`) → tekrar denemede ikinci kilit açılmaz.
- **İptal penceresi:** iptal yalnız `period.start > now` iken; başladıktan sonra `409 booking.cancel_window_closed` (erken dönüş/iade P6).
- **Minimal API**, RFC 7807 `application/problem+json` + makine okunur `code`; Türkçe/yerelleşmiş metin yok.
- **KAPSAM DIŞI:** gerçek ödeme servisi ve capture/refund (P4/P5), outbox yayını + RabbitMQ (P3b), JWT/Keycloak doğrulaması (P6), teslim/iade yaşam döngüsü (`PickedUp`…`LateReturned`), takvim, UI.

## Context
- ADR-0002 (senkron/asenkron), ADR-0003 (saga orkestrasyonu: Booking orkestre eder), ADR-0004 (veri sahipliği + snapshot), ADR-0005 (pazar/dil).
- Sözleşmeler: `docs/contracts/openapi/booking.yaml` (uçlar), `docs/contracts/events/booking-confirmed.v1.json`, yeni `docs/contracts/events/booking-cancelled.v1.json`, `docs/contracts/availability.proto` (CreateHold/ReleaseHold/ConfirmHold).
- Önceki spec'ler: 0001 (hold, AC-7 confirm sonrası aralık kapalı), 0002/0003 (Catalog fiyat + pazar filtresi).

## Acceptance Criteria

| ID | Kriter (tek başına test edilebilir) | Test |
|---|---|---|
| AC-1 | Geçerli istek → `201`; `status=Confirmed`; `total = daily × days`; `currency` = pazarın para birimi; DB'de `hold_id` + `payment_reference` dolu (yanıtta **gösterilmez**) | `BookingCreateTests.AC_1_gecerli_istek_confirmed_doner` |
| AC-2 | Aynı `Idempotency-Key` + aynı gövde → `200`, **aynı** `id`; Availability/ödeme ikinci kez çağrılmaz | `AC_2_ayni_anahtar_ayni_govde_tek_booking` |
| AC-3 | Aynı `Idempotency-Key` + farklı gövde → `409` `idempotency.conflict`; yeni booking yok | `AC_3_ayni_anahtar_farkli_govde_409` |
| AC-4 | 20 eşzamanlı istek, **aynı** anahtar → tek booking, hepsi aynı `id`; tek hold | `BookingConcurrencyTests.AC_4_20_paralel_ayni_anahtar_tek_booking` |
| AC-5 | Aynı aralık, farklı müşteri → `409` `availability.conflict`; ilk booking etkilenmez; ikinci booking **hiç oluşmaz** (tx1 satırı telafi ile silinir, DB'de satır kalmaz) | `AC_5_cakisan_aralik_409_ve_ilk_booking_etkilenmez` |
| AC-6 | Ödeme reddi → `409` `payment.declined`; booking `Cancelled` (`cancellationReason=payment_declined`); hold serbest → aralık yeniden müsait | `BookingCompensationTests.AC_6_odeme_reddi_hold_serbest` |
| AC-7 | Ödeme çağrısı hata/timeout → `503` `payment.unavailable`; booking `Cancelled` (`payment_unavailable`); hold serbest | `AC_7_odeme_hatasi_hold_serbest_503` |
| AC-8 | `POST /{id}/cancel` → `200`, `Cancelled`, hold serbest; ikinci çağrı `200` (aynı sonuç, yan etki yok) | `BookingCancelTests.AC_8_iptal_ve_ikinci_iptal_idempotent` |
| AC-9 | Başka müşterinin booking'i: `GET` ve `cancel` → `404` `booking.not_found` (varlık sızdırılmaz) | `BookingAccessTests.AC_9_baska_musteri_404` |
| AC-10 | Eksik/geçersiz başlık: `Idempotency-Key` yok/bozuk → `400`; `X-Customer-Id` yok/bozuk → `400`; `X-Market` yok → `400 market.required`, `XX` → `400 market.unknown` | `BookingValidationTests.AC_10_*` (teori) |
| AC-11 | Atomiklik: durum değişikliği + olay + outbox aynı transaction; outbox yazımı patlarsa üçü de yok (rollback) | `BookingOutboxTests.AC_11_outbox_rollback_durumu_da_geri_alir` |
| AC-12 | Durum makinesi: izinli `PendingPayment→Confirmed`, `PendingPayment→Cancelled`, `Confirmed→Cancelled`, `Cancelled→Cancelled` (yan etkisiz); **diğer tüm** geçişler `409 booking.invalid_transition` | `BookingStateTests.AC_12_gecisler` |
| AC-13 | Sınır değerler: 1 dk → 1 gün; 24 sa → 1 gün; 24 sa + 1 sn → 2 gün; 90 gün OK; 90 gün + 1 sn → `400`; `end<=start` → `400`; geçmiş `start` → `400` | `BookingValidationTests.AC_13_sinirlar` |
| AC-14 | Pazar sınırı: DE pazarında US ürünü → `404 item.not_found` (Catalog 404'ü aynen); fiyat başka pazardan alınmaz | `BookingCatalogTests.AC_14_baska_pazar_urunu_404` |
| AC-15 | Gerçek entegrasyon: gerçek Availability gRPC sunucusu (in-process kanal) + gerçek Catalog TestServer; fake yalnız ödeme portunda | `BookingIntegrationTests.AC_15_gercek_availability_ve_catalog` |
| AC-16 | Başlangıcı geçmiş rezervasyon iptali → `409 booking.cancel_window_closed`; durum `Confirmed` kalır, hold serbest **bırakılmaz** (ekipman kullanımda) | `BookingCancelTests.AC_16_baslamis_rezervasyon_iptal_edilemez` |

## Sınır değerleri (testte ayrıca)
| Alan | Değerler |
|---|---|
| süre | 0 dk, 1 dk, 23:59, 24 sa, 24 sa + 1 sn, 90 gün, 90 gün + 1 sn |
| `days` | 1, 2, 90 |
| `Idempotency-Key` | yok, `""`, uuid olmayan, geçerli uuid |
| `X-Customer-Id` | yok, `""`, uuid olmayan, geçerli uuid |
| eşzamanlılık | 20 istek (aynı anahtar), 2 istek (aynı aralık, farklı anahtar) |
| para | 0,01 (kuruş), 9.999.999,99 (tavan) |

## Definition of Done
- [x] AC-1…AC-9, AC-11…AC-13, AC-16 testli ve yeşil (A1, `2c36a87` + `74bf71e`, merge `23f53a6`)
- [x] AC-10, AC-14, AC-15 testli ve yeşil (A2, `5ce6033`…`4abd1e9`, merge `c0b4e46`)
- [x] `./scripts/test.sh` yeşil → **175/175** (61 + 57 + 57); mevcut testler zayıflatılmadı
- [x] Mutasyon kanıtı: unique index kaldırılınca AC-4 kırmızı (lead koşusu: `Failed: 1`)
- [x] Mutasyon kanıtı: transaction kaldırılınca AC-11 kırmızı (lead koşusu: `Failed: 1`)
- [x] `bookings`, `booking_events`, `outbox` şeması gerçek Postgres'te doğrulandı (schema testleri + compose DB)
- [x] `docs/contracts/events/booking-cancelled.v1.json` eklendi; `booking-confirmed` payload'u şemaya uyuyor
- [x] Compose: `booking` servisi + `booking` DB + `payments:mode=fake` yalnız Development'ta
- [x] Runbook'ta Booking smoke; INC-30 (h2c) kaydedildi
- [x] Ajan `docs/` ve `specs/` düzenlemedi

## Verification Evidence
- A1: Booking **33/33** (lead bağımsız koşusu); ana dal toplam **151/151** (Catalog 61 + Availability 57 + Booking 33).
- A2: Booking **57/57** (lead koşusu); çözüm toplamı **175/175**.
- Mutasyon (lead, scratch worktree): `ux_bookings_customer_idempotency_key` çıkarılınca AC-4 kırmızı; `CommitCancellationAsync` transaction'ı kaldırılınca AC-11 kırmızı. İkisi de geri alındı.
- **Compose smoke (desktop, gerçek konteynerler):** `health 200 → create 201 Confirmed → replay 200 aynı id → conflict 409 availability.conflict → cancel 200 Cancelled → get 200 Cancelled` → **SMOKE PASS**. DB: `bookings=1 cancelled`, `outbox=booking.confirmed+booking.cancelled` (published_at null), `booking_events=created+confirmed+cancelled`, `holds=1 cancelled`.
- Smoke ilk koşuda `503 availability.unavailable` verdi → gerçek hata: h2c uç noktası yok (INC-30, `8ee514b`).
- Gerçek DB şeması: `booking_events`, `outbox` (jsonb), `numeric(18,2)`, `char(3)`, check'ler — `BookingSchemaTests` canlı `information_schema`/`pg_indexes` ile doğruluyor.
- Gerçek DB şeması:
- Compose smoke:
- Trace (Booking → Availability):

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | 6 (AC-16, AC-1 iç alan, D-P3-6 replay, D-P3-5 silme, AC-12, D-P3-13) |
| Düzeltme turu | 2 (A1 iptal yolu; A2 smoke + h2c) |
| Bulgu gerçek/gürültü | 3 / 0 (release-confirm boşluğu, smoke tekrar koşusu, h2c) |
| Regresyon | 0 (mevcut 118 test değişmeden) |
| Kaçan hata | 1 (h2c — P2'de in-process kanalla yetinilmişti) |
