# 0024 — Booking'de dayanıklı iade kuyruğu — P18

> Durum: **KAPANDI (2026-11-06 23:20)** — merge `626f3c8`, tag `p18`. Plan: `specs/plans/0024-plan.md` (D-P18-*).
> Borç: #26. Önceki: `0005-booking.md`, P3b reaper deseni (`PendingBookingReaper`). P17: kısmi iade
> (kalan bakiye) — bu iş o semantiğe dayanır.

## Intent
İptalde para iadesi **senkron** deneniyor: booking `Cancelled` olarak commit edildikten sonra Payment'a
iade çağrısı yapılıyor. Süreç tam o arada çökerse (veya pod ölürse) **iade hiç denenmemiş** olur ve
`compensation_failed` bile yazılmaz — para müşteride kalır, kimse görmez. P18 iade niyetini **iptal
transaction'ının içinde** kalıcı bir kuyruğa yazar; iade başarısız/çökük kalırsa bir **reaper** aynı
idempotency anahtarıyla tekrar dener. Böylece "iptal edildi ama iade unutuldu" durumu imkânsızlaşır.

## Requirements (davranış)
1. **Kuyruk tablosu** (`booking` DB, migration): `refund_requests`
   - `id` (uuid, PK), `booking_id` (**unique**), `payment_reference` (string), `amount` (decimal),
     `currency` (string), `status` (`pending|done|failed`), `attempts` (int),
     `idempotency_key` (uuid, **deterministik**, iptal başına bir kez), `last_error` (string?), 
     `created_at`, `updated_at`, `next_attempt_at`.
2. **İptal akışı:** `Confirmed` + `payment_reference` olan booking iptalinde, `Cancelled` commit'iyle
   **aynı transaction'da** `refund_requests` satırı `pending` yazılır (iade niyeti kalıcı).
   Commit'ten sonra senkron iade denenir: başarı → `done` + booking `Cancelled` (mevcut davranış);
   hata/çökme → satır `pending` kalır, `attempts=0`, `next_attempt_at = now`.
3. **Reaper:** `RefundReaper` (BackgroundService + `RunOnceAsync` test edilebilir; mevcut
   `PendingBookingReaper` deseni): `pending` ve `next_attempt_at <= now` satırları sırayla işler,
   Payment `POST /payments/{id}/refund` (tutar **gönderilmez** → kalan bakiye) çağırır:
   - 200 → `done`, `updated_at` güncellenir.
   - 409 `payment.invalid_transition` (ödeme zaten iade edilmiş) → `done` (idempotent kapanış).
   - Diğer hata → `attempts++`, `last_error` (kısa kod), `next_attempt_at = now + backoff`
     (`min(2^attempts × base, cap)`); `attempts >= MaxAttempts` → `failed` + **log** (`refund.queue_exhausted`).
   - Aynı satır iki kez işlenemez (`WHERE status='pending' AND next_attempt_at<=now` koşullu güncelleme
     veya satır kilidi); Payment'ta **idempotency_key** aynı olduğu için çift iade olmaz.
4. **Idempotency anahtarı:** iptal başına deterministik/tek üretim (satırla birlikte yazılır); reaper her
   denemede **aynı** anahtarı kullanır. Aynı booking için ikinci satır oluşmaz (unique).
