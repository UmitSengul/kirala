# 0006 — Outbox yayıncısı + yarıda kalmış rezervasyon temizliği (P3b)

> Durum: **taslak rev 1** — insan onayı bekliyor (plan: `specs/plans/0006-plan.md`, D-P3b-*).
> Kapsam: Booking servisi içinde outbox'ın gerçekten yayınlanması ve `PendingPayment` artıklarının toplanması. Tüketici servisleri (Search/Notification) kapsam dışı.

## Intent
Rezervasyon kesinleştiğinde/iptal olduğunda yazılan olay, bugün yalnız veritabanında duruyor; dışarıdaki hiçbir servis haberdar olmuyor. Bu dilimde olay gerçekten kuyruğa gitsin ve kuyruk erişilemezse kaybolmasın diye "en az bir kez" teslim edilsin. Ayrıca süreç yarıda çöktüğünde geride kalan "ödeme bekliyor" rezervasyonlar kendiliğinden iptal edilsin ki ekipman kilitli kalmasın.
Başarı: outbox'a yazılan her olay makul sürede kuyrukta görünür; kuyruk düşükken olay kaybolmaz, döndüğünde yayınlanır; 10 dakikadan eski yarım kayıt kalmaz; müşteri aynı anda iptal etse de tek sonuç oluşur.

Bilinçli olarak yapılmayacak: tüketici servisleri ve inbox (P4), dead-letter kuyruğu ve yeniden oynatma (P4), OTel export (P8), çoklu instance liderlik/kilitleme.

## Requirements (davranış)
- Durum değişikliğiyle aynı transaction'da yazılan her olay, kuyruğa **en az bir kez** yayınlanır; yayın onaylanana kadar "yayınlanmadı" sayılır.
- Yayın onayı gelmezse kayıt yayınlanmamış kalır ve sonraki turda yeniden denenir; olay kimliği (`eventId`) değişmez.
- Yayıncı, tüketici kuyruğu oluşturmaz; yalnız exchange'e yayınlar (kuyruk sahibi tüketicidir).
- Ödeme bekleyen bir rezervasyon belirlenen süreden uzun süre ilerlemezse iptal edilir, tuttuğu envanter bırakılır ve iptal olayı yayınlanır.
- Temizlik, taze kayıtlara ve kesinleşmiş rezervasyonlara dokunmaz; müşteri iptaliyle yarışırsa tek geçiş olur.
- Sistem, yayınlanan olay sayısını ve bekleyen en eski olayın yaşını gözlemlenebilir kılar (metrik).

## Constraints
- **Mesajlaşma:** `RabbitMQ.Client` **7.2.2** (onay: 2026-11-05). Başka yeni paket yok.
- Exchange `kirala.events` (topic, durable); routing key = olay tipi (`booking.confirmed`, `booking.cancelled`). Publisher confirms açık.
- **At-least-once**; yayın tarafında dedup yok, tüketici `eventId` ile idempotent olacak (P4).
- Yayın ve temizlik ayrı arka plan işleri; iş mantığı `RunOnceAsync` olarak ayrı sınıfta (test edilebilir), `BackgroundService` yalnız döngü.
- Zaman `TimeProvider`; `DateTime.UtcNow` yok. Ayar: `Outbox:PollIntervalSeconds` (5), `Outbox:BatchSize` (20), `Reaper:IntervalSeconds` (60), `Reaper:PendingTimeoutMinutes` (10), `RabbitMq:Uri`.
- **KAPSAM DIŞI:** tüketiciler, inbox, DLQ/retry politikası, OTel, çoklu instance, nginx/edge.

