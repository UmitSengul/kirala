# Güvenlik

## Kimlik
- Kullanıcı: OIDC Authorization Code + PKCE (Keycloak). Token BFF'te kalır; tarayıcıya inmez.
- Servisler: client-credentials; her servis kendi audience'ını doğrular.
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
| Çift ödeme | Idempotency-Key + UNIQUE |
| Aşırı istek | Nginx + servis kotası (429 + retry-after) |
| Sır sızıntısı | user-secrets/env; repoda anahtar yok |
| Log'da PII | Maskeleme; kart verisi hiç işlenmez |

## Sırlar
Geliştirme `dotnet user-secrets`; CI ortam değişkeni; üretim secret manager. Repoda anahtar/parola/connection string yok.

## Geo-IP
Ham IP loglanmaz; yalnız ülke kodu işlenir. Dil IP'den türetilmez (ADR-0005).