5. **Gözlemlenebilirlik:** `refund_enqueued`, `refund_completed`, `refund_retry`, `refund.queue_exhausted`
   log satırları (sır yok); `pending`/`failed` sayısı için basit metrik/log (OTel borç #30 kapsamı dışı).
6. **Kapsam dışı:** Payment API değişikliği (P17 yeterli), iade iptali/geri alma, kısmi iade politikası UI'ı,
   `PendingPaymentReaper` davranışı.

## Constraints
- **Migration** gerekir (onaylandı, kullanıcı 2026-11-06); Booking DB'sinde yeni tablo.
- Para `decimal` + `currency`; zaman yalnız `TimeProvider`.
- Mevcut iptal API sözleşmesi değişmez (200/409/404 aynı); BFF/frontend değişmez.
- Testler: mevcut Booking testleri zayıflatılmaz; yeni AC'ler için test (gerçek Postgres).
- `docs/`+`specs/` ajan yazmaz; `src/Services/Payment` değişmez.

## Context (ölçülen)
- `BookingService.CancelAsync`: `CommitCancellationAsync` (Cancelled) → senkron iade → hata olursa
  `CompensationFailure` listesi; çökme penceresi commit ile iade çağrısı arasında.
- `PendingBookingReaper`/`PendingBookingReaperService`: desen (options, PeriodicTimer, `RunOnceAsync`).
- Booking `BookingSagaStore`/`BookingDbContext`: iptal commit'i tek transaction.
- Payment refund ucu: tutar boş = kalan bakiye; `Idempotency-Key` zorunlu (P17).

## Acceptance Criteria
- **AC-1 (kalıcı niyet):** Onaylı booking iptalinde `refund_requests` satırı **iptal ile aynı transaction'da**
  yazılır (`status=pending`, `idempotency_key` dolu). İade çağrısı hiç yapılmadan süreç bitse bile satır kalır.
- **AC-2 (reaper tamamlar):** `payment_reference` geçerli, iade çağrısı yapılmamış bir `pending` satır →
  `RunOnceAsync` → Payment'a **tek** iade, satır `done`, booking `Cancelled`.
- **AC-3 (idempotency):** aynı satır iki kez işlense/`RunOnceAsync` iki kez koşsa bile **tek** iade
  (Payment idempotency anahtarı aynı; `done` satır tekrar işlenmez).
- **AC-4 (deneme/başarısızlık):** Payment 503 dönerken `attempts` artar, `next_attempt_at` ileri gider;
  Payment düzelince reaper tamamlar. `MaxAttempts` aşılırsa `failed` + `refund.queue_exhausted` log'u;
  satır `failed` tekrar denenmez.
- **AC-5 (mutlu yol korunur):** İade başarılıysa yanıt aynı (200, `Cancelled`); Booking testleri ve
  `booking-smoke` PASS; ekstra gecikme yok (kuyruk yazımı tek insert).
- **AC-6 (regresyon):** `dotnet test Kirala.slnx` → **309 + yeni testler**; `payment-smoke` PASS;
  canlı: iptal → iade, reaper log'u; `P4`/`P14` sayfaları etkilenmez.

### Sınır değerleri (kanıtta ayrıca)
- `PendingPayment` booking iptali (ödeme yok) → kuyruk satırı **oluşmaz** (iade yok).
- Aynı booking iki kez iptal → tek satır (unique), tek iade.
- `MaxAttempts = 1` ile 503 → hemen `failed`; `MaxAttempts = 3` ile 2 hata + 1 başarı → `done`.
- Reaper iki instance paralel koşarsa → tek iade (koşullu güncelleme + Payment idempotency).

## Verification Evidence (2026-11-06 22:20–23:20)
- **Testler:** `Booking.Tests` **121/121** (107 → 121; +14, `RefundQueueTests`). Tam süit **323/323**
  (Booking 121, Payment 52, Availability 66, Catalog 64, Search 16, Messaging 4); build 0 warning.
- **Migration:** `20261106212203_AddRefundRequests` canlı `booking` DB'sine `MigrateOnStartup` ile uygulandı;
  `refund_requests` tablosu, `booking_id` unique ve `(status,next_attempt_at)` indeksi mevcut.
- **Canlı mutlu yol:** `booking-smoke` PASS (create → cancel → iade); `refund_requests` satırı **done**,
  amount 45.00 EUR.
- **Canlı arıza yolu (AC-1/AC-2/AC-4):** Payment konteyneri durduruldu → rezervasyon iptali **502
  `payment.refund_failed`**, booking `cancelled`, kuyruk satırı **pending** (`last_error=unavailable`);
  Payment başlatıldı → ≤60 sn içinde reaper turf: satır **done**, log
  `refund.completed booking=… refund=… attempts=0 via=refund` + `refund.reaper.round count=1`;
  Payment tarafında `refunded`, `refunded_amount=45.00`. Booking başına **tek** refund satırı ve **tek**
  iade (`refunds` count=1) — çift iade yok.
- **AC-5:** booking yanıtı/iş kuralı değişmedi; `booking-smoke` + canlı create/cancel aynı.

### DoD
- [x] Kuyruk satırı iptal transaction'ında yazılıyor; PendingPayment'de yok (AC-1)
- [x] Reaper pending'i tamamlıyor, 409 invalid_transition → done (AC-2)
- [x] İdempotency: tek anahtar, iki tur → tek iade (AC-3)
- [x] Backoff + MaxAttempts → failed + log (AC-4, test)
- [x] Mutlu yol/yanıt değişmedi; regresyon 323/323 + smoke (AC-5, AC-6)

### Sapmalar / bilinçli sınırlar
- Idempotency anahtarı **deterministik** (`PaymentIdempotency.Refund(bookingId)`); paketteki "taze UUID"
  ifadesi yanlıştı — mevcut `BookingPaymentTests.AC_15` ve spec §1/§4 ile uyumlu olan budur.
- `PaymentHttpClient` 409 ayrımı için `RefundOutcome.AlreadyRefunded` eklendi (yalnız
  `payment.invalid_transition` done sayılır; `refund.exceeds_amount`/`idempotency.conflict` hata kalır).
- Canlı testte "süreç tam iade öncesi öldü" varyantı **konteyner durdurma** ile taklit edildi (aynı
  kod yolu: iade başarısız → pending); gerçek kill varyantı AC-1 birim testinde.
- Testler paylaşımlı Postgres'te `refund_requests`'i başta temizliyor (determinizm; üretim kodu değil).
- `failed` satırlar için otomatik retry/ops ucu yok — elle müdahale; ileri iş.
