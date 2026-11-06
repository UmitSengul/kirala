# Paket P18 — Booking'de dayanıklı iade kuyruğu (`refund_requests` + reaper)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0024-durable-refund-queue.md` (AC-1…AC-6).
> Plan: `specs/plans/0024-plan.md` (D-P18-1…6). **P17 merge edilmiş olmalı** (main `p17`, docs `63be837`).
> Migration onaylandı (kullanıcı, 2026-11-06). Payment servisi **değişmez**.

## 1. Rol ve kapsam
- **Görev:** İptal transaction'ında kalıcı iade niyeti (`refund_requests`) yaz; senkron iadeyi koru;
  kalanları toplayan `RefundReaper` + servis döngüsünü ekle; testleri yaz.
- **Yazma izni (yalnız bunlar):**
  - `src/Services/Booking/Booking.Api/**` (entity, DbContext, migration, store/servis, reaper, DI/options,
    program kaydı)
  - `tests/Booking.Tests/**` (yeni testler; mevcutlar korunur)
- **Yazma YASAK:** `src/Services/Payment/**`, `frontend/`, `scripts/`, `deploy/`, `infra/`, `docs/`, `specs/`.
- **Okuma:** `AGENTS.md`, spec/plan 0024, `BookingService.cs`, `BookingSagaStore.cs`, `BookingDbContext.cs`,
  `PendingBookingReaper*.cs`, `ReaperOptions.cs`, `tests/Booking.Tests/**`, P17 refund semantiği
  (`docs/contracts/openapi/payment.yaml`).

## 2. Deliverable

### 2.1 Veri (migration)
`refund_requests`: `id` uuid PK, `booking_id` uuid **unique**, `payment_reference` text, `amount` numeric(18,2),
`currency` text, `status` text (`pending|done|failed`), `attempts` int default 0, `idempotency_key` uuid,
`last_error` text null, `created_at`/`updated_at` timestamptz, `next_attempt_at` timestamptz.
İndeks: `(status, next_attempt_at)`.

### 2.2 İptal akışı
- `CancelAsync`: `Confirmed` + `payment_reference` ise `CommitCancellationAsync` **aynı transaction'ında**
  kuyruk satırı (`pending`, `amount = booking total`, `currency = booking currency`, taze `idempotency_key`).
  `PendingPayment` iptalinde satır **yok**.
- Commit sonrası senkron iade (mevcut yol) `idempotency_key` ile çağrılır; 200 → `done`; hata → satır
  `pending` kalır (`attempts=0`, `next_attempt_at=now`, `last_error` kısa kod).
- Booking yanıtı değişmez (200 + `Cancelled`); iade hatasında mevcut `compensation_failed` davranışı korunur.

### 2.3 Reaper
- `RefundReaper.RunOnceAsync(ct)` → işlenen satır sayısı; `RefundReaperService` PeriodicTimer döngüsü
  (`PendingBookingReaperService` deseni; arka plan hatası host'u düşürmez).
- Seçim: `status='pending' AND next_attempt_at <= now` (`TimeProvider`), `BatchSize`; satırı koşullu
  `UPDATE ... WHERE id=@id AND status='pending'` ile sahiplen, sonra Payment çağrısı.
- Payment `POST /payments/{id}/refund` **tutar göndermeden** + `Idempotency-Key: <satırdaki anahtar>`.
  - 200 → `done`; 409 `payment.invalid_transition` → `done` (D-P18-6);
  - diğer → `attempts++`, `last_error`, `next_attempt_at = now + min(2^attempts × base, cap)`;
    `attempts >= MaxAttempts` → `failed` + `LogWarning("refund.queue_exhausted ...")`.
- Options (`RefundReaperOptions`): `Enabled` (dev varsayılan **true**), `IntervalSeconds` (60),
  `BatchSize` (20), `MaxAttempts` (10), `BaseDelaySeconds` (30), `MaxDelaySeconds` (3600). Compose/env ile
  ezilebilir (`Refunds__Reaper__*`), mevcut reaper ayar adlandırmasına uy.

### 2.4 Testler (`tests/Booking.Tests`)
- AC-1: iptal → satır `pending` + iptal aynı transaction (iade çağrısı stub'lanmış/başarısız senaryo);
  `PendingPayment` iptalinde satır yok.
- AC-2: `pending` satır → `RunOnceAsync` → tek iade, `done`.
- AC-3: iki `RunOnceAsync` → tek iade (Payment'ta tek refund; ikinci tur satırı işlemez).
- AC-4: 503 → `attempts` artar, backoff; sonra başarı → `done`; `MaxAttempts` aşımı → `failed` + log.
- AC-5: mutlu yol (iade 200) → yanıt aynı, satır `done`, ekstra gecikme yok.
- Reaper ayarları için test seam'i (TimeProvider + in-memory fake Payment client) kullan.

### 2.5 Kapılar
```bash
dotnet build Kirala.slnx
DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=/home/umit/Belgeler/deepseek-harness/default-workspace/.nuget-packages \
KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me' \
  dotnet test tests/Booking.Tests/Booking.Tests.csproj      # kendi süitin (canlı smoke paralel koşma — INC-51)
```
Tam süit + canlı doğrulama lead'de (`booking-smoke`, canlı iptal→iade, reaper log'u, `refund_requests` sorgusu).

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | test: iptal transaction'ında satır; `PendingPayment` satır yok |
| AC-2 | test: `RunOnceAsync` → Payment tek çağrı, `done` |
| AC-3 | test: iki tur → tek iade |
| AC-4 | test: 503 → attempts/backoff; MaxAttempts → `failed` + log |
| AC-5 | `booking-smoke` + mutlu yol testi |
| AC-6 | tam süit sayısı + canlı sorgu/log (lead) |

## 4. Notlar
- Migration adı anlamlı (`AddRefundRequests`); geri alma notu rapora.
- Payment istemcisi Booking'de mevcut (`Clients/`); reaper aynı istemciyi kullanmalı, yeni bağlantı açmamalı.
- Kanıt raporunda diff özeti, test çıktıları, AC↔test tablosu, canlı doğrulanmayan maddeler.
- Commit atma; lead commit'leyecek. Şüphedeysen dur ve sor (Kural 0).
