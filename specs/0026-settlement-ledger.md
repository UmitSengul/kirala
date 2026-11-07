# 0026 — Settlement: komisyon ve satıcı defteri — P20-B

> Durum: **KAPANDI (2026-11-07 22:10)** — merge `9f6c625`, tag `p20b`. P20'nin B dilimi. Plan: `specs/plans/0026-plan.md` (D-P26-*).
> Bağımlılık: P20-A (`vendor` rolü, satıcı ürünleri), P5/P17 (`payment.refunded` v1), P3b/P4
> (outbox + ortak tüketici). Borç: #16'nın komisyon kısmı.

## Intent
Satıcı bugün ürününü listeleyebiliyor ama **kazancını göremiyor**, platformun **komisyonu** hiçbir
yerde hesaplanmıyor: para Payment'ta müşteri tarafında duruyor, satıcıya ne kaldığı bilinmiyor.
P20-B ayrı bir **Settlement** servisi kurar: onaylanan rezervasyonları tüketip brüt satış, %15
komisyon ve satıcıya kalan net tutarı **deftere** yazar; iadeler komisyonu orantılı olarak geri
döndürür. Defter **append-only**'dir (düzeltme = yeni satır), satıcı/pazar/para birimi bazında
sorgulanabilir. Öğretilen konular: olay tüketen yeni servis, idempotent tüketici + inbox, para
yuvarlama ve ters kayıt, para birimi başına bakiye, admin sorgu yüzeyi.
Bilinçli olarak **yapılmayacak**: gerçek para transferi, satıcı payout'u (P20-C), satıcıya özet UI'ı
(P20-C), vergi/fatura, çoklu para birimi dönüşümü, komisyonun dinamik/pazarlıklı olması.

## Requirements (davranış)
1. **Servis.** Yeni `Settlement` servisi kendi Postgres veritabanıyla (`settlement`) ve kendi
   migration'larıyla çalışır; başka servisin DB'sine yazmaz. Kaynak olayları **yalnız** tüketir.
