# ADR-0003 — Ödeme saga'sı: orkestrasyon

**Durum:** Kabul · **Tarih:** 2026-11-04

## Bağlam
Kiralama: hold → ödeme yetkilendirme → onay → capture. Adımlar farklı servislerde; biri başarısız olursa telafi gerekir.

## Karar
**Booking orkestre eder.** Adımlar: `CreateHold` → `Authorize` → `ConfirmHold` → `Capture`. Her adım idempotency anahtarı taşır; hata halinde ters sıra ile telafi (`ReleaseHold`, `Void`).

- Zaman aşımı "belirsiz" sayılır; sağlayıcıdan uzlaşım (reconciliation) yapılır.
- Saga durumu `bookings` + `booking_events` tablolarında; adım sonuçları kalıcı.
- Tüketici tarafında (Search, Notification) koreografi; iş akışı orkestrasyon.

## Sonuçlar
+ Tek yerde görünür akış, test edilebilir telafi.
+ Hata durumunda kullanıcıya "işleniyor" denebilir.
− Booking, Payment'ın iç adımlarını bilir (sözleşme düzeyinde).
− Orkestratör tek hata noktası olabilir; idempotent ve yeniden başlatılabilir olmalı.

## Alternatifler
- Koreografi: döngüsel bağımlılık ve görünmez akış riski.
- 2PC: dış sağlayıcı desteklemez; pratik değil.
