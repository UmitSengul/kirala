# Paket P3-D — Availability `CancelReservation` (bağımsız)

> Şablon: `docs/agent-brief.md`. Karar: plan D-P3-13. Spec: `specs/0001-hold-availability.md` rev 4 (AC-11).
> Neden: `ConfirmHold` sonrası kilit terminal; `ReleaseHold` onaylı kaydı bırakmıyor (D-P2-8). Booking iptali envanteri ancak bu çağrıyla açabilir.

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0001-hold-availability.md` AC-11.
- **Yazma izni:** `src/Services/Availability/`, `tests/Availability.Tests/`.
- **Okuma:** `docs/contracts/availability.proto` (lead güncelledi — **düzenleme**), spec 0001 rev 4, plan 0005 (D-P3-13), `Availability/HoldService.cs`, `Availability/HoldStatus.cs`, `Grpc/AvailabilityGrpcService.cs`, `tests/Availability.Tests/GrpcSurfaceTests.cs`.

## 2. Tasarım (bağlayıcı)
- **Proto (hazır, değiştirme):**
```proto
rpc CancelReservation (CancelReservationRequest) returns (CancelReservationResponse);
message CancelReservationRequest { string hold_id = 1; string booking_id = 2; string reason = 3; }
message CancelReservationResponse { bool cancelled = 1; }
```
- **Durum:** `HoldStatus`'a `Cancelled` ekle. `status` kolonu `text`; **migration gerekmiyor** (kontrol et: check constraint yoksa dokunma).
- **`CancelReservationAsync(holdId, bookingId, reason)`:**
  | Girdi durumu | Sonuç |
  |---|---|
  | `hold_id` geçersiz GUID / kayıt yok | `hold_not_found` |
  | `confirmed` + `BookingId == bookingId` | `cancelled` yap → `true` |
  | `confirmed` + `BookingId != bookingId` | `hold_not_found` (varlık sızdırma; aralık kapalı kalır) |
  | `held` | `cancelled` yap → `true` (confirm edilmemiş kilit) |
  | zaten `cancelled` | `true` (idempotent) |
  | `released` / `expired` | `false` (yan etki yok) |
- **`EXCLUDE` kısıtına dokunma**: yalnız `held|confirmed` satırları engeller; `cancelled` aralığı açar. Bunu testle kanıtla.
- `reason` DB'ye yazılmaz (kolon yok); `ILogger` ile loglanır — gerekçe: audit için Booking tarafı `booking_events` tutuyor.
- gRPC: metot + hata eşlemesi (`hold_not_found → NOT_FOUND`), mevcut `DeadlineInterceptor` aynen. `GetCalendar` `Unimplemented` **kalır**.
- `ReleaseHold` davranışı **değişmez** (D-P2-8 korunur); AC-6 testi kırılmamalı.

## 3. Testler (`CancellationTests.cs`)
- `AC_11_onayli_rezervasyon_iptal_edilince_aralik_acilir`: confirm sonrası `CheckAvailability` false; `CancelReservation` → `cancelled=true`; tekrar `CheckAvailability` → true; aynı aralıkta yeni hold açılabilir.
- `AC_11_baska_booking_id_ile_iptal_reddedilir`: `NOT_FOUND`, kayıt `confirmed` kalır, aralık kapalı.
- `AC_11_ikinci_iptal_idempotent`: ikinci çağrı `true`, yan etki yok.
- `AC_11_confirm_edilmemis_hold_iptal_edilebilir`: `held` kayıt → `true`, aralık açılır.
- `AC_11_bilinmeyen_hold_not_found`: bozuk GUID, boş string, olmayan GUID.
- `GrpcSurfaceTests`'e 1 vaka: gerçek `GrpcChannel` üzerinden `CancelReservation` → `cancelled=true`; `booking_id` uyuşmazlığı → `NOT_FOUND` gRPC durumu.

## 4. Kapılar
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=/home/umit/Belgeler/deepseek-harness/default-workspace/kirala/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
dotnet build src/Services/Availability/Availability.Api/Availability.Api.csproj
dotnet test tests/Availability.Tests/Availability.Tests.csproj -v q --nologo
```
Mevcut 46 test kırılmadan geçmeli (yeni testlerle birlikte ≥52).

## 5. Durma koşulları (Kural 0)
Proto alanı/davranış belirsizliği, migration ihtiyacı, kapsam dışı dosya → **dur ve sor** (en fazla 3 soru).

## 6. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Açık sorular/riskler:
```