2. **Tüketim.** Tek kuyruk (`settlement.events`, durable, DLQ'lu) iki olay tipini dinler:
   - `booking.confirmed` v1 → **satış** kaydı (brüt, komisyon, satıcı neti).
   - `payment.refunded` v1 → **iade** kaydı (ters kayıt: brüt/komisyon/net negatif).
   Zarf `type` alanına göre dağıtım yapılır; bilinmeyen tip kalıcı hatadır (DLQ).
   `payment.captured` **bilinçli tüketilmez**: Booking yalnız capture başarılıysa `confirmed`
   yayınlar ve iki olayın tutarı aynıdır; capture'ı ayrıca dinlemek çifte sayım riski taşır.
3. **Komisyon.** Oran **pazar bazlı** yapılandırmadır (`Settlement:CommissionRates:{US|DE|TR|RU}`,
   varsayılan **0.15**); `0 ≤ oran < 1`, geçersiz değer host'u durdurur. Oran satış anında
   **snapshot**'lanır (`bookings.commission_rate`) — sonradan config değişse geçmiş değişmez.
   `commission = Round(gross × oran, 2, AwayFromZero)`; `net = gross − commission` (kuruş kaybı yok).
4. **Defter (append-only).** `ledger_entries` satırları: `id`, `booking_id`, `vendor_id`, `market_id`,
   `kind` (`sale|refund`), `gross`, `commission`, `vendor_amount` (işaretli: satış +, iade −),
   `currency`, `commission_rate`, `occurred_at`, `source_event_id` (**unique**), `created_at`.
   Satır silinmez/güncellenmez; düzeltme yeni satırla yapılır. Bakiye = `SUM(vendor_amount)`.
5. **İade düzeltmesi.** `payment.refunded` tutarı `r` (o olayın iadesi) ise:
   `reversal = min(Round(r × oran, 2, AwayFromZero), kalanKomisyon)`; burada
   `kalanKomisyon = toplamKomisyon − toplamTersKayıtKomisyonu`. Defter satırı:
   `gross = −r`, `commission = −reversal`, `vendor_amount = −(r − reversal)`.
   Böylece **tam iadede** komisyonun tamamı geri döner; kısmi iadelerde orantılı, yuvarlama
   farkı son iadede kapanır (toplam ters kayıt = toplam komisyon).
6. **Idempotency.** Aynı `eventId` iki kez teslim edilirse **tek** satır yazılır (inbox:
   `processed_events(event_id PK)` + `source_event_id` unique). İki tüketici yarışırsa biri kazanır,
   diğeri `duplicate` sayar; hata yok.
7. **Tutarlılık/geçerlilik.** Satış: `gross > 0`, `currency` desteklenen para birimi, `vendorId`
   boş değil. İade: tutar `> 0`, para birimi **booking'in para birimiyle aynı**; booking bilinmiyorsa
   veya para birimi uyuşmuyorsa satır yazılmaz — geçici hata olarak yeniden denenir, `MaxAttempts`
   sonunda DLQ'ya gider ve `settlement.event_rejected` log'u düşer (sessizce yutulmaz).
8. **Sorgu (admin).** Yalnız `admin` rolü:
   - `GET /api/settlement/sellers/{vendorId}/summary` → para birimi başına
     `{currency, grossSales, refunds, commission, commissionReversed, netEarnings}`.
   - `GET /api/settlement/sellers/{vendorId}/ledger?page&pageSize&currency` → satır listesi
     (default 50, max 200; `page` ≥ 1; dışı `400 request.invalid`).
   - `GET /api/settlement/bookings/{bookingId}` → booking kaydı + o booking'in defter satırları.
   Tokensız `401 auth.unauthenticated`, `admin` olmayan `403 auth.forbidden`, bilinmeyen satıcı
   **boş özet** (hata değil), bilinmeyen booking `404 booking.not_found`.
9. **Gözlemlenebilirlik.** `settlement.sale_recorded`, `settlement.refund_recorded`,
   `settlement.event_duplicate`, `settlement.event_rejected` log satırları (sır yok); sayaçlar
   (OTel borç #30 kapsamı dışı, düz metrik/log).
10. **Kapsam dışı:** satıcıya açık uç/UI (P20-C), payout talebi/transferi (P20-C), `payment.captured`
    tüketimi, vergi/fatura, para birimi dönüşümü, komisyon iadesinin manuel düzeltme ucu.

## Constraints
- **Migration + yeni DB** onaylı (lead, 2026-11-07): `settlement` rolü/DB'si (`init-single.sql`),
  servis migration'ları. Canlı DB oluşturma lead'in işi.
- Para `decimal` + `currency`; **double/float yasak**. Zaman yalnız `TimeProvider`.
- Yeni NuGet paketi yok; minimal API; controller yok.
- Ortak `Kirala.Messaging`'e **çoklu routing key** desteği eklenir (`RoutingKeys`); mevcut tek
  `RoutingKey` kullanımı geriye uyumlu kalır (Search/Booking/Search testleri değişmez).
- Booking/Payment/Catalog kaynak kodları değişmez; olay sözleşmeleri (`booking.confirmed`,
  `payment.refunded`) **değişmez**.
- `docs/`+`specs/` ajan tarafından düzenlenmez.

## Context (ölçülen)
- `docs/contracts/events/booking-confirmed.v1.json`: `bookingId, itemId, customerId, vendorId,
  marketId, period, total{amount,currency}` — komisyon için gereken her şey var.
- `docs/contracts/events/payment-refunded.v1.json` (P17): `amount` (bu iadenin tutarı),
  `refundedAmount`, `remainingAmount`, `reason`.
- `src/Shared/Kirala.Messaging/Consumer/*`: tek `RoutingKey`, tek `IConsumerHandler`;
  P20-A'da Search'te `item.*` joker + zarf `type` dağıtıcısı deseni kuruldu.
- `src/Services/Search/Search.Api/Events/*` + `Data/ItemIndexStore.cs`: inbox + idempotent yazım deseni.
- `src/Shared/Kirala.Auth/*`: `AuthPolicies`/`AuthRoles` (P20-A'da `vendor` eklendi).
- `infra/postgres/init-single.sql`: 5 rol/DB; `settlement` eklenecek.
- `.slnx` + `Directory.Packages.props`: yeni proje/test projesi buraya eklenir.

## Acceptance Criteria
| ID | Kriter (tek başına test edilebilir) | Test |
|---|---|---|
| AC-1 | `booking.confirmed` → tek `sale` satırı; komisyon = `Round(gross×rate,2)`, net = gross−komisyon, oran booking'e snapshot'lanır | `SaleLedgerTests` |
| AC-2 | Pazar bazlı oran: DE/US/TR/RU config'ten okunur; varsayılan 0.15; `0` ve `0.99` sınırları; geçersiz oran host'u durdurur | `SettlementOptionsTests` |
| AC-3 | `payment.refunded` (tam iade) → komisyonun tamamı geri döner, `netEarnings = 0`; satırlar işaretli (negatif) | `RefundLedgerTests` |
| AC-4 | Kısmi iadeler: 10.00 × 0.15 = 1.50 ters kayıt; ikinci iade kalanı kapatır; yuvarlama farkı son iadede; toplam ters kayıt = toplam komisyon | `RefundLedgerTests` (teori + sınır) |
| AC-5 | Idempotency: aynı `eventId` iki kez → tek satır, ikinci `duplicate`; iki paralel işleme → tek satır | `SettlementIdempotencyTests` |
| AC-6 | Reddetme: bilinmeyen booking'li iade / para birimi uyuşmazlığı / `gross<=0` → satır yok, yeniden deneme, `MaxAttempts` sonunda DLQ + `event_rejected` log | `SettlementRejectionTests` |
| AC-7 | Bilinmeyen zarf tipi → DLQ (mevcut retry/DLQ davranışı korunur) | `SettlementConsumerTests` |
| AC-8 | Sorgu uçları: summary para birimi başına doğru toplamlar; ledger sayfalama 1…200/`page`≥1; bilinmeyen satıcı boş özet; bilinmeyen booking 404; tokensız 401, admin olmayan 403 | `SettlementApiTests` |
| AC-9 | Gerçek broker: `booking.confirmed` + `payment.refunded` mesajları kuyruğa yayınlanınca defter satırları oluşur; `payment.captured` yok sayılır | `SettlementConsumerTests` (Rabbit) |
| AC-10 | Regresyon: `dotnet test Kirala.slnx` yeşil (403 + yeni); `booking-smoke`/`payment-smoke`/`seller-smoke` PASS; compose'da settlement healthy; booking akışı yavaşlamaz | Tam süit + canlı smoke |

### Sınır değerleri (kanıtta ayrıca)
- `gross` 0.01 (komisyon 0.00), 0.03/0.05/0.33 (yuvarlama: 0.005 → 0.01), 45.00 (6.75), 1.000.000,00.
- İade: 0.01, 0.02, tam tutar, tam tutar − 0.01, tam tutar + 0.01 (olay sözleşmesi izin vermez → 409'u
  Payment verir; Settlement yalnız geçerli tutarı görür), iki iadenin toplamı = tam.
- `pageSize` 0/1/200/201; `page` 0/1.
- Aynı `eventId` 3 kez; aynı booking için iki `booking.confirmed` (farklı eventId) → **iki satır**
  (çifte satış gerçek bir iş hatasıdır; idempotency event bazlıdır — testle belgelenir).

## Definition of Done
- [ ] Her AC'nin testi yeşil (birim + Postgres entegrasyonu + gerçek broker testi)
- [ ] Sınır değerler testte
- [ ] `settlement` DB'si + migration'lar; compose servisi healthy
- [ ] Admin sorgu yüzeyi canlıda doğrulandı; docs/runbook/projectstatus kapanışta güncel
- [ ] Kanıt paketi tamam

## Verification Evidence (2026-11-07 21:05–22:10)
- **Testler:** tam süit **465/465** (bağımsız lead koşusu; Failed 0, Skipped 0) — Messaging **8** (4 → +4),
  Catalog 138, Availability 66, Search 22, Payment 52, Booking 121, **Settlement 58**. Build **0 warning**.
  (İlk tam koşuda 1 Messaging + 1 Booking testi yük altında kırmızı düştü; ikisi de tek başına PASS,
  ardından tam süit yeşil — INC-61.)
- **DB/migration:** `settlement` rolü + DB'si canlı Postgres'te oluşturuldu; `20261107200636_InitialCreate`
  `MigrateOnStartup` ile uygulandı (`bookings`, `ledger_entries`, `processed_events`).
  `init-single.sql` taze volume için 6. rol/DB'yi tanımlar.
- **Dağıtım:** `kirala-settlement` imajı `--network=host` ile derlendi; servis **healthy**;
  log: `consumer.started queue=settlement.events exchange=kirala.events
  routingKeys=booking.confirmed,payment.refunded`.
- **Binding (AC-9 kanıtı):** RabbitMQ `settlement.events` kuyruğu yalnız `booking.confirmed` +
  `payment.refunded` anahtarlarına bağlı; `payment.captured` **bağlı değil** (çifte sayım yok).
- **Canlı akış (AC-1/AC-3/AC-4/AC-8):** `settlement-smoke.sh` **PASS** — booking 201 (45.00 EUR) →
  satış satırı (gross 45.00, komisyon **6.75**, net 38.25) → summary/ledger doğru → iptal 200 →
  ters kayıt (gross −45.00, komisyon −6.75, net −38.25) → `netEarnings` tabana döndü,
  `commissionReversed` +6.75 → tokensız **401**, customer token **403**.
- **Defter bütünlüğü:** canlı DB'de `SUM(gross − commission − vendor_amount) = 0.00` (kuruş kaybı yok);
  satır sayıları `processed_events` ile tutarlı (14 booking → 14 satış + 10 iade = 24 olay).
- **Regresyon:** `booking-smoke` PASS (settlement tüketimi akışı yavaşlatmadı), `search-smoke` PASS,
  `seller-smoke` PASS, `auth-smoke` PASS; 12 konteyner healthy (settlement dahil).
- **Ekran görüntüsü:** UI yok (satıcıya açık yüzey P20-C); kanıt API çıktısı + DB sorguları.

### DoD
- [x] Her AC'nin testi yeşil (58 Settlement testi + gerçek broker entegrasyonu)
- [x] Sınır değerler testte (0.01/0.03/0.05/0.33/45.00/1.000.000; iade 0.01, tam, tam−0.01; 3× aynı olay)
- [x] `settlement` DB'si + migration'lar; compose servisi healthy
- [x] Admin sorgu yüzeyi canlıda doğrulandı; runbook/projectstatus kapanışta güncel
- [x] Kanıt paketi tamam

### Sapmalar / bilinçli sınırlar
- **`payment.captured` tüketilmez** (D-P26-2): `booking.confirmed` zaten capture sonrası yayınlanır ve
  aynı tutarı taşır; iki olayı dinlemek çifte sayım riski. Kısmi capture modeli eklenirse yeniden bakılmalı.
- **Satıcıya açık uç yok:** B dilimi yalnız admin sorguları; satıcı özeti + payout P20-C.
- **Yuvarlama:** komisyon `AwayFromZero`; iadede kalan komisyon kırpması. Ör. 0.33 × 0.15 = 0.0495 → **0.05**
  (banker's rounding değil); testle sabitlendi.
- **`seller-smoke` değil `settlement-smoke`:** canlı doğrulama betiği `scripts/settlement-smoke.sh`;
  ilk koşuda betik hatası bulundu (iade sonrası summary çağrısı `summary-refund` yerine `summary`
  adıyla yazıyordu → dosya yok → yanlış kırmızı). Lead düzeltti ve tanı mesajına gövde eklendi.
- **DLQ replay elle:** `settlement.events.dlq` için otomatik replay yok (borç #59); `event_rejected`
  log'u + DLQ mesajı incelenir.
- **Aynı booking için iki farklı `eventId` ile iki `booking.confirmed`** iki satır yazar (event bazlı
  idempotency; spec'te sınır değer olarak test edildi). Booking outbox'ı bunu üretmez.
- **Test DB bağımlılığı:** Settlement testleri `KIRALA_TEST_DB` ister; Testcontainers fallback yok
  (yeni paket eklenmedi), sessiz skip yok.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 1 (kapalı) |
| Düzeltme turu sayısı | 2 (smoke dosya adı; tam süit flake'i tekrar koşu) |
| Bulgu gerçek/gürültü | 1 gerçek (smoke betiği) / 2 gürültü (flake, izole PASS) |
| Regresyon | Yok — 465/465 + 5 smoke PASS |
| Kaçan hata | Smoke betiği canlı koşulmadan "PASS" denemezdi; betik testi (shellcheck/örnek koşu) yok |