## Context
- ADR-0002 (event + outbox), ADR-0003 (saga), ADR-0004 (veri sahipliği).
- Sözleşmeler: `docs/contracts/events/booking-confirmed.v1.json`, `booking-cancelled.v1.json` (`reason`'a `pending_timeout` eklendi), `availability.proto` (`CancelReservation`).
- Önceki dilim: `specs/0005-booking.md` (outbox yazımı, AC-11).

## Acceptance Criteria

| ID | Kriter (tek başına test edilebilir) | Test |
|---|---|---|
| AC-1 | Yayınlanmamış satır onay sonrası `published_at` dolar; sonraki turda aynı satır yayınlanmaz | `OutboxPublisherTests.AC_1_yayinlanan_satir_isaretlenir_ve_tekrar_yayinlanmaz` |
| AC-2 | Yayın hata/nack verirse `published_at` null kalır; sonraki turda yeniden denenir, `eventId` değişmez | `AC_2_hata_yayini_erteler_ve_event_id_korunur` |
| AC-3 | Parti sınırı: 25 bekleyen satır + `BatchSize=20` → 20 yayın; ikinci tur kalan 5 | `AC_3_batch_siniri_uygulanir` |
| AC-4 | 10 dk'dan eski `PendingPayment` → `Cancelled` (`pending_timeout`), envanter bırakılır, `booking.cancelled` outbox'a yazılır | `PendingBookingReaperTests.AC_4_eski_pending_iptal_edilir` |
| AC-5 | Taze `PendingPayment` ve `Confirmed` kayıtlar temizlikten etkilenmez | `AC_5_taze_ve_kesinlesmis_kayitlar_etkilenmez` |
| AC-6 | Müşteri iptali ile temizlik yarışırsa tek durum geçişi ve tek outbox satırı olur | `AC_6_iptal_ile_yaris_tek_gecis` |
| AC-7 | Envanter zaten bırakılmışsa (`CancelReservation` NotFound) kayıt yine iptal edilir; telafi hatası olarak kaydedilmez | `AC_7_envanter_yoksa_da_iptal_edilir` |
| AC-8 | Metrik: yayında `outbox.published_total` artar; bekleyen varken `outbox.pending_age_seconds` > 0 (`MeterListener`) | `OutboxMetricsTests.AC_8_metrikler_yayini_ve_bekleyeni_gosterir` |
| AC-9 | Gerçek broker: `kirala.events` exchange'ine bağlı kuyruğa mesaj `booking.confirmed` routing key'i ile ulaşır; gövde `eventId`/`type` taşır | `RabbitMqOutboxTransportTests.AC_9_mesaj_kuyruga_ulasir` |
| AC-10 | Boş outbox turunda hiç yayın yapılmaz (sorgu döner, hata yok) | `AC_10_bos_outbox_turu_yan_etkisiz` |

## Sınır değerleri (testte ayrıca)
| Alan | Değerler |
|---|---|
| batch | 0 bekleyen, 1 satır, 20 satır, 21 satır (`BatchSize=20`) |
| yaş | 9 dk 59 sn (dokunulmaz), 10 dk (dokunulmaz), 10 dk + 1 sn (iptal) |
| `PendingPayment` sayısı | 0, 1, 5 |
| yayın hatası | ilk turda hata, ikinci turda başarı |

## Definition of Done
- [x] AC-1, AC-2, AC-3, AC-8, AC-9, AC-10 testli ve yeşil (A, `417db88`, merge `3feaedb`)
- [x] AC-4…AC-7 testli ve yeşil (B, `6b4350c`, merge `3274345`)
- [ ] `./scripts/test.sh` yeşil; mevcut 175 test zayıflatılmadı
- [x] Mutasyon: `published_at` ack'ten önce atılırsa AC-2 kırmızı (lead doğruladı: `Failed: 1`)
- [x] Mutasyon: reaper guard'ı kaldırılınca AC-6 kırmızı (lead doğruladı: `Failed: 1`)
- [x] `RabbitMQ.Client` 7.2.2 `Directory.Packages.props`'a eklendi (onaylı)
- [x] Compose: booking → `RabbitMq__Uri`, `depends_on rabbitmq healthy` (canlıda `outbox.rabbitmq.connected`)
- [x] Gerçek broker testi desktop RabbitMQ ile koştu (`KIRALA_TEST_RABBIT`, RabbitMQ 4.4.0)
- [x] `booking-cancelled` şemasına `pending_timeout` eklendi (lead)
- [x] Ajan `docs/`/`specs/` düzenlemedi

## Verification Evidence
- A: Booking **66/66** (lead bağımsız koşusu, gerçek broker dahil); çözüm **184/184** (61 + 57 + 66).
- Mutasyon (lead): `published_at` ack'ten önce yazılınca AC-2 `Failed: 1`.
- Gerçek broker: `kirala.events` topic/durable, `publish_in` arttı; test kuyrukları temizlendi.
- Compose (desktop): booking → RabbitMQ bağlandı (`outbox.rabbitmq.connected`), bekleyen 6 satır yayınlandı; smoke öncesi/sonrası geçici kuyruk `booking.confirmed` mesajlarını aldı; DB'de `outbox` 8/8 `published_at` dolu.
- B: Booking **75/75** (lead koşusu); çözüm **193/193**.
- Mutasyon (lead): UPDATE guard kaldırılınca AC-6 `Failed: 1` (beklenen 0, gerçek 1).
- **Canlı reaper (desktop):** 21 dk eski `pending_payment` satırı → `cancelled|pending_timeout`, `booking_events`'te `booking.cancelled`, outbox'ta yayınlanmış (`reason=pending_timeout`).
- Sınır: tam 10 dk dokunulmadı (`updated_at < cutoff`), 10 dk + 1 sn iptal — testte sabit.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon | 2 (reaper eşiği `<` netleşti; `pending_timeout` sözleşmeye eklendi) |
| Düzeltme turu | 1 (lead: reaper eşiği çelişkisi plan dosyasında) |
| Bulgu gerçek/gürültü | 2 / 0 (eşik çelişkisi; `status` CHECK eksikliği — INC-31) |
| Regresyon | 0 (175 test değişmeden) |
| Kaçan hata | 0 |
