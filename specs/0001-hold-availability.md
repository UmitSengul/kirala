# 0001 — Müsaitlik ve hold

> Durum: rev 4 — `CancelReservation` eklendi (P3-D). Uygulandı (A1/B/A2); açık uç: `GetCalendar` (tz kaynağı), Redis (P2c) (plan: `specs/plans/0001-plan.md`, D-P2-1…D-P2-8; P3 kararları `specs/plans/0005-plan.md` D-P3-13).

## Intent
Müşteri seçtiği tarih aralığında ekipmanın gerçekten müsait olup olmadığını anında görsün; ödeme adımına geçerken ekipman kısa süreliğine onun için kilitlensin. Aynı aralık iki kişiye satılmasın. Başarı: yoğun saatte 50 eşzamanlı istekte tek kazanan; süresi dolan kilit envanteri kendi serbest bırakır.

## Requirements (davranış)
- Müsaitlik sorgusu, verilen aralık için tek bir cevap döner: müsait / değil + neden.
- Müsait ekipman için süreli hold oluşturulur (varsayılan 8 dk).
- Hold, onaylandığında rezervasyona dönüşür; vazgeçilirse veya süresi dolarsa serbest kalır.
- Aynı aralık için eşzamanlı iki hold isteğinden yalnız biri başarılı olur.
- Serbest bırakma ve süre dolması idempotenttir.

## Constraints
- Envanter kararı yalnız Availability servisinde; Booking kuralı kopyalamaz.
- Çakışma DB kısıtıyla da korunur (`EXCLUDE USING gist`), yalnız uygulama kontrolüne güvenilmez.
- Hold süresi Postgres'te (`expires_at`) + expire-on-read; Redis yalnız hızlandırıcı (P2c, ADR-0006 — rev 3).
- Zaman `TimeProvider`; gün sınırı ekipmanın saat diliminde (kaynak: Catalog `time_zone`, henüz yok).
- gRPC iç API; deadline zorunlu.
- KAPSAM DIŞI: ödeme, fiyat, rezervasyon yaşam döngüsü, UI.

## Context
- ADR-0001 (servis sınırları), ADR-0004 (veri sahipliği), ADR-0005 (pazar/dil), ADR-0006 (hold TTL).
- `docs/contracts/availability.proto`.

## Acceptance Criteria
| ID | Kriter | Test |
|---|---|---|
| AC-1 | Boş aralık sorgusu `available=true` döner | `AvailabilityCoreTests.AC_1_bos_aralik_musait_doner` |
| AC-2 | Rezerve aralıkla çakışan sorgu `available=false` + `conflict_reason=booked` | `AC_2_rezerve_aralikla_cakisan_sorgu_booked_doner`, `AC_2_held_aralikla_cakisan_sorgu_held_doner`, `AC_2_yan_yana_araliklar_cakismaz` |
| AC-3 | Müsait aralıkta hold oluşur; `expires_at` = now + TTL | `HoldLifecycleTests.AC_3_hold_olusturur_ve_expires_at_now_arti_varsayilan_ttl`, `AC_3_ozel_ttl_ile_hold_olusturur` |
| AC-4 | 50 eşzamanlı hold isteğinden yalnız biri başarılı; diğerleri `ALREADY_EXISTS` | `HoldConcurrencyTests.AC_4_50_paralel_istek_tek_kazanan` |
| AC-5 | TTL dolunca envanter serbest kalır (FakeTimeProvider ile) | `AC_5_ttl_dolunca_envanter_serbest_kalir` |
| AC-6 | `ReleaseHold` iki kez çağrılınca ikinci kez yan etki yok | `AC_6_release_iki_kez_cagrilinca_ikinci_kez_yan_etki_yok` |
| AC-7 | `ConfirmHold` sonrası aynı aralık başka hold'a kapalı | `AC_7_confirm_sonrasi_aralik_baska_holde_kapali` |
| AC-8 | `end <= start` → `INVALID_ARGUMENT`; geçersiz `item_id` → `NOT_FOUND` | `ValidationTests.AC_8_*` (period, ttl, idempotency, item_id) |
| AC-9 | DST geçiş gününde (Europe/Berlin) gün sınırı doğru hesaplanır | `ItemCalendarTests.AC_9_dst_baslangici_23_saat`, `AC_9_dst_sonu_25_saat` |
| AC-10 | gRPC çağrısı deadline olmadan reddedilir; iş hatası `google.rpc.Status` koduyla döner (`already_exists`, `invalid_argument`, `not_found`) | `GrpcSurfaceTests.AC_10_*` (6 vaka, gerçek `GrpcChannel`) |
| AC-11 | `CancelReservation` onaylı rezervasyonu iptal eder, aralık yeniden müsait olur; `booking_id` uyuşmazsa `NOT_FOUND` (aralık kapalı kalır); ikinci çağrı idempotent; `held` kayıt da iptal edilebilir | `CancellationTests.AC_11_*` |

