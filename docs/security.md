# Güvenlik

## Kimlik
- Kullanıcı: OIDC Authorization Code + PKCE (Keycloak). Token BFF'te kalır; tarayıcıya inmez.
- Servisler: client-credentials (`booking-payment` → `payment-api`, `booking-availability` → `availability-api`);
  çağrılan servis kendi **audience**'ını ve `service` rolünü doğrular. HTTP ve gRPC aynı desen. Kullanıcı token'ı (`aud=kirala-api`) iç API'de **403** alır (P6-C1).
  Token yalnız bellekte cache'lenir (exp-60 sn'de yenilenir); log'a yazılmaz.
  **İç TLS (P8-A, borç #39 kapandı):** Booking → Availability gRPC TLS'tir; sunucu sertifikası yerel dev CA
  ile imzalıdır (SAN `availability`), istemci yalnız bu CA'ya güvenir (`X509Chain` `CustomRootTrust`), sistem
  köklerine güvenilmez. `UnsafeUseInsecureChannelCallCredentials` yalnız in-process test kanalında.
  **Açık (borç #41/#42):** Booking → Payment HTTP ve tarayıcı edge'i (nginx 8080 / Keycloak 8081) hâlâ HTTP;
  sırasıyla P8-B/P8-C.
- Claim: `sub`, `role` (customer/vendor/admin), `vendor_id`, `market_id`.

## Yetki matrisi (özet)
| Kaynak | Kural |
|---|---|
| Kendi rezervasyonu | `sub` eşleşmeli; değilse 404 |
| Satıcı ekipmanı | `vendor_id` eşleşmeli |
| Pazar verisi | `market_id` eşleşmeli |
| Admin uçları | `role=admin` + audit log |

## Tehditler
| Tehdit | Önlem |
|---|---|
| IDOR | Her sorguda sahiplik filtresi; 404 |
| Kiracı sızıntısı | `vendor_id` zorunlu global filtre |
| Fiyat manipülasyonu | Fiyat istemciden alınmaz |
| Webhook sahteciliği | HMAC + timestamp + replay penceresi |
| İç çağrı sahteciliği | client-credentials + hedef audience + `service` rolü (P6-C1); Catalog/Search okuma bilinçli anonim |
| İç ağda dinleme (gRPC) | TLS + özel dev CA, sertifika doğrulaması zorunlu (P8-A) |
| Çift ödeme | Idempotency-Key + UNIQUE |
| Aşırı istek | Nginx + servis kotası (429 + retry-after) |
| Sır sızıntısı | user-secrets/env; repoda anahtar yok |
| Log'da PII | Maskeleme; kart verisi hiç işlenmez |

## Sırlar
Geliştirme `dotnet user-secrets`; CI ortam değişkeni; üretim secret manager. Repoda anahtar/parola/connection string yok.
Servis istemcisi secret'ı `KEYCLOAK_BOOKING_PAYMENT_SECRET` (compose `.env` ↔ `keycloak-smoke` aynı değer); rotasyon
elle senkron edilir (borç #37). TLS özel anahtarları `deploy/certs/` altında, **repoda yok**; `sync-desktop.sh`
bu dizini kopyalamaz.

## Geo-IP
Ham IP loglanmaz; yalnız ülke kodu işlenir. Dil IP'den türetilmez (ADR-0005).
