# Paket P3b-B — `PendingPayment` reaper

> Şablon: `docs/agent-brief.md`. Kararlar: `specs/plans/0006-plan.md` (D-P3b-4, D-P3b-6).
> **Bağımlılık: P3b-A merge edilmiş olmalı** (Program/arka plan kalıbı oradan geliyor).

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0006-outbox-publisher.md` AC-4, AC-5, AC-6, AC-7.
- **Yazma izni:** `src/Services/Booking/`, `tests/Booking.Tests/`, `deploy/compose/compose.yaml`.
- **Okuma:** spec 0006, plan 0006, `src/Services/Booking/Booking.Api/Booking/{BookingService,BookingSagaStore,BookingCompensator}.cs`, `BookingEvents.cs`, `CancellationReasons.cs`, P3b-A'nın `Outbox/` kodu (deseni taklit et).

## 2. Tasarım (bağlayıcı)
- `PendingBookingReaper` (iş mantığı, `RunOnceAsync(ct)`):
  1. `now = timeProvider.GetUtcNow()`; `cutoff = now - PendingTimeoutMinutes` (varsayılan 10).
  2. `status='PendingPayment' AND updated_at <= cutoff`, `ORDER BY created_at`, `LIMIT 50`, **AsNoTracking**.
  3. Her kayıt için: `CancelReservation(hold_id, booking_id, "pending_timeout")` (envanter); `NotFound` = hata değil.
  4. Tek transaction: `UPDATE bookings SET status='Cancelled', cancellation_reason='pending_timeout', updated_at=now WHERE id=@id AND status='PendingPayment'` → 0 satır ise **yan etki yok** (başka yol kazandı); 1 satır ise `booking.cancelled` event + outbox (`reason=pending_timeout`).
- `PendingBookingReaperService` (BackgroundService): `PeriodicTimer` ile `RunOnceAsync`; hata host'u düşürmez (logla, sonraki tur).
- `CommitCancellationAsync` **genelleştirilecek**: `reason` parametresi + izinli kaynak durumları (`PendingPayment|Confirmed` müşteri iptali, yalnız `PendingPayment` reaper). Müşteri iptali davranışı **değişmeyecek** (AC-8/AC-16 testleri aynen geçmeli).
- `Reaper:Enabled` (varsayılan `true`), `Reaper:IntervalSeconds=60`, `Reaper:PendingTimeoutMinutes=10`, `Reaper:BatchSize=50`; test host'ları `Enabled=false` verip `RunOnceAsync` çağırır.
- Zaman `TimeProvider`/`FakeTimeProvider`; `DateTime.UtcNow` yok.

## 3. Testler (`PendingBookingReaperTests`)
- AC-4: 11 dk önce `PendingPayment` kalmış kayıt → `Cancelled` (`pending_timeout`), `CancelReservation` çağrıldı, outbox'ta `booking.cancelled` + `reason=pending_timeout`; aynı aralık Availability fake'inde yeniden müsait.
- AC-5: 9 dk 59 sn'lik kayıt dokunulmaz; tam 10 dk sınır dokunulmaz (eşik `<=`); `Confirmed` dokunulmaz; 10 dk + 1 sn iptal edilir.
- AC-6: bayat kayıt yüklenip **müşteri iptali önce** commit ederse reaper'ın guard'ı 0 satır döner → ek outbox/event yok, durum `customer_cancelled` kalır.
- AC-7: `CancelReservation` `NotFound` dönerse kayıt yine `Cancelled`; telafi hatası (`compensation_failed`) yazılmaz.
- AC-4 sınır: 0 kayıt → tur yan etkisiz; 5 kayıt → hepsi.

## 4. Kapılar
```bash
dotnet build src/Services/Booking/Booking.Api/Booking.Api.csproj
dotnet test tests/Booking.Tests/Booking.Tests.csproj -v q --nologo
```
Mevcut Booking testleri (P3b-A dahil) kırılmamalı. Mutasyon: guard (`status='PendingPayment'`) kaldırılınca AC-5/AC-6 kırmızı — rapora yaz.

## 5. Durma koşulları (Kural 0)
`updated_at` semantiği belirsizse, mevcut `CommitCancellationAsync` genelleştirmesi müşteri iptalini bozacak gibiyse, kapsam dışı dosya → **dur ve sor** (en fazla 3 soru).

## 6. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Mutasyon:
Compose:
Açık sorular/riskler:
```
