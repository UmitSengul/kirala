# 0001 — Müsaitlik ve hold

> Durum: rev 2 — P2'de uygulanıyor (plan: `specs/plans/0001-plan.md`, D-P2-1…D-P2-8).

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
- Hold TTL için Redis; Redis kaybolursa Postgres'ten kurtarılabilir.
- Zaman `TimeProvider`; gün sınırı ekipmanın saat diliminde.
- gRPC iç API; deadline zorunlu.
- KAPSAM DIŞI: ödeme, fiyat, rezervasyon yaşam döngüsü, UI.

## Context
- ADR-0001 (servis sınırları), ADR-0004 (veri sahipliği), ADR-0005 (pazar/dil).
- `docs/contracts/availability.proto`.

## Acceptance Criteria
| ID | Kriter | Test |
|---|---|---|
| AC-1 | Boş aralık sorgusu `available=true` döner | |
| AC-2 | Rezerve aralıkla çakışan sorgu `available=false` + `conflict_reason=booked` | |
| AC-3 | Müsait aralıkta hold oluşur; `expires_at` = now + TTL | |
| AC-4 | 50 eşzamanlı hold isteğinden yalnız biri başarılı; diğerleri `ALREADY_EXISTS` | |
| AC-5 | TTL dolunca envanter serbest kalır (FakeTimeProvider ile) | |
| AC-6 | `ReleaseHold` iki kez çağrılınca ikinci kez yan etki yok | |
| AC-7 | `ConfirmHold` sonrası aynı aralık başka hold'a kapalı | |
| AC-8 | `end <= start` → `INVALID_ARGUMENT`; geçersiz `item_id` → `NOT_FOUND` | |
| AC-9 | DST geçiş gününde (Europe/Berlin) gün sınırı doğru hesaplanır | |
| AC-10 | gRPC çağrısı deadline olmadan reddedilir; iş hatası `google.rpc.Status` koduyla döner (`already_exists`, `invalid_argument`, `not_found`) | |

## Definition of Done
- [ ] AC-1…AC-10 testli ve yeşil
- [ ] Çakışma testi DB kısıtını da kanıtlıyor (kısıt kaldırılınca kırmızı)
- [ ] Sınır değerler: 0 dk, 1 dk, 90 gün, TTL+1 sn (D-P2-4)
- [ ] Trace: Booking → Availability tek trace
- [ ] Docs/ADR güncel

## Verification Evidence
- ...

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | |
| Düzeltme turu | |
| Bulgu gerçek/gürültü | |
| Regresyon | |
| Kaçan hata | |
