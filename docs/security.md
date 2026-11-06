# Güvenlik

## Kimlik
- Kullanıcı: OIDC Authorization Code + PKCE (Keycloak). Token BFF'te kalır; tarayıcıya inmez.
- Servisler: client-credentials (`booking-payment` → `payment-api`, `booking-availability` → `availability-api`);
  çağrılan servis kendi **audience**'ını ve `service` rolünü doğrular. HTTP ve gRPC aynı desen. Kullanıcı token'ı (`aud=kirala-api`) iç API'de **403** alır (P6-C1).
  Token yalnız bellekte cache'lenir (exp-60 sn'de yenilenir); log'a yazılmaz.
  **Not (borç #39):** gRPC h2c kanalda `CallCredentials` için `UnsafeUseInsecureChannelCallCredentials` açık;
  servis token'ı iç ağda cleartext akar. P8'de TLS/mTLS ile kapatılacak.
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
| Çift ödeme | Idempotency-Key + UNIQUE |
| Aşırı istek | Nginx + servis kotası (429 + retry-after) |
| Sır sızıntısı | user-secrets/env; repoda anahtar yok |
| Log'da PII | Maskeleme; kart verisi hiç işlenmez |

## Sırlar
Geliştirme `dotnet user-secrets`; CI ortam değişkeni; üretim secret manager. Repoda anahtar/parola/connection string yok.
Servis istemcisi secret'ı `KEYCLOAK_BOOKING_PAYMENT_SECRET` (compose `.env` ↔ `keycloak-smoke` aynı değer); rotasyon
elle senkron edilir (borç #37).

## Geo-IP
Ham IP loglanmaz; yalnız ülke kodu işlenir. Dil IP'den türetilmez (ADR-0005).
