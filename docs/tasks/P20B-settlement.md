# P20-B — Settlement: komisyon ve satıcı defteri

> Spec: `specs/0026-settlement-ledger.md` (rev 1) · Plan: `specs/plans/0026-plan.md` (D-P26-*)
> Rol: **Developer** · Dal: `p20b-settlement` · Yazma izni: `src/`, `tests/`, `scripts/`,
> `deploy/compose/compose.yaml`, `infra/postgres/init-single.sql`, `Kirala.slnx`.

## 1. Bağlam
P20-A ile satıcı ürünlerini yönetebiliyor; komisyon/hakediş hiçbir yerde yok. Bu paket **yeni bir
Settlement servisi** kurar: `booking.confirmed` → satış defteri (%15 pazar bazlı komisyon,
satıcı neti), `payment.refunded` → ters kayıt (komisyon iadesi). Defter append-only, idempotent
(inbox + unique `source_event_id`), para birimi başına bakiye. Yalnız **admin** sorgu uçları
(satıcıya açık yüzey + payout P20-C). Lead tarafından yazılan dosyalara dokunma:
`specs/0026-*`, `specs/plans/0026-plan.md`, `docs/tasks/P20B-settlement.md`.

## 2. Yapılacak
1. **İskelet:** `src/Services/Settlement/Settlement.Api/` (minimal API, `Program.cs`, `appsettings.json`,
   `Dockerfile`, csproj) + `tests/Settlement.Tests/` — `Kirala.slnx`'e ekle. **Dockerfile restore
   katmanına `Kirala.Messaging.csproj` + `Kirala.Auth.csproj` + `Settlement.Api.csproj` kopyala**
   (INC-59: eksik csproj → `NETSDK1004`). Port 5087 (host).
2. **Yapılandırma (AC-2):** `SettlementOptions` — `CommissionRates` (sözlük, pazar→oran; varsayılan
   0.15 her pazar için), `MaxAttempts` vb. Doğrulama: `0 ≤ oran < 1` değilse startup hatası
   (`AuthSetup.ValidateConfiguration` deseni). Oran okuma/snapshot yardımcıları test edilebilir olsun.
3. **Şema (AC-1/AC-3/AC-6):** migration ile
   - `bookings(booking_id PK, vendor_id, market_id, item_id, currency, gross, commission_rate,
     confirmed_at, created_at)`
   - `ledger_entries(id PK, booking_id, vendor_id, market_id, kind, gross, commission, vendor_amount,
     currency, commission_rate, occurred_at, source_event_id UNIQUE, created_at)` + indeksler
     `(vendor_id, currency)` ve `(booking_id)`
   - `processed_events(event_id PK, type, received_at)`
   İşaret kuralı: satış +, iade − (D-P26-3).
4. **Tüketici (AC-1/AC-3/AC-7/AC-9):** paylaşılan `RabbitMqConsumerHost` + yeni
   `SettlementEventDispatcher : IConsumerHandler` (zarf `type`); `BookingConfirmedHandler`,
   `PaymentRefundedHandler`. `SettlementOptions` binding'leri `booking.confirmed` + `payment.refunded`,
   kuyruk `settlement.events`, DLQ `settlement.events.dlq`. Bilinmeyen tip → hata (DLQ yolu).
5. **Ortak Messaging (D-P26-7):** `RabbitMqConsumerOptions.RoutingKeys` (dizi) ekle; kuyruk her anahtara
   bağlanır; `RoutingKey` tek değer olarak **geriye uyumlu** kalsın (`RoutingKeys` boşsa ondan türet).
   Mevcut Search/Booking kullanımları ve `Kirala.Messaging.Tests` bozulmasın; yeni test ekle.
6. **Defter mantığı (AC-1/AC-3/AC-4/AC-5/AC-6):** `SaleLedger` + `RefundLedger` servisleri:
   komisyon `Round(gross×rate, 2, AwayFromZero)`, net = gross−komisyon; iade
   `reversal = min(Round(r×rate,2,AwayFromZero), toplamKomisyon−tersKayıt)`, satır `gross=−r`,
   `commission=−reversal`, `vendor=-(r−reversal)`; inbox + unique ile idempotent; booking yok/para birimi
   uyuşmazlığı/geçersiz tutar → geçici hata (yeniden deneme; `MaxAttempts` sonunda DLQ +
   `settlement.event_rejected` log). Tüm yazımlar tek transaction (`SaveChanges`).
7. **API (AC-8):** `AuthPolicies.Admin` + `AuthRoles.Admin` (paylaşılan `Kirala.Auth`); audience
   `kirala-api`. Uçlar spec §8: summary (para birimi başına toplamlar), ledger (sayfalama default 50,
   max 200, `page>=1`, isteğe bağlı `currency` filtresi), bookings/{id} (404 `booking.not_found`).
   Bilinmeyen satıcı → boş özet `200`. RFC 7807 + `code`.
8. **Altyapı:** `infra/postgres/init-single.sql` → `settlement` rolü + DB (`settlement_dev`).
   `compose.yaml` → `settlement` servisi (postgres+rabbitmq healthy bağımlılığı, `MigrateOnStartup=true`,
   `Auth__*` + `/certs` mount, `RabbitMq__Uri`, `Settlement__CommissionRates__*`, `ports: ["5087:8080"]`).
9. **Testler (AC-1…AC-9):** gerçek Postgres + gerçek RabbitMQ (`KIRALA_TEST_DB`/`KIRALA_TEST_RABBIT`);
   API testleri RS256 test token'ı (`Auth:TestSigningKeyPem`, `Catalog.Tests` deseni). Bir test
   `payment.captured` yayınlandığında **hiçbir** satır yazılmadığını doğrulasın (AC-9).
10. **Smoke:** `scripts/settlement-smoke.sh` — admin token (`kirala-smoke` direct grant, `admin@kirala.test`)
    → demo ile rezervasyon oluştur (booking-smoke deseni, sabit DE item) → `settlement` satırını bekle
    (≤10 sn) → summary/ledger'da satış + komisyon 15% → booking iptal (`payment.refunded`) → ters kayıt
    + `netEarnings` düşüşü → tokensız 401, customer token 403 → PASS/FAIL satırları.

## 3. Yapılmayacak
- `docs/`, `specs/`, `AGENTS.md`, `infra/keycloak/*`, `infra/nginx/*` düzenleme.
- Satıcıya açık uç/UI, payout, gerçek para transferi, vergi/fatura, `payment.captured` tüketimi.
- Booking/Payment/Catalog/Availability kaynak kodu; olay sözleşmeleri; yeni NuGet paketi.
- Test silme/skip/zayıflatma. Kırmızıyı "geçsin diye" değiştirme.

## 4. Doğrulama (laptop)
```bash
DOTNET_CLI_HOME=<repo>/.dotnet-home NUGET_PACKAGES=<main>/.nuget-packages \
KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me' \
KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/' \
KIRALA_TEST_MONGO='mongodb://10.200.0.2:27017' dotnet test Kirala.slnx
```
Canlı (lead koşar): canlı `settlement` rol/DB oluştur → imaj build (`--network=host`) → `compose up -d
settlement` → `settlement-smoke.sh` → `booking-smoke` regresyonu. **`dotnet test` ile canlı smoke'u
aynı anda koşma (INC-51).**

## 5. Kanıt formatı
```
Değişen dosyalar:
AC↔test:
build: (0 warning)
test: (sayılar; önce 403)
smoke: (komut + PASS satırları)
Açık sorular/riskler:
```
