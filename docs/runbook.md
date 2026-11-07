# Runbook

## Ayağa kaldırma
```bash
cd deploy/compose
cp .env.example .env
docker compose -f compose.yaml --profile single up -d     # tek Postgres + uygulama servisleri

# Keycloak NOT: dev'de kalıcı DB yok (H2, volume yok). `docker compose up --force-recreate keycloak`
# realm'i yeniden içe aktarır → kullanıcı parolaları ve imza anahtarları yenilenir. Sonrasında:
#   1) KEYCLOAK_BOOKING_PAYMENT_SECRET=change_me_service \
#      KEYCLOAK_BOOKING_AVAILABILITY_SECRET=change_me_service KC_URL=http://10.200.0.2:8081 \
#      KC_ADMIN_PASSWORD=change_me ./scripts/keycloak-smoke.sh
#   2) booking'i yeniden başlat (JWKS/keşif önbelleği): docker compose --profile single up -d --force-recreate booking
# Kimlik adresleri: KC_HOSTNAME=http://10.200.0.2:8081 (tarayıcı), KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true
# (konteyner içi token/JWKS); BFF AUTH_KEYCLOAK_ISSUER dış adres, AUTH_TOKEN_URL/JWKS iç adres (INC-46/47).
# veya (uygulama servisleri henüz yalnız "single" topolojisinde)
docker compose -f compose.yaml -f compose.db-split.yaml --profile split up -d
```

Şema boşsa `MigrateOnStartup=true` ile migration uygulanır (yalnız yerel geliştirme; üretimde kapalı).

### P8-A: iç TLS sertifikaları (gRPC)
```bash
# Sertifikalar host'ta üretilir; repoya girmez (deploy/certs gitignore, sync dışı).
GRPC_CERT_PASSWORD='<parola>' ./scripts/gen-dev-certs.sh      # deploy/certs/{ca,availability}.{key,crt,pfx}
# .env içindeki GRPC_CERT_PASSWORD aynı olmalı (Availability PFX'i bundan yükler).
```
- `deploy/certs/availability.pfx` yoksa Availability **unhealthy** olur (Kestrel sertifika yükleyemez).
- Yenileme/rotasyon: aşağıdaki **P10** bölümüne bakın (`--status`, `--renew-before`). CA'yı da
  yenileyen `--force` yalnız **planlı CA rotasyonunda** kullanılır.
- Booking yalnız dev CA'ya güvenir; `Availability__Grpc__CaPath` yanlışsa çağrılar **503 `availability.unavailable`**
  olur ve insecure'e düşmez. Log: `availability.tls.ca_missing` / TLS el sıkışma hatası.
- Doğrulama: `booking-smoke` PASS; 8081'e cleartext gRPC yanıtsız kapanır; TLS'te kimliksiz istek `401`.

### Script uyarıları (P9)
- `sync-desktop.sh` `SSH_OPTS` boşsa `ssh config` modunu **uyararak** kullanır; bağlantı 255 ile biterse
  son satırda ipucu verir (`SSH_OPTS='-F /dev/null'`). Exit kodu rsync'in kodudur (otomasyon bozulmaz).
- `keycloak-smoke.sh` secret kaynağını satırda söyler: `(kaynak: env)` veya `(kaynak: compose.env)`.

### P8-B: Payment HTTP TLS
- `gen-dev-certs.sh` ayrıca `payment.crt/.key/.pfx` üretir (SAN `DNS:payment, DNS:localhost, IP:10.200.0.2`);
  `GRPC_CERT_PASSWORD` iki PFX için de aynı olmalı (`.env`).
- Payment 8080 **yalnız HTTPS**; `5083:8080` ve TCP healthcheck değişmez.
- `payment-smoke.sh` HTTPS'te `CA_FILE` **zorunlu**: `KC_ADMIN_PASSWORD=... CA_FILE=./deploy/certs/ca.crt
  BASE_URL=https://10.200.0.2:5083 ./scripts/payment-smoke.sh` (`ca.crt` public sertifikadır; laptop'a kopyalanabilir, repoya girmez).
- Doğrulama: `curl --cacert ca.crt https://10.200.0.2:5083/health` → 200; `curl http://...:5083/health` → **000**
  (TLS zorunlu). Yanlış CA verilirse Booking `503 payment.unavailable` + log `payment.tls.handshake_failed`.
- Override ile yanlış CA testi yaparken `/certs` salt-okunur olduğu için **altına** dosya bağlanamaz;
  ayrı mount noktası kullanın (ör. `/wrong-ca/ca.crt`) ve `Payment__CaPath`'ı ona çevirin.

### P10: sertifika rotasyonu (durum + eşikli yenileme)
Sunucu sertifikaları 397 gün (availability, payment, keycloak). Süre dolduğunda Availability/Payment
**healthy görünür** ama TLS el sıkışması başarısız olur (Booking tarafında 503); Keycloak 8443 ise
el sıkışmayı reddeder. P10 bunu görünür ve kademeli yapar:

```bash
# 1) Durum (salt okunur; CN, notAfter, kalan gün). GRPC_CERT_PASSWORD gerekir: PFX'ler bu parolayla doğrulanır.
GRPC_CERT_PASSWORD='<.env değeri>' ./scripts/gen-dev-certs.sh --status

# 2) Eşikli yenileme: yalnız kalan günü <= 30 (varsayılan) olan SUNUCU setleri yenilenir; CA'ya dokunulmaz.
GRPC_CERT_PASSWORD='<.env değeri>' ./scripts/gen-dev-certs.sh --renew-before 30

# 3) Çıktının son satırındaki restart (Kestrel PFX'i / Keycloak PEM'i açılışta yükler):
docker compose -f deploy/compose/compose.yaml --profile single up -d --force-recreate <yenilenen setler>
```

- Yenileme yoksa `yenileme gerekmiyor (eşik: N gün)` der, hiçbir dosyaya dokunmaz (idempotent), çıkış 0.
  `--renew-before 0` yalnız süresi geçmişleri yeniler; tam eşik (`<=`) yenilenir.
