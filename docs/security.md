# Güvenlik

## Kimlik
- Kullanıcı: OIDC Authorization Code + PKCE (Keycloak). Token BFF'te kalır; tarayıcıya inmez.
- Servisler: client-credentials (`booking-payment` → `payment-api`, `booking-availability` → `availability-api`);
  çağrılan servis kendi **audience**'ını ve `service` rolünü doğrular. HTTP ve gRPC aynı desen. Kullanıcı token'ı (`aud=kirala-api`) iç API'de **403** alır (P6-C1).
  Token yalnız bellekte cache'lenir (exp-60 sn'de yenilenir); log'a yazılmaz.
  **İç TLS (P8-A, borç #39 kapandı):** Booking → Availability gRPC TLS'tir; sunucu sertifikası yerel dev CA
  ile imzalıdır (SAN `availability`), istemci yalnız bu CA'ya güvenir (`X509Chain` `CustomRootTrust`), sistem
  köklerine güvenilmez. `UnsafeUseInsecureChannelCallCredentials` yalnız in-process test kanalında.
  **P8-B (borç #41 kapandı):** Booking → Payment da TLS'tir (`payment` sertifikası, aynı dev CA);
  istemci yalnız CA'ya güvenir, cleartext istek TLS hatası alır. `payment-smoke` `CA_FILE` olmadan çalışmaz (`-k` yok).
  **P12-A (borç #42'nin ilk yarısı):** Keycloak artık **HTTPS 8443** (dev CA ile imzalı PEM); 8081 yalnız
  konteyner içi (host'a kapalı). Booking/Payment/Availability JWKS/discovery'yi `https://keycloak:8443` +
  yalnız dev CA (`Auth__CaPath`) ile çeker; BFF iç token/JWKS çağrıları https + `NODE_EXTRA_CA_CERTS`.
  CA yok/yanlışsa doğrulama başarısız olur, insecure'e düşmez (log: `auth.tls.*`).
  **P12-B (borç #42 kapandı):** tarayıcı edge'i **https** — nginx `:443` TLS'i sonlandırır (TLS1.2/1.3),
  `:8080` yalnız `/healthz` + https **301**. `AUTH_URL=https://10.200.0.2`; oturum çerezleri
  `Secure; HttpOnly; SameSite=Lax`, CSRF `Origin` https, Keycloak redirect/post-logout URI'ları https.
  HSTS bilinçli yok (dev, IP + özel CA). **Kalan:** servis-token endpoint'i iç ağda http (borç #49);
  Keycloak health legacy bayrağı (borç #48); gerçek alan adı/LE sertifikası üretim işi.
  **P13 (borç #43 kapandı):** iç hatlarda **mTLS** — Booking → Availability (gRPC 8081) ve Booking → Payment
  (HTTPS 8080) istemci sertifikası ister (`booking-client`, EKU `clientAuth`); sunucular yalnız dev CA
  zincirine güvenir (fail-closed). Taşıma kimliği **JWT'yi ikame etmez**: `aud` + `service` rolü aynen
  zorunludur (defense in depth). `Mtls:Enabled` kapalıyken (test host'ları) davranış değişmez.
  **Kalan:** Keycloak mTLS yok (borç #51); Availability kanalı istemci sertifikasını yalnız env'den okur (borç #52).
  **Token ömrü ve iptal (P11, borç #38 kapandı):** access token **300 sn** (`exp-iat`, realm'de explicit);
  refresh token **tek kullanımlık rotasyon** (`revokeRefreshToken=true`, `refreshTokenMaxReuse=0`) — eski
  token replay'i `invalid_grant` ve oturum iptali üretir. BFF refresh'i **tek uçuş** (aynı tokenla paralel
  401'ler tek grant paylaşır; yoksa rotasyon rastgele logout üretir). Logout `end_session` oturumu kapatır;
  o oturumun refresh token'ı anında ölür. **Kalan risk (borç #45):** logout sonrası access token en fazla
  300 sn daha geçerlidir; anında iptal jti denylist gerektirir ve kapsam dışıdır.
  **Rotasyon (P10, borç #40 kapandı):** `--status` kalan günü raporlar (PFX doğrulaması için parola ister);
  `--renew-before 30` yalnız süresi yaklaşan **sunucu** setlerini yeniler (CA korunur) ve restart hatırlatır.
  CA rotasyonu bilinçli `--force` işidir; `--renew-before` CA'yı kendiliğinden yenilemez.
- Claim: `sub`, `realm_access.roles` (`customer`/`vendor`/`support`/`admin`/`service`), `aud`, `iss`, `exp`.
  Kimlik yalnız `sub`; `vendor_id`/`market_id` token'da taşınmaz — sunucu üretir (P20-A).

## Yetki matrisi (özet)
| Kaynak | Kural |
|---|---|
| Kendi rezervasyonu | `sub` eşleşmeli; değilse 404 |
| Rezervasyon listesi (`GET /api/bookings`, P14) | Politika `Customer`; sorgu `customer_id = sub` ile filtrelenir, başkasının satırı listede yok; `limit` 1…100 dışı → 400 (sessiz kırpma yok) |
| Satıcı ekipmanı (P20-A) | Politika `Vendor` (`/api/vendor/*`); `vendorId` = token `sub`, gövdeden alınmaz; başka satıcının/yok/silinmiş ürün → **404** (varlık sızdırılmaz); public `GET /api/items*` anonim (bilinçli) |
| Satıcı paneli (`/[locale]/seller`) | Sunucu kapısı yalnız UX: `Session.roles` access token'dan okunur; gerçek karar Catalog JWT doğrulamasıdır |
| Pazar verisi | `market_id` eşleşmeli |
| Settlement sorguları (P20-B) | Politika `Admin` (`/api/settlement/*`); yalnız `admin` rolü; sonuçlar satıcı/para birimi bazında toplanır, satıcıya açık uç yok (P20-C) |
| Admin uçları | `role=admin` + audit log |

## Tehditler
| Tehdit | Önlem |
|---|---|
| IDOR | Her sorguda sahiplik filtresi; 404 |
| Kiracı sızıntısı | `vendor_id` zorunlu global filtre |
| Fiyat manipülasyonu | Fiyat istemciden alınmaz |
| Webhook sahteciliği | HMAC + timestamp + replay penceresi |
| İç çağrı sahteciliği | client-credentials + hedef audience + `service` rolü (P6-C1); Catalog/Search okuma bilinçli anonim |
| İç ağda dinleme (gRPC) | TLS + özel dev CA + **mTLS** (P13, clientAuth EKU); eşikli yenileme (P10); JWKS https (P12-A) |
| Çift ödeme | Idempotency-Key + UNIQUE |
| Aşırı istek | Nginx + servis kotası (429 + retry-after) |
| Sır sızıntısı | user-secrets/env; repoda anahtar yok |
| Log'da PII | Maskeleme; kart verisi hiç işlenmez |

## Sırlar
Geliştirme `dotnet user-secrets`; CI ortam değişkeni; üretim secret manager. Repoda anahtar/parola/connection string yok.
Servis istemcisi secret'ı `KEYCLOAK_BOOKING_PAYMENT_SECRET` (compose `.env` ↔ `keycloak-smoke` aynı değer); rotasyon
elle senkron edilir (borç #37). TLS özel anahtarları `deploy/certs/` altında, **repoda yok**; `sync-desktop.sh`
bu dizini kopyalamaz.

**Bilinçli istisna (dev):** `infra/keycloak/realm-kirala.json` dört dev kullanıcının (`demo@`, `support@`, `admin@`, `vendor@` — P20-A)
**sabit ID**'lerini ve `kirala_dev` parolasını içerir (P15/#53). Amaç: DB sıfırlansa bile aynı `sub`'ların
üretilmesi (rezervasyon sahipliği) ve `keycloak-smoke` koşmadan girişin çalışması. Dosya **yalnız geliştirme**
içindir; üretim realm'i bu dosyadan gelmez ve bu parola hiçbir ortamda kullanılmaz. İstemci secret'ları,
TLS anahtarları ve `.env` değerleri bu istisnanın dışındadır — repoda durmaz.

### BFF oturum deposu (P16)
Tarayıcı yalnız opak `kirala.sid` çerezi taşır (32 rastgele bayt, HttpOnly/Secure/SameSite=Lax);
access/refresh/id token'ları **Redis**'te `bff:session:{sid}` altında tutulur. Sonuçlar:
token'lar tarayıcıya hiç inmez (XSS ile çalınacak cookie yok), logout oturumu anında siler (BFF üzerinden
token kullanılamaz), refresh Redis kilidiyle tek uçuştur (rotasyon çakışması yok). Sınırlar:
- Redis erişilebilen bir saldırgan oturum token'larını okuyabilir → Redis iç ağda, dışarıya publish edilmez;
  `requirepass` yok (dev). Üretimde TLS + parola/ACL gerekir.
- Oturum `sid`'i ele geçiren tarayıcı, çerez ömrü (≤1800 sn, kayan) boyunca oturumu kullanabilir; CSRF'e karşı
  Origin kontrolü korunur.
- Access token iptali hâlâ ≤300 sn (jti denylist yok — borç #45); BFF oturumu silinse de token kendi ömrünce
  geçerlidir.

## Geo-IP
Ham IP loglanmaz; yalnız ülke kodu işlenir. Dil IP'den türetilmez (ADR-0005).