## Definition of Done
- [x] AC-1…AC-10 testli ve yeşil
- [x] AC-11 testli ve yeşil (P3-D, `ef623bb`, merge `58ebaa4`)
- [x] Çakışma testi DB kısıtını da kanıtlıyor (kısıt kaldırılınca kırmızı — 50/50 kazandı)
- [x] Sınır değerler: 0 dk, 1 dk, 90 gün, TTL+1 sn (D-P2-4)
- [x] ADR-0006 (hold TTL Postgres'te, Redis ertelendi) yazıldı
- [ ] **GetCalendar (takvim)** — Catalog `time_zone` alanı gelince `ItemCalendar` ile bağlanacak; şimdi `Unimplemented` (D-P2-3)
- [ ] Trace: Booking → Availability tek trace (P3)

## Verification Evidence
- P2: `./scripts/test.sh` → **92/92** (Catalog 46 + Availability 46).
- P3-D: Availability **57/57** (46 → 57, +11); bağımsız lead koşusu 57/57.
- Mutasyon: `ex_holds_period` kısıtı migration'dan çıkarılınca `AC_4…` kırmızı (beklenen 1 kazanan, gerçek 50) — test boş değil.
- Gerçek DB (`availability`): `\d holds` → generated `period`, `ex_holds_period`, kısmi `ux_holds_idempotency_key`, `ck_holds_period`.
- Host `:5081/health` → 200 (gerçek DB, Development).
- gRPC yüzeyi: 4 RPC gerçek kanal üzerinden doğrulandı; `GetCalendar` bilinçli olarak `Unimplemented` (D-P2-3 — tz kaynağı yok).

## Uygulama notları (plan D-P2-*'a göre)
- `item_id` varlığı P2'de kontrol edilmiyor; `NOT_FOUND` yalnız biçimsel geçersizlik (D-P2-5).
- `Release`, süresi dolmuş hold'da `released=false` döner (yan etki yok); `Confirm` `hold_not_found`.
- İdempotency yalnız **aktif** hold'u replay eder; `expired`/`released` kayıt yeni hold üretir (kısmi unique index).
- `end_at < start_at` generated `tstzrange` yüzünden SQLSTATE **22000** ile, `end_at == start_at` ise **23514** ile reddedilir; ikisi de DB'de.
- `GetCalendar` sözleşmede var ama P2'de `Unimplemented`; UTC varsayımı yapılmadı (yanlış gün sınırı sessiz hata olurdu).
- **rev 4 (P3-D):** `ConfirmHold` sonrası kilit "terminal" olduğu için `ReleaseHold` onu bırakmıyor (D-P2-8 korunur). Rezervasyon iptali ayrı çağrıdır: `CancelReservation(hold_id, booking_id)` → `confirmed|held` kaydı `cancelled` yapar. **Sınır durumu:** TTL'i dolmuş ama henüz işaretlenmemiş `held` satırı önce `expired` olur ve çağrı `cancelled=false` döner (expire-on-read ile tutarlı; kayıt zaten envanteri tutmuyor). `EXCLUDE` kısıtı yalnız `held|confirmed` satırları gördüğü için aralık açılır. `reason` yalnız log/audit içindir.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | 2 (AC-10 eklendi, DoD sınırları netleşti) |
| Düzeltme turu | 1 (insan incelemesi → 2 bulgu, tek turda kapandı) |
| Bulgu gerçek/gürültü | 2 / 0 |
| Regresyon | 0 (Catalog 46/46 korundu) |
| Kaçan hata | 2 (idempotency terminal hold; DB period check) — ikisi de ajanın kendi risk listesindeydi |