- CA'nın kalan günü de eşiğin altındaysa `UYARI ... --force` yazar; CA'yı **kendiliğinden yenilemez**.
  Planlı CA rotasyonu: `--force` (CA + üç set) →
  `up -d --force-recreate booking payment availability keycloak web`
  (Booking/Payment/Availability `/certs/ca.crt`'yi, web `NODE_EXTRA_CA_CERTS`'i, Keycloak PEM'i yeniden okur).
  CA süresi **dolmuşsa** `--renew-before` yalnız uyarır; yenilenen zincir geçersiz olacağı için mutlaka
  `--force` kullanın.
- Doğrulama: `payment` için `echo | openssl s_client -connect 10.200.0.2:5083 -CAfile deploy/certs/ca.crt
  2>/dev/null | openssl x509 -noout -serial` → `deploy/certs/payment.crt` serial'i ile aynı olmalı
  (10.200.0.2 IP SAN'ında).
  `availability` host'a yayınlanmadığı için yalnız ağ içinden doğrulanır:
  `docker exec kirala-availability-1 sh -c 'echo | openssl s_client -connect availability:8081 -servername availability -CAfile /certs/ca.crt 2>/dev/null | openssl x509 -noout -serial'`;
  ya da `booking-smoke` PASS.
- `--status` dört satır yazar (CA + availability + payment + keycloak); eksik dosyada `yok/eksik`,
  bozukta `bozuk`; her durumda çıkış 0 (bilgilendirici).
- Dev/test seam'leri (üretimde kullanılmaz): `CERTS_DIR` (varsayılan `deploy/certs`), `CERT_DAYS`
  (varsayılan 397; **açıkça verilirse CA da** o günle üretilir — varsayılanda CA 3650).
- Sınır: set dosya dosya `mv` ile taşınır (her dosya atomik, setin tamamı tek işlem değil); süreç tam ortada
  ölürse key/crt eşleşmeyebilir — o durumda `--force` ile yeniden üretin.

### P11: oturum/token iptali (ömür + refresh rotasyonu)
`infra/keycloak/realm-kirala.json` explicit değerler: `accessTokenLifespan=300`, `accessCodeLifespan=60`,
`revokeRefreshToken=true`, `refreshTokenMaxReuse=0`, `ssoSessionIdleTimeout=1800`, `ssoSessionMaxLifespan=36000`.
Bu dosya `keycloak-smoke.sh` tarafından `PUT /admin/realms/kirala` ile uygulanır (ek araç yok):

```bash
KC_URL=https://10.200.0.2:8443 KC_ADMIN_PASSWORD=change_me CA_FILE=deploy/certs/ca.crt ./scripts/keycloak-smoke.sh
```

- **Rotasyon:** her refresh yeni refresh token üretir; eskisi geçersizdir. Eski token yeniden kullanılırsa
  token endpoint **400 `invalid_grant`** döner ve Keycloak oturumu iptal eder (yenilenen token da ölür).
  Bu yüzden BFF `proxy.ts` **tek uçuş** kullanır: aynı refresh tokenla paralel 401'ler tek grant paylaşır
  (`SHA-256` anahtarlı in-memory Map). Tek uçuş kaldırılırsa `auth-smoke` AC-5 **kırmızı** verir (kanıtlanmış).
- **Logout:** `end_session` + üç çerez silme; o oturumun refresh token'ı anında geçersizleşir (canlı kanıt:
  logout sonrası refresh → 400 `invalid_grant`).
- **Kalan pencere:** logout sonrası access token **≤300 sn** daha kabul edilir (stateless JWT; jti denylist yok — borç #45).
- **Geçiş notu:** realm ayarları mevcut oturumları etkiler; dev'de bir kez yeniden login gerekebilir.
- **Doğrulama:** `scripts/auth-smoke.sh` P11 adımları (realm GET, `exp-iat=300`, rotasyon replay, logout-sonrası
  refresh, iki paralel istek → 201/201 + tek yeni rt çerezi) ve `keycloak-smoke.sh` PASS.

### P12-A: Keycloak HTTPS + iç JWKS güveni
Keycloak artık **HTTPS 8443**'te (dev CA ile imzalı PEM); 8081 yalnız konteyner içi backchannel/health için
açık, **host'a yayınlanmaz**. `iss`, login formu ve tarayıcı yönlendirmeleri `https://10.200.0.2:8443` kullanır.
Sertifika üçüncü set olarak `gen-dev-certs.sh` ile üretilir (`keycloak.key/crt`, SAN `keycloak`, `localhost`,
`10.200.0.2`; PFX yok):

```bash
GRPC_CERT_PASSWORD='<.env değeri>' ./scripts/gen-dev-certs.sh --status   # CA + availability + payment + keycloak
GRPC_CERT_PASSWORD='<.env değeri>' ./scripts/gen-dev-certs.sh            # eksik keycloak setini üretir
```

- Booking/Payment/Availability JWT doğrulaması JWKS'i **https://keycloak:8443** + yalnız dev CA
  (`Auth__CaPath=/certs/ca.crt`) üzerinden yapar; CA yok/yanlışsa doğrulama başarısız olur, insecure'e düşmez
  (log: `auth.tls.ca_missing|ca_invalid|handshake_failed`).
- BFF iç token/JWKS çağrıları `https://keycloak:8443`; web `NODE_EXTRA_CA_CERTS=/certs/ca.crt` okur.
  Tarayıcı 8443'e gider; sertifika dev CA ile imzalı olduğu için tarayıcıda **CA'ya güven** (veya bir kez uyarıyı geç).
- Smoke'lar CA ister: `CA_FILE=deploy/certs/ca.crt` (`-k` yok):
  `keycloak-smoke`, `auth-smoke`, `booking-smoke`, `payment-smoke`.
- **Health sapması (Keycloak 26.0):** HTTPS açıkken management arayüzü de HTTPS 9000'e döner; imajda
  curl/openssl yok. Bu yüzden `KC_LEGACY_OBSERVABILITY_INTERFACE=true` + healthcheck `127.0.0.1:8081/health/ready`.
  Keycloak 26.6+ ile `KC_HTTP_MANAGEMENT_SCHEME=http` ve legacy bayrak kaldırılmalı (borç #48).
- **P12-B tamamlandı:** nginx :443 + `AUTH_URL` https + redirect URI'lar + `Secure` çerez (aşağıda).
  Servis-token endpoint'i hâlâ `http://keycloak:8081` (iç ağ; borç #49); Keycloak health legacy bayrağı (borç #48).

### P12-B: tarayıcı edge TLS (nginx :443)
Tarayıcı artık **https://10.200.0.2** (443). nginx TLS'i sonlandırır (TLS1.2/1.3, `web.crt/web.key`); web
konteyneri iç ağda HTTP kalır. `http://10.200.0.2:8080` yalnız `/healthz` 200 döner, diğer yollar **301** https.

```bash
GRPC_CERT_PASSWORD='<.env değeri>' ./scripts/gen-dev-certs.sh --status   # CA + availability + payment + keycloak + web
GRPC_CERT_PASSWORD='<.env değeri>' ./scripts/gen-dev-certs.sh            # eksik web setini üretir
docker compose -f deploy/compose/compose.yaml --profile single up -d --force-recreate nginx web
```

- `AUTH_URL=https://10.200.0.2`; BFF `cookieSecure` şemadan türediği için çerezler `Secure` olur.
  Keycloak `kirala-web` redirect URI'ları ve `post.logout.redirect.uris` https içerir.
- **Tarayıcı:** dev CA'ya güvenin (yoksa sertifika uyarısı). Eski `:8080` yer imleri tek 301 ile https'e geçer;
  `Secure` çerez http üzerinden gönderilmez (normal).
- Smoke'lar https web + CA ister: `CA_FILE=deploy/certs/ca.crt WEB_URL=https://10.200.0.2
  BOOKING_URL=http://10.200.0.2:5082 KC_ADMIN_PASSWORD=change_me ./scripts/auth-smoke.sh`;
  `keycloak-smoke`/`booking-smoke`/`payment-smoke` P12-A komutlarıyla PASS.
- HSTS **yok** (dev; IP + özel CA). Yeni Keycloak istemci alanları için `keycloak-smoke` artık
  `kirala-web`'i JSON'dan senkronlar (INC-52); başka istemci alanları değişirse GET ile doğrulayın.
- Hata ayıklama: `curl -I --cacert deploy/certs/ca.crt https://10.200.0.2/` → 307 `/en`; `http://…:8080/`
  → 301; nginx loglarında TLS/izin hatası yok.
- **Başlık tamponu (INC-55):** BFF callback'i üç büyük çerez (`kirala.at/id/rt`) yazdığı için yanıt
  başlığı ~4 KB'ı bulur; nginx'in varsayılan `proxy_buffer_size` değeri 4k olduğundan bazı kullanıcılarda
  giriş **502** dönüyordu. `infra/nginx/nginx.conf` içinde `proxy_buffer_size 16k`, `proxy_buffers 8 16k`,
  `large_client_header_buffers 4 16k` ayarlı; konfig değişince `docker compose ... restart nginx` yeter
  (Keycloak'a dokunmaz). Kalıcı çözüm borç #55 (token'ları çerezde taşıma tasarımı).

### P13: iç hatlarda mTLS
Booking → Availability (gRPC 8081) ve Booking → Payment (HTTPS 8080) artık **istemci sertifikası** ister.
`gen-dev-certs.sh` altıncı set olarak `booking-client.key/.crt/.pfx` üretir (EKU `clientAuth`, CN `booking`,
SAN yok; PFX parolası `GRPC_CERT_PASSWORD`):

```bash
GRPC_CERT_PASSWORD='<.env değeri>' ./scripts/gen-dev-certs.sh --status   # CA + 4 sunucu + booking-client
GRPC_CERT_PASSWORD='<.env değeri>' ./scripts/gen-dev-certs.sh            # eksik booking-client setini üretir
```

- Compose: availability/payment `Mtls__Enabled=true`, `Mtls__CaPath=/certs/ca.crt`; booking
  `Mtls__ClientCertPath=/certs/booking-client.pfx`, `Mtls__ClientCertPassword=${GRPC_CERT_PASSWORD}`.
  Sertifika/CA yok/yanlışsa el sıkışma reddedilir (fail-closed); Booking çağrısı mevcut
  `availability.unavailable` / `payment.unavailable` (503) eşlemesine düşer.
- **JWT korunur:** mTLS taşıma katmanıdır; tokensız istek yine 401, yanlış `aud`/rol 403.
- **Doğrulama:** `payment-smoke` istemci sertifikası sunar (`CLIENT_CERT`/`CLIENT_KEY`, varsayılan
  `deploy/certs/booking-client.crt/.key`); `booking-smoke` Booking üzerinden iki hattı da kanıtlar.
  Negatif (sertifikasız):
  `curl --cacert deploy/certs/ca.crt https://10.200.0.2:5083/health` → **000/exit 56**;
  `--cert booking-client.crt --key booking-client.key` → **200**.
- `Mtls:Enabled` **yoksa** (test host'ları, laptop dev) eski davranış birebir korunur; testler etkilenmez.
- Sınır: Availability istemci sertifikası yalnız `Mtls__ClientCertPath` env'inden okunur (borç #52);
  Keycloak mTLS kapsam dışı (borç #51). CA rotasyonu (`--force`) sonrası booking+sunucular restart edilir.

> **İmaj derleme (INC-27/28):** Docker Desktop köprü ağında dış DNS yok; `docker compose build`
> BuildKit entitlement istediği için çalışmaz. İmajları host ağıyla derleyip etiketleyin:
> ```bash
> docker build --network=host -f src/Services/Catalog/Catalog.Api/Dockerfile  -t kirala-catalog      .
> docker build --network=host -f src/Services/Availability/Availability.Api/Dockerfile -t kirala-availability .
> docker build --network=host -f src/Services/Booking/Booking.Api/Dockerfile -t kirala-booking .
> docker build --network=host -f src/Services/Payment/Payment.Api/Dockerfile -t kirala-payment .
> docker build --network=host -f frontend/Dockerfile -t kirala-web frontend
> ```
> Sonra `docker compose ... up -d` hazır imajları kullanır.

### P14: rezervasyonlarım sayfası
`https://10.200.0.2/<dil>/bookings` (tr/de/en/ru) — oturum açıkken kullanıcının **kendi** rezervasyonları
yeniden eskiye listelenir; header'da "Bookings/Rezervasyonlarım" bağlantısı görünür.

- Uç: `GET /api/bookings` `Authorization: Bearer <user token>` (politika `Customer`).
  `limit` yoksa **50**; `1…100` dışı ya da sayı olmayan değer **400 `request.invalid`** (sessiz kırpma yok).
  Satırlar `BookingResponse`: `id, status, itemId, market, currency, period{start,end}, total{amount,currency}`;
  `customerId/holdId/paymentReference` gibi iç alanlar dönmez. Sıra: `createdAt desc, id desc`.
- Sayfa **BFF GET ucu kullanmaz**: sunucu bileşeni `kirala.at` çerezini Bearer olarak Booking'e doğrudan gönderir
  (`BOOKING_API_URL`). Oturum yoksa giriş bağlantısı (`returnTo=/<dil>/bookings`), access token süresi dolmuşsa
  "oturum süresi doldu" paneli (yeniden giriş), diğer hatalarda hata paneli + "tekrar dene".
- Ürün adı Catalog'dan `market+itemId` başına **tek** çağrıyla alınır; Catalog hatasında yer tutucu gösterilir (sayfa düşmez).
- **İptal:** yalnız `PendingPayment`/`Confirmed` satırlarda düğme; mevcut BFF `POST /api/bookings/{id}/cancel`
  (Origin/CSRF + refresh orada) → başarıda `router.refresh()`; satır `Cancelled` olur, düğme kaybolur.
- Demo giriş: `demo@kirala.test` / `kirala_dev` (`support@…` müşteri değil → liste 403).
- Ekran görüntüleri (canlı sayfa, headless Firefox): `docs/screenshots.md` — oturumlu/boş/Türkçe/oturumsuz.

Elle doğrulama:
```bash
# token (kirala-smoke istemcisi, direct grant)
TOKEN=$(curl -s --cacert deploy/certs/ca.crt -X POST https://10.200.0.2:8443/realms/kirala/protocol/openid-connect/token \
  -d client_id=kirala-smoke -d client_secret="$SMOKE_SECRET" \
  -d username=demo@kirala.test -d password=kirala_dev -d grant_type=password | jq -r .access_token)
curl -s -H "Authorization: Bearer $TOKEN" http://10.200.0.2:5082/api/bookings | jq          # 200 + dizi
curl -s -o /dev/null -w '%{http_code}\n' http://10.200.0.2:5082/api/bookings               # 401 (tokensız)
curl -s -o /dev/null -w '%{http_code}\n' -H "Authorization: Bearer $TOKEN" \
  'http://10.200.0.2:5082/api/bookings?limit=101'                                          # 400
```

### P15: Keycloak kalıcılığı (Postgres deposu)

Keycloak verisi artık **Postgres**'te: `KC_DB=postgres`, `KC_DB_URL=jdbc:postgresql://postgres:5432/keycloak`,
rol/DB `keycloak` / `keycloak_dev` (bkz. `infra/postgres/init-single.sql`). Eski davranış — container yeniden
oluşturulunca gömülü dev-file H2 deposunun sıfırlanması — bitti (INC-54 / borç #53).

```bash
cd deploy/compose
docker compose -f compose.yaml --profile single up -d --force-recreate keycloak   # artık zararsız
docker compose -f compose.yaml --profile single logs --tail 20 keycloak | grep -i import
#   beklenen: "Realm 'kirala' already exists. Import skipped"

# kalıcılık doğrulaması (ID'ler sabit mi + demo listesi)
CA_FILE=certs/ca.crt KC_ADMIN_PASSWORD=change_me ./scripts/keycloak-persistence-check.sh
CA_FILE=certs/ca.crt KC_ADMIN_PASSWORD=change_me EXPECTED_BOOKINGS=7 ./scripts/keycloak-persistence-check.sh
```

- `realm-kirala.json` üç dev kullanıcıyı **sabit `id`** ve `kirala_dev` parolasıyla tanımlar
  (`demo@` `e7d94632-…`, `support@` `b426c399-…`, `admin@` `2ae8bdbf-…`). Böylece DB sıfırlansa bile
  aynı `sub`'lar üretilir; rezervasyon sahipliği korunur. **Dev-only**: dosya üretimde kullanılmaz,
  parola repoda bilinçli duruyor (`docs/security.md`).
- **JSON'a yorum alanı eklemeyin** (`_comment` vb.): Keycloak `RealmRepresentation` bilinmeyen alanı
  reddeder ve `--import-realm` çöker (INC-56). Uyarılar bu runbook'ta ve `docs/security.md`'de tutulur.
- İstemci secret'ları JSON'da yoktur; `keycloak-smoke.sh` `.env`'den okur/senkronlar (P9/#37).
  Bu yüzden **yalnız** DB tamamen sıfırlanırsa (`down -v` veya elle `DROP DATABASE`) bir kez
  `keycloak-smoke.sh` gerekir; container recreate/down-up'ta gerekmez.

**DB sıfırlama (realm'i JSON'dan yeniden kurma):**
```bash
docker compose -f compose.yaml --profile single stop keycloak
docker exec kirala-postgres-1 psql -U kirala -d postgres -c 'DROP DATABASE keycloak'
docker exec kirala-postgres-1 psql -U kirala -d postgres -c 'CREATE DATABASE keycloak OWNER keycloak'
docker compose -f compose.yaml --profile single up -d keycloak
# ilk açılış: Liquibase 148 change-set + realm import; healthcheck start_period 60s
./scripts/keycloak-smoke.sh        # istemci secret'larını .env ile eşitle
```
- **İlk istek 401 (INC-57):** imza anahtarları yenilendiği için servislerin JWKS önbelleği bayat olabilir;
  aynı isteği tekrarlamak ya da `docker compose restart booking payment availability` yeterlidir.
- `down -v` **Postgres volume'ünü siler** (tüm rezervasyonlar + Keycloak). `init-single.sql` yeniden çalışır;
  istemci secret'ları yeniden üretilir → `keycloak-smoke` + `gen-dev-certs.sh --status` kontrolü önerilir.

### P16: BFF oturum deposu (Redis, opak `sid`)

BFF artık token'ları **tarayıcıya vermiyor**: login sonrası tek `kirala.sid` çerezi (43 karakter, opak,
≤100 bayt) yazılır; access/refresh/id token'ları Redis'te `bff:session:{sid}` anahtarında tutulur
(TTL = Keycloak `refresh_expires_in`, varsayılan 1800 sn, kalan süre yarıya inince kayan tazeleme).

```bash
cd deploy/compose
docker compose -f compose.yaml --profile single up -d redis web     # REDIS_URL web'e enjekte edilir
docker exec kirala-redis-1 redis-cli --scan --pattern 'bff:*'       # oturum anahtarları (değer basma!)
```

- **Refresh tek uçuşu:** `SET bff:refresh-lock:{sid} 1 NX PX 5000`. Kazanan grant'i yapar, kaybedenler
  ≤3 sn yeni access token'ı bekler. Keycloak `maxReuse=0` olduğu için çift grant ikinciyi öldürürdü;
  kilit bunu engeller (borç #46 çok örnekli web için de kapandı).
- **Logout:** oturum anahtarı silinir + `end_session` (id_token_hint Redis'ten). Aynı `sid` sonrası **401**.
  Access token'ın kendisi ≤300 sn geçerli kalır (bilinen sınır, borç #45).
- **Redis kesintisi (fail-closed):** `/api/bookings` → **503 `auth.unavailable`**; sayfa 200 + hata paneli +
  "Try again" (header "Sign in" gösterir). Redis dönünce **yeniden giriş** gerekir.
- **Eski çerezler:** `kirala.at/rt/id` görülürse silinir, oturum yok sayılır → P16 dağıtımından sonra herkes
  **bir kez** yeniden giriş yapar (bilinçli; sessiz downgrade yok).
- **Smoke:** auth-smoke AC-4/AC-5 için Redis'e erişir; `REDIS_CLI` verin veya smoke'u desktop'ta koşun
  (Docker 29'da `docker exec -T` yok; `-T` kullanmayın):
  ```bash
  # laptop'tan desktop'taki stack'e karşı:
  REDIS_CLI='ssh -F /dev/null umit@10.200.0.2 docker -c default exec kirala-redis-1 redis-cli' \
  WEB_URL=https://10.200.0.2 KC_URL=https://10.200.0.2:8443 KC_ADMIN_PASSWORD=change_me \
  CA_FILE=deploy/certs/ca.crt ./scripts/auth-smoke.sh
  # NOT: JSON değer yazan adımlar (atExp yaşlandırma) ssh üzerinden bozulabilir; güvenilir yol
  # smoke'u desktop'ta ~/kirala içinde koşmak: REDIS_CLI="docker -c default exec kirala-redis-1 redis-cli"
  # Redis kapalı senaryosu: docker stop kirala-redis-1 && REDIS_DOWN=1 ... ./scripts/auth-smoke.sh
  ```
- Yan etki: Redis flush/restart tüm BFF oturumlarını düşürür (kullanıcı yeniden giriş yapar); AOF açık.

### P17: kısmi iade (Payment)

İade artık **kalan bakiye** üzerinden çalışır: `payments.refunded_amount` kümülatif iadeyi tutar,
durum `Captured → PartiallyRefunded → Refunded`. `POST /api/payments/{id}/refund` gövdesinde `amount`
**opsiyonel**: boş → kalan bakiye; `<= 0` → **400 `amount.invalid`**; kalanı aşan tutar →
**409 `refund.exceeds_amount`**; yanlış durumda iade → 409 `payment.invalid_transition`.

```bash
# servis token'ı (booking-payment) + istemci sertifikası; Payment mTLS ister
curl --cacert deploy/certs/ca.crt --cert deploy/certs/booking-client.crt --key deploy/certs/booking-client.key \
  -X POST https://10.200.0.2:5083/api/payments/<paymentId>/refund \
  -H "Authorization: Bearer <service-token>" -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $(uuidgen)" -d '{"amount":10.00,"reason":"other"}'
# tutarsız iade → kalan bakiye:  -d '{"reason":"customer_cancelled"}'
```

- **Idempotency:** aynı anahtar aynı iadeyi döndürür (çift düşmez); aynı anahtar farklı tutarla →
  409 `idempotency.conflict`.
- **Yarış:** iki paralel iade toplamı `Amount`'ı aşamaz; kaybeden 409 alır (koşullu güncelleme).
- **Sağlayıcı hatası:** hiçbir durum değişmez (503 `payment.unavailable`); aynı anahtarla tekrar denenebilir.
- **Olay:** `payment.refunded` v1 payload'ı `amount` (+ bu iade), `refundedAmount` (kümülatif),
  `remainingAmount` (kalan) taşır — hepsi `{amount,currency}`.
- **Booking etkisi:** Booking tutar göndermez → kalan bakiye = tam iade; `booking-smoke` bunu doğrular.
- **Smoke:** `KC_ADMIN_PASSWORD=change_me CA_FILE=deploy/certs/ca.crt ./scripts/payment-smoke.sh`
  (kısmi → kalan → replay → 409 akışı).

### P18: dayanıklı iade kuyruğu (Booking)

İptal edilen onaylı rezervasyonun iade niyeti artık **kalıcı**: `booking` DB'sinde `refund_requests`
satırı (`pending`) iptal commit'iyle **aynı transaction'da** yazılır. Senkron iade başarılıysa satır `done`
olur; hata/çökme olursa `pending` kalır ve **RefundReaper** aynı idempotency anahtarıyla tamamlar
(çift iade imkânsız — Payment anahtarı deterministik: `PaymentIdempotency.Refund(bookingId)`).

```bash
# kuyruk durumu
docker exec kirala-postgres-1 psql -U kirala -d booking -c \
  "select status, attempts, last_error, count(*) from refund_requests group by 1,2,3"
# bekleyen/başarısız iadeler (dikkat: failed otomatik denenmez)
docker exec kirala-postgres-1 psql -U kirala -d booking -c \
  "select booking_id, status, attempts, last_error, next_attempt_at from refund_requests where status<>'done' order by updated_at"
# reaper ayarları (env ile ezilir)
#   Refunds__Reaper__Enabled=true  IntervalSeconds=60  BatchSize=20
#   MaxAttempts=10  BaseDelaySeconds=30  MaxDelaySeconds=3600
```

- **Akış:** `Confirmed` + `payment_reference` iptali → satır `pending` → senkron iade: 200 →
  `done`; 409 `payment.invalid_transition` → `done` (para zaten iade edilmiş); diğer hata →
  `pending` (`attempts=0`, `last_error`, `next_attempt_at=now`) ve iptal yanıtı **502
  `payment.refund_failed`** (booking yine de `Cancelled`).
- **Reaper:** her turda `pending` + `next_attempt_at <= now` satırları işler; başarısızlıkta
  `attempts++` ve `next_attempt_at = now + min(2^attempts × base, cap)`; `attempts >= MaxAttempts` →
  `failed` + `refund.queue_exhausted` log. `failed` satırlar **elle** incelenir (otomatik denenmez).
- **Loglar:** `refund.completed ... attempts=N via=refund`, `refund.reaper.round count=N`,
  `refund.queue_exhausted ...`.
- **Canlı doğrulama (örnek):** Payment'ı durdur → rezervasyonu iptal et (502 + `pending`) → Payment'ı
  başlat → ≤60 sn içinde satır `done`, Payment'ta `refunded`; `refund_requests`'te booking başına tek satır.
- **PendingPayment iptali:** ödeme yok → kuyruk satırı **yok** (iade de yok).
- **Testler:** `tests/Booking.Tests/RefundQueueTests.cs` (AC-1…AC-5); canlı `booking-smoke` iptal+iade
  yolunu kapsar.

### P20-A: satıcı ürün yönetimi (Catalog + `/[locale]/seller`)

Satıcı (`vendor` rolü) yalnız **kendi** ürünlerini oluşturur/güncelller/kaldırır. Ürün satırı silinmez:
`items.deleted_at` dolar (**soft delete**), public liste/detay ve arama dokümanı düşer; geçmiş
rezervasyonlar `itemId`'ye atıf yapmaya devam eder. Silme ayrı bir sözleşme olayı yayınlar:
`item.deleted` v1 (tüketici Search).

```bash
# satıcı rolü/kullanıcısı (idempotent): rol yoksa oluşturur, JSON'daki kullanıcıyı kurar
CA_FILE=deploy/certs/ca.crt KC_ADMIN_PASSWORD=change_me ./scripts/keycloak-smoke.sh

# canlı satıcı akışı: 401 → 403 → 201 → 200 → 204 → public 404 → BFF 401 → tekrar 404
CA_FILE=deploy/certs/ca.crt KC_ADMIN_PASSWORD=change_me ./scripts/seller-smoke.sh

# sabit kullanıcı ID'leri (vendor dahil 4/4) + demo rezervasyon sayısı
CA_FILE=deploy/certs/ca.crt KC_ADMIN_PASSWORD=change_me ./scripts/keycloak-persistence-check.sh
```

- **Demo satıcı:** `vendor@kirala.test` / `kirala_dev`, sabit id `aaaaaaaa-0000-0000-0000-000000000001`
  = DE seed ürünlerinin `vendor_id`'si (D-P25-1). Panelde **DE pazarı** seçiliyken 9 seed ürün görünür;
  varsayılan pazar US olduğu için ilk açılışta liste boş görünebilir (üstten Almanya'ya geçin).
- **Yetki:** Catalog'da yalnız `/api/vendor/*` JWT ister (`vendor`); public `GET /api/items*` anonimdir.
  `customer` token'ı vendor ucunda **403 `auth.forbidden`**, tokensız **401 `auth.unauthenticated`**.
  Sahiplik ihlali (başka satıcının/yok/silinmiş ürün) **404 `item.not_found`** — varlık sızdırılmaz.
- **Para birimi pazarındır:** US `USD`, DE `EUR`, TR `TRY`, RU `RUB`; farklı `currency` →
  **400 `currency.mismatch`**. Aralık `0.01`–`1.000.000,00`, en fazla 2 ondalık; başlık 3–120 karakter.
- **Olay akışı:** oluşturma/güncelleme → `item.upserted`; silme → `item.deleted` — ikisi de ürünle
  **aynı transaction'da** outbox'a yazılır. Search kuyruğu artık `item.*` binding'i dinler ve zarfın
  `type` alanına göre dağıtır (`ItemEventDispatcher`); bilinmeyen tip DLQ'ya gider.
- **BFF:** `/[locale]/seller` sayfası sunucudan Catalog'u çağırır; mutasyonlar `/api/seller/items`
  üzerinden gider (opak `sid` → Redis oturumu → `Bearer`). Durum değiştiren isteklerde `Origin`
  zorunlu (**403 `auth.csrf`**); Catalog 401 → oturum silinir + 401; Redis yoksa **503**.
- **Doğrulama sorguları:**
  ```bash
  # silinen ürün satırı duruyor mu, public listeden düştü mü?
  docker exec kirala-postgres-1 psql -U kirala -d catalog -c \
    "select id, title, deleted_at from items where deleted_at is not null order by deleted_at desc limit 5"
  # arama indeksi tutarlı mı? (silinen ürün dokümanı yok)
  docker exec kirala-mongo-1 mongosh kirala_search --quiet --eval 'db.items.countDocuments({})'
  ```
- **Bilinen sınır:** çok gecikmiş eski bir `item.upserted` delete'ten **sonra** işlenirse doküman
  yeniden eklenebilir (tombstone yok; borç #56). Outbox sırası bunu pratikte engeller.

### P20-B: Settlement — komisyon ve satıcı defteri

Onaylanan her rezervasyon (`booking.confirmed`) için brüt satış, **pazar bazlı komisyon** (varsayılan
%15) ve satıcıya kalan net tutar **append-only** deftere yazılır; `payment.refunded` geldiğinde
komisyon orantılı olarak ters kaydedilir. Defter satırı silinmez/güncellenmez; düzeltme yeni satırdır.
Servis kendi `settlement` DB'sine yazar, başka servisin DB'sine dokunmaz; `payment.captured` **tüketilmez**
(çifte sayım olmasın diye).

```bash
# canlı DB (taze volume'da init-single.sql yapar; mevcut ortamda elle):
docker exec kirala-postgres-1 psql -U kirala -d postgres \
  -c "CREATE ROLE settlement LOGIN PASSWORD 'settlement_dev'" \
  -c "CREATE DATABASE settlement OWNER settlement"

# servisi getir (imaj desktop'ta derlenir; --network=host, INC-27/28)
docker compose -f deploy/compose/compose.yaml --profile single up -d --no-deps settlement

# uçtan uca: booking 201 → satış satırı → iptal → ters kayıt → 401/403
CA_FILE=deploy/certs/ca.crt KC_ADMIN_PASSWORD=change_me ./scripts/settlement-smoke.sh
```

- **Komisyon ayarı:** `Settlement__CommissionRates__{US|DE|TR|RU}` (0 ≤ oran < 1; geçersizse host açılmaz).
  Oran satış anında `bookings.commission_rate` alanına **snapshot**'lanır; sonradan config değişse
  geçmiş satırlar değişmez. Ters kayıt da snapshot oranını kullanır.
- **Yuvarlama:** `commission = Round(gross × oran, 2, AwayFromZero)`; iadede
  `reversal = min(Round(iade × oran, 2), kalan komisyon)`. Tam iadede komisyonun tamamı döner.
- **Kuyruk:** `settlement.events` (binding: `booking.confirmed`, `payment.refunded`), DLQ
  `settlement.events.dlq`. Aynı `eventId` tek satır üretir (inbox + `source_event_id` unique).
- **Admin uçları** (yalnız `admin` rolü):
  ```bash
  # satıcı özeti (para birimi başına)
  curl -s http://10.200.0.2:5087/api/settlement/sellers/aaaaaaaa-0000-0000-0000-000000000001/summary \
    -H "Authorization: Bearer $ADMIN_TOKEN" | jq .
  # defter (sayfalı, isteğe bağlı currency)
  curl -s "http://10.200.0.2:5087/api/settlement/sellers/aaaaaaaa-0000-0000-0000-000000000001/ledger?pageSize=50&currency=EUR" \
    -H "Authorization: Bearer $ADMIN_TOKEN" | jq .
  # tek rezervasyonun satış + ters kayıt satırları
  curl -s http://10.200.0.2:5087/api/settlement/bookings/<bookingId> \
    -H "Authorization: Bearer $ADMIN_TOKEN" | jq .
  ```
- **Doğrulama sorguları:**
  ```bash
  docker exec kirala-postgres-1 psql -U kirala -d settlement -c \
    "select kind, count(*), sum(gross), sum(commission), sum(vendor_amount) from ledger_entries group by kind"
  # bütünlük: satır başına gross - commission - vendor_amount = 0
  docker exec kirala-postgres-1 psql -U kirala -d settlement -c \
    "select sum(gross - commission - vendor_amount) as drift from ledger_entries"
  # kuyrukta işlenemeyen olay var mı?
  docker exec kirala-rabbitmq-1 rabbitmqctl list_queues name messages | grep settlement
  ```
- **Beklenen:** satışta `gross=total`, `commission=round(total×0.15,2)`, `vendor_amount=gross−commission`;
  iadede üçü de negatif. `drift` her zaman **0.00**.
- **Satıcıya açık özet/payout yok:** B dilimi yalnız admin; P20-C satıcı panelinde hakediş ve
  payout talebini ekleyecek.

## Sağlık
```bash
docker compose -f compose.yaml ps                       # tümü "healthy" olmalı
curl -s localhost:8080/healthz                          # nginx
curl -s localhost:8081/realms/kirala | head -c 80       # keycloak realm
```
Servis uçları yalnız iç ağda (`catalog:8080`, `availability:8080` HTTP + `availability:8081` gRPC,
`booking:8080`, `payment:8080`, `web:3000`); dışarıya nginx (8080), Keycloak (8081), booking (5082) ve payment (5083, smoke için) açılır.

> **gRPC/h2c (INC-30):** TLS'siz HTTP/2 ayrı uç nokta ister (ALPN yok). Availability 8080'de HTTP/1.1
> (health), 8081'de h2c (gRPC) dinler; uç noktalar `Kestrel__Endpoints__*` ile compose'da tanımlı.

## Catalog olayları (P4-A)
Catalog açılışta seed'i çalıştırır (`CatalogSeed__Enabled=true`) ve eksik ürün/olayları **tek transaction'da**
yazar; outbox yayıncısı `item.upserted` olaylarını `kirala.events`'e gönderir (`Outbox__Enabled=true`).

Canlı doğrulama (geçici kuyrukla, üretim dışı):
```bash
curl -s -u kirala:$PASS -X PUT  "http://10.200.0.2:15672/api/queues/%2F/verify-item-upserted" \
     -H 'Content-Type: application/json' -d '{"durable":true}'
curl -s -u kirala:$PASS -X POST "http://10.200.0.2:15672/api/bindings/%2F/e/kirala.events/q/verify-item-upserted" \
     -H 'Content-Type: application/json' -d '{"routing_key":"item.upserted"}'
# catalog'u yeniden başlat → 36 olay yayınlanır
curl -s -u kirala:$PASS "http://10.200.0.2:15672/api/queues/%2F/verify-item-upserted" | jq .messages
curl -s -u kirala:$PASS -X DELETE "http://10.200.0.2:15672/api/queues/%2F/verify-item-upserted"
```
Beklenen: `outbox` satırlarının tamamında `published_at` dolu, kuyrukta 36 mesaj, zarf
`type=item.upserted|producer=catalog|schemaVersion=1` ve `occurredAt` (üretim anı) ≠ `payload.updatedAt` (seed).

## Search servisi (P4-B)
```bash
docker compose -f deploy/compose/compose.yaml --profile single up -d --no-build search
curl -s localhost:5086/health        # {"status":"ok"}
```
- Read model Mongo'da (`kirala_search.items` / `inbox`); açılışta `items` boşsa Catalog REST'ten backfill
  (`Search__BackfillOnStartup=true`). Tarihler **BSON date**, para **Decimal128**.
- Tüketici `search.item-upserted` kuyruğuna bağlı; 3 başarısız denemeden sonra mesaj `search.item-upserted.dlq`'ya gider.
- DLQ'yu geri oynatma (yalnız Development): `curl -X POST localhost:5086/api/search/admin/replay-dlq`.

Arama smoke (P4-C):
```bash
BASE_URL=http://localhost:5086 ./scripts/search-smoke.sh   # veya 10.200.0.2:5086
```
Beklenen: `health 200 → DE indeksi ≥1 → q=kamera 1 sonuç → q=kamera (US) 0 → q= pazarın tümü →
page=0 400 request.invalid → X-Market: GB 400 market.invalid → DE detay 200 → US detay 404`.
Arama: `curl -H 'X-Market: DE' 'localhost:5086/api/search/items?q=kamera'`.
- Bozuk mesajı geri oynatmak onu yine DLQ'ya düşürür (bu doğru davranış); kalıcı çöpü kuyruktan silin.

## Payment smoke (P5-A / P6-C1)
```bash
# P6-C1: iş uçları servis token'ı ister (aud=payment-api, rol=service).
# Secret repoda yok: admin API'den okunur; ya da BOOKING_PAYMENT_SECRET env'i verilir.
KC_URL=http://10.200.0.2:8081 KC_ADMIN_PASSWORD=change_me \
  BASE_URL=http://10.200.0.2:5083 ./scripts/payment-smoke.sh   # yerelde :5083
```
Beklenen: `token (client_credentials) → token'sız authorize 401 auth.unauthenticated + WWW-Authenticate → health 200 →
authorize 201 → replay 200 (aynı id) → decline 402 → capture 200 → capture replay 200 → refund 200 →
refund replay 200 (aynı refundId) → overpay refund 400 → get 200 Refunded`.

`booking-payment` ve `booking-availability` istemcilerinin secret'ları compose `.env` ile **aynı** olmalı
(`KEYCLOAK_BOOKING_PAYMENT_SECRET`, `KEYCLOAK_BOOKING_AVAILABILITY_SECRET`). P9'dan beri
`keycloak-smoke` secret'ı **env → `deploy/compose/.env` → yok** sırasıyla çözer; ikisi farklıysa
`uyarı: ... env ile compose.env'de farklı; env kullanılıyor` basar (değer yazdırılmaz). Farkı görürsen
`.env`'i düzeltip script'i `env` olmadan tekrar koş — asıl kaynak `.env` olmalı:
compose booking bu değeri kullanır, `keycloak-smoke` aynı env ile Keycloak'a yazar. Uyuşmazsa Booking log'unda
`auth.token_unavailable`, müşteride `503 payment.unavailable` görülür (borç #37).
Konteyner `ASPNETCORE_ENVIRONMENT=Development` + `Payment__Provider__Mode=simulated` ile çalışır; simülasyon sonucu
`X-Payment-Simulation: ok|decline|timeout` başlığıyla istenir (production'da `400 simulation.not_allowed`).
İade **yalnız tam** (kısmi tutar `400 refund.partial_not_allowed`); zaten `Voided` ödemeye void `200` (idempotent),
void edilmiş ödemeyi tahsil etmek `409`.

## Booking smoke (P3a/P6-A/P6-C1)
```bash
KC_URL=http://10.200.0.2:8081 KC_ADMIN_PASSWORD=change_me \
  BASE_URL=http://localhost:5082 ./scripts/booking-smoke.sh   # veya 10.200.0.2:5082
```
Token `kirala-smoke` istemcisiyle (`demo@kirala.test`, `support@kirala.test`) alınır; client secret
Keycloak admin API'sinden okunur (repoda sır yok). Önce `keycloak-smoke.sh` koşmalı (realm + şifreler).
Beklenen: `health 200 → token'sız 401 auth.unauthenticated → create 201 Confirmed → replay 200 aynı id →
conflict 409 → yabancı GET/cancel 404 → sahip cancel 200 → get 200 Cancelled`.
Token `iss`'i tarayıcı adresidir (`http://10.200.0.2:8081/realms/kirala`, INC-46/47); Booking iki issuer'ı da kabul eder.
Booking → Payment çağrılarında `booking-payment` client-credentials token'ı otomatik eklenir (P6-C1); elle bir şey yapmak gerekmez.
Her koşu rastgele ileri tarih ve yeni UUID'ler kullanır (tekrar koşu güvenli).
Ödeme artık **gerçek Payment servisi** üzerinden: `Payments__Mode=real`, `Payment__BaseUrl=http://payment:8080`
(P5-B). Smoke bu yüzden para akışını da kapsar: `create` → Payment'ta `captured`, `cancel` → `refunded` + tek `refund` satırı.
Süreç arada çökerse iade denenmemiş olabilir (borç #26).

## Pazar alt alan adları (P1)
Edge, `Host` başlığından pazarı çözer ve `X-Market` üretir (ADR-0005):
`us.` → US, `de.` → DE, `tr.` → TR, `ru.` → RU. Öncelik sırası **çerez → başlık → US**;
kullanıcının pazar değiştirici seçimi (çerez) alt alan adını ezer.

Yerel DNS (bir kez):
```bash
# /etc/hosts — sunucu IP'si desktop ise 10.200.0.2 yaz
10.200.0.2  kirala.test us.kirala.test de.kirala.test tr.kirala.test ru.kirala.test
```
DNS olmadan da test edilir:
```bash
curl -s -H 'Host: de.kirala.test' http://localhost:8080/de/items | grep -o '45,00.€'
```

## Sık sorunlar
| Belirti | Olası neden | Çözüm |
|---|---|---|
| Port bağlanamıyor | Başka konteyner/yerel servis | `ss -ltnp` ile kontrol, portu değiştir |
| Nginx 502 | `web` konteyneri ayakta değil | `docker compose logs web`; `npm ci`/build hatası olabilir |
| Sayfalar boş / 500 | `CATALOG_API_URL` yanlış | `web` env'inde `http://catalog:8080` olmalı |
| Keycloak açılmıyor | 8081 dolu | `KEYCLOAK_PORT` ile değiştir |
| Healthcheck hiç geçmiyor | Compose `$` interpolasyonu | Healthcheck'te `$$` kullan (INC-17) |
| Postgres init çalışmadı | volume önceden var | `docker compose down -v` (veri kaybı!) |
| Keycloak açılmıyor, logda `Unrecognized field "_comment"` / `Failed to run import` | `realm-kirala.json`'a Keycloak'un tanımadığı alan eklendi (strict JSON; INC-56) | O alanı kaldır (uyarıları JSON yerine runbook/security'de tut), `up -d --force-recreate keycloak` |
| Giriş çalışıyor ama API istekleri **ilk denemede 401**, tekrarında 200 | Realm yeniden import edildi (imza anahtarı döndü); servis JWKS önbelleği bayat (INC-57) | İsteği tekrarla veya `docker compose restart booking payment availability` |
| `/api/bookings` **503 `auth.unavailable`**, sayfada "could not be loaded" | Redis (BFF oturum deposu) kapalı/erişilemez (P16; fail-closed) | `docker compose ... up -d redis`; oturumlar Redis'te olduğu için **yeniden giriş** gerekir |
| İptal **502 `payment.refund_failed`** dönüyor, rezervasyon yine `Cancelled` | İade anlık başarısız (Payment kapalı/erişilemez); P18 kuyruğa `pending` yazdı | Bekleyin: reaper ≤60 sn içinde dener; `refund_requests` satırını izleyin (yukarıdaki sorgu). Kalıcı hata → `last_error`/`failed` |
| P16 sonrası herkes "çıkış yapmış" görünüyor | Eski `kirala.at/rt/id` çerezleri artık geçersiz (token'lar tarayıcıda tutulmuyor) | Beklenen: bir kez yeniden giriş; eski çerezler ilk istekte silinir |
| Migration uygulanmadı | `MigrateOnStartup` kapalı | Env'i `true` yap veya `dotnet ef database update` |
| Giriş "Invalid username or password" **ve/veya** rezervasyon oluşturma `503 availability.unavailable` (`auth.token_endpoint_status … 401`) | Keycloak konteyneri **yeniden oluşturuldu** (`up`/`--force-recreate`, `restart` değil): dev-file deposu sıfırlandı, realm yeniden içe aktarıldı → parolalar ve istemci secret'ları değişti (INC-54) | `.env`'deki `KEYCLOAK_BOOKING_*_SECRET` ile `./scripts/keycloak-smoke.sh` koş (parolaları `kirala_dev`'e sıfırlar, secret'ları eşitler). Kalıcı çözüm: borç #53 (`KC_DB=postgres`) |
| Giriş **bazı kullanıcılarda** 502 (aynı tarayıcıda demo kullanıcı girebiliyor); nginx logunda `upstream sent too big header` | BFF callback üç büyük çerez yazar, yanıt başlığı `proxy_buffer_size` sınırına dayanır (INC-55) | `infra/nginx/nginx.conf` tamponlarını 16k'ya çıkar + `restart nginx`; ölçmek için `docker logs kirala-nginx-1 \| grep 'too big header'`. Kök çözüm borç #55 |
| Satıcı paneli **boş** görünüyor (vendor oturumunda) | Varsayılan pazar US; satıcının seed ürünleri DE'de (D-P25-1) | Üstteki pazar seçicisinden **Almanya**'ya geçin (çerez `market=DE`) |
| Satıcı panelinde "This page is for vendors" ama kullanıcı `vendor` rolünde | Oturumdaki access token, rol eklenmeden önce alınmış | Çıkış/giriş yapın; `keycloak-smoke.sh` rolün atandığını doğrular |
| Vendor uçlarında geçerli token'la **401**, tekrarında 200 | Realm yeniden import edildi, servis JWKS önbelleği bayat (INC-57) | İsteği tekrarla veya `docker compose restart catalog` |
| `vendor@kirala.test` sabit ID yerine rastgele UUID ile oluştu | Keycloak admin API `POST /users` verilen `id`'yi yok sayar; sabit ID yalnız realm **import**'unda oluşur (INC-60) | P15'teki DB sıfırlama adımlarıyla realm'i yeniden import et; sonra `keycloak-smoke.sh` |
| Catalog imajı derlenirken `NETSDK1004 ... project.assets.json` | Dockerfile restore katmanı yeni proje referansını (P20-A: `Kirala.Auth.csproj`) kopyalamıyor (INC-59) | Dockerfile'da `COPY src/Shared/Kirala.Auth/Kirala.Auth.csproj ...` satırını restore'tan **önce** ekle |
| Settlement konteyneri **unhealthy** / `ConnectionStrings__Settlement` hatası | DB/rol yok (taze volume dışında `init-single.sql` çalışmaz) veya yanlış parola | Yukarıdaki `CREATE ROLE/DATABASE` adımlarını uygula; `docker compose logs settlement` |
| İptal sonrası defterde **ters kayıt yok** | `payment.refunded` yayınlanmadı (iade başarısız → P18 kuyruğu `pending`) veya settlement tüketicisi düşük | Önce Payment'ta `refunded` olduğunu doğrula; `docker compose logs settlement \| grep -i error`; `settlement.events.dlq` mesajlarına bak |
| `settlement.event_rejected` log'u (booking.not_found / currency.mismatch) | Olay sırası bozuk veya para birimi uyuşmazlığı; satır yazılmadı | DLQ'yu incele; booking onayı gelmeden iade gelmişse manuel replay (borç #59) |
| Özet beklenenden farklı komisyon gösteriyor | Oran snapshot'ı eski config'ten (bilinçli) veya yanlış pazar oranı | Satırın `commission_rate` alanına bak; yeni oran yalnız yeni satışlara uygulanır |

## Sertifikalar
Dev CA ve setler `scripts/gen-dev-certs.sh` ile üretilir (P8-A/P8-B/P10/P12-A/P12-B/P13): sunucu setleri
`availability`, `payment`, `keycloak`, `web` + istemci seti `booking-client`; `deploy/certs` **repoya girmez**.
`--status` ile kalan gün, `--renew-before DAYS` ile eşikli yenileme. Ayrıntılar yukarıdaki P10/P13 bölümlerinde.

## Log / trace
P6'da Jaeger + OTel eklenecek; şimdilik `docker compose logs -f <servis>`.

## Availability gRPC kimliği (P6-C2)
Availability kompozda host'a port publish etmez; gRPC yalnız iç ağda. Tokensız çağrının reddedildiğini
görmek için compose ağında ham HTTP/2 isteği:
```bash
ssh -F /dev/null umit@10.200.0.2 'docker exec kirala-web-1 node -e "
const http2=require(\"http2\");
const c=http2.connect(\"http://availability:8081\");
const r=c.request({\":method\":\"POST\",\":path\":\"/kirala.availability.v1.AvailabilityService/CheckAvailability\",\"content-type\":\"application/grpc\",\"te\":\"trailers\"});
r.on(\"response\",h=>console.log(\"HTTP\",h[\":status\"],h[\"www-authenticate\"]||\"-\"));
r.end(Buffer.from([0,0,0,0,0]));"'
```
Beklenen: `HTTP 401` + `www-authenticate: Bearer` (kullanıcı token'ı ile `403`). `booking-smoke` PASS ise
Booking→Availability gerçek gRPC yolu token'la çalışıyor demektir.
