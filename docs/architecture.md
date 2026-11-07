# Mimari

> Kaynak: Kirala Plan v0.5. Bu dosya uygulamanın mimari tek kaynağıdır; değişiklik ADR ile yapılır.

## 1. Ürün ve kapsam
Ekipman kiralama: keşif → müsaitlik → hold (8 dk) → ödeme → teslim → iade. Geç iadede ceza, depozito.
Kapsam dışı: gerçek ödeme sağlayıcısı, KYC, kargo, mobil, eyalet bazlı satış vergisi motoru, üretim Kubernetes'i.

## 2. Servis haritası
| Servis | Tek sorumluluk | Veri | Dış API | İç API |
|---|---|---|---|---|
| Identity (Keycloak) | Kimlik, rol, tenant claim | Keycloak DB | OIDC | — |
| Catalog | Ekipman, fiyat, çeviri, pazar | Postgres `catalog` + MinIO | REST | — |
| Availability | Aralık envanteri, hold, çakışma | Postgres `availability` + Redis | — | gRPC |
| Booking | Kiralama yaşam döngüsü, saga | Postgres `booking` | REST | — |
| Payment | Yetkilendirme, capture, iade | Postgres `payment` | REST + webhook | REST (iç) |
| Search | Arama read model'i | MongoDB | REST | — |
| Settlement | Komisyon, satıcı defteri, hakediş (P20-B/C) | Postgres `settlement` | REST (yalnız admin) | — |
| Notification | E-posta + SignalR | — | REST + WS | — |
| Gateway | Yönlendirme, kimlik, kota | — | — | — |
| Web (BFF) | UI, oturum çerezi | — | HTTPS | — |

## 3. İletişim
- Anında tutarlılık gereken iç çağrı: **gRPC** (deadline zorunlu).
- Kullanıcıya veri: **REST** (RFC 7807 hata).
- Yan etki/fan-out/yavaş iş: **event + outbox**.
- Settlement olay tüketir: `booking.confirmed` (satış tahakkuku) + `payment.refunded` (ters kayıt);
  tek kuyruk, iki binding, zarf `type` dağıtıcısı (D-P26-2/7). `payment.captured` bilinçli tüketilmez.
- Uzun iş akışı: **saga** (Booking orkestrasyonu).
- Yasak: A→B→C senkron zinciri; event'i request/response gibi kullanmak; aynı veriyi iki servisin yazması.

## 4. Pazar, dil, para
Üç eksen bağımsız: **dil** (kullanıcı), **pazar** (envanter/hukuk), **para** (pazar belirler).

| Pazar | Alt alan adı | Para | Varsayılan dil | Vergi | Mod |
|---|---|---|---|---|---|
| ABD | `us.` | USD | en | %8,25 (demo) | hariç |
| Almanya | `de.` | EUR | de | %19 | dahil |
| Türkiye | `tr.` | TRY | tr | %20 | dahil |
| Rusya | `ru.` | RUB | ru | %20 | dahil |

- Dil çözümü: yol → çerez → profil → `Accept-Language` → pazar varsayılanı.
- Pazar çözümü: alt alan adı → çerez → profil → geo-IP önerisi → `us`.
- **IP dili belirlemez**; IP yalnızca pazar önerir.
- İlk istekte 302 ile açık URL (`/tr/...`).
- Para yalnız pazarın birimi; çevrim gösterimi yok. Raporlama bazı USD; `fx_rate_to_usd` snapshot.
- Yasal metinler pazarın resmî dilinde.

## 5. Veri sahipliği
| Servis | Veritabanı | Ana tablolar |
|---|---|---|
| Catalog | `catalog` | `markets`, `items`, `item_translations`, `item_images`, `outbox` |
| Availability | `availability` | `holds`, `reservations`, `outbox` |
| Booking | `booking` | `bookings`, `booking_events`, `outbox`, `inbox` |
| Payment | `payment` | `payments`, `refunds`, `outbox`, `inbox` |

- Her servis yalnız kendi DB'sine bağlanır; çapraz sorgu/foreign key yok.
- Yerel: 6 ayrı Postgres; VPS: tek Postgres + 6 DB (connection string farkı) — Settlement (P20-B) dahil.
- Migration'lar servis içinde, numaralı, geri alınabilir; üretimde onaylı adım.

## 6. Tutarlılık
- Yazan her servis event'i **aynı transaction'da** outbox'a yazar; ayrı yayıncı gönderir.
- Tüketici `inbox` ile idempotent; aynı event iki kez → tek yan etki.
- Sıra garantisi varsayılmaz; şema geriye uyumlu, kırıcı değişiklik yeni sürüm.
- Ödeme saga'sı: hold → authorize → confirm → capture; timeout'ta telafi.

## 7. Sınırlar
- Modüller arası erişim yalnız public sözleşme; `Contracts` dışında paylaşılan iş kodu yok.
- İç servisler dışarıya kapalı; tek giriş Nginx.
- Gateway'de iş kuralı yok.
- Katman: `Api → Application → Domain → Infrastructure`; `Domain` altyapıya bağımlı değil.

## 8. Deployment
| Bileşen | Port |
|---|---|
| Nginx | 8080/8443 |
| Web | 3000 |
| Gateway | 8090 |
| Keycloak | 8081 |
| Catalog | 8082 |
| Availability (h2c) | 8083 |
| Booking | 8084 |
| Payment | 8085 |
| Search | 8086 |
| Notification | 8087 |
| Postgres | 5432–5436 (yerel) |
| Mongo / Redis / RabbitMQ | 27017 / 6379 / 5672 |

- Günlük geliştirme ve VPS: Docker Compose. Yerelde HTTP; TLS desktop/P8 aşamasında.
- P8: Podman compose + kind (aynı imajlar, yalnız `deploy/` değişir).

## 9. Gözlemlenebilirlik
OpenTelemetry (HTTP, gRPC, EF, MassTransit), `X-Request-Id`, yapılandırılmış log (PII maskeli), `/health/live` + `/health/ready`.
Metrikler: p95, `booking_created_total`, `hold_conflict_total`, `payment_failure_total`, `outbox_pending_age_seconds`.

## 10. ADR'ler
0001 servis sınırları · 0002 senkron/asenkron · 0003 saga · 0004 veri sahipliği · 0005 pazar/dil çözümlemesi.
