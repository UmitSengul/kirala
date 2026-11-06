# 0017 — Keycloak HTTPS + iç JWKS güveni (P12-A, borç #42'nin ilk yarısı)

> Durum: **KAPANDI** (2026-11-06 13:35; merge `e1943f2`, tag `p12a`). Plan: `specs/plans/0017-plan.md` (D-P12A-*).
> Borç #42: "Tarayıcı edge'i HTTP (nginx 8080, Keycloak 8081)… Payment→Keycloak JWKS çağrıları hâlâ HTTP".
> **Kapsam bölmesi:** P12-A = Keycloak HTTPS + iç JWKS CA güveni + BFF iç URL'leri. nginx :443, `AUTH_URL`
> https, redirect URI'lar ve `Secure` çerez **P12-B**'de.

## Intent
Bugün Keycloak `http://10.200.0.2:8081` üzerinde cleartext; tarayıcı login formu ve token'lar ağda açık.
Dahası Booking/Payment/Availability, JWT doğrulamak için JWKS'i `http://keycloak:8081`'den çekiyor; iç ağda
da olsa imza anahtarları cleartext taşınıyor. P12-A Keycloak'ı **HTTPS**'e alır ve .NET/BFF istemcilerinin
dev CA'ya güvenmesini sağlar; böylece `iss`, login formu ve JWKS https olur. Edge (nginx) P12-B'de.

## Requirements (davranış)
1. `scripts/gen-dev-certs.sh` üçüncü sunucu setini üretir: `keycloak.key` + `keycloak.crt`
   (SAN `DNS:keycloak`, `DNS:localhost`, `IP:10.200.0.2`; **PFX yok** — Keycloak PEM okur).
   `--status` CA + `availability` + `payment` + `keycloak` gösterir; `--renew-before` süresi gelenleri
   (CA'ya dokunmadan) yeniler; `--force` hepsini yeniden üretir.
2. Keycloak: `KC_HTTPS_CERTIFICATE_FILE=/certs/keycloak.crt`, `KC_HTTPS_CERTIFICATE_KEY_FILE=/certs/keycloak.key`,
   `KC_HTTPS_PORT=8443`; `KC_HOSTNAME=https://10.200.0.2:8443`, `KC_HOSTNAME_STRICT=false`,
   `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true` (INC-46/47 deseni korunur). Host'a **yalnız 8443** yayınlanır;
   8081 HTTP dışarıdan erişilemez (konteyner içi backchannel http'ye izin verilir).
3. .NET servisleri (`Booking`, `Payment`, `Availability`): `Auth:Issuer=https://keycloak:8443/realms/kirala`
   (JWKS/discovery iç çağrı), `Auth:Issuers__1=https://10.200.0.2:8443/realms/kirala` (dış `iss`),
   `Auth:CaPath=/certs/ca.crt`. `Kirala.Auth` `Auth:CaPath` verildiğinde JwtBearer metadata/JWKS
   `BackchannelHttpHandler`'ını **yalnız dev CA'ya güvenen** doğrulayıcıyla kurar (sistem kökleri yok,
   revocation yok; `Transport/CustomCaTrust` politikasıyla aynı). CA yok/bozuksa istek başarısız olur,
   insecure'e düşülmez.
4. BFF (`web`): `AUTH_TOKEN_URL`/`AUTH_JWKS_URL` → `https://keycloak:8443/...`;
   `AUTH_AUTHORIZE_URL`/`AUTH_END_SESSION_URL`/`AUTH_KEYCLOAK_ISSUER` → `https://10.200.0.2:8443/...`;
   web konteynerine `/certs` mount + `NODE_EXTRA_CA_CERTS=/certs/ca.crt`. `AUTH_URL` P12-A'da **http**
   kalır (`http://10.200.0.2:8080`); redirect URI'lar P12-B'de değişecek.
5. Smoke'lar https Keycloak ile çalışır: `keycloak-smoke`, `auth-smoke`, `payment-smoke`, `booking-smoke`
   Keycloak çağrılarında `--cacert`/`CA_FILE` kullanır; `-k` yasak.
6. Test host'ları etkilenmez: `Auth:CaPath` verilmezse mevcut davranış (test signing key) aynı; **297/297**.

## Constraints
- Yeni bağımlılık yok; Keycloak 26 `KC_HTTPS_*` env'leri.
- Secret/anahtar içeriği loglanmaz; CA public sertifika.
- `deploy/certs` repoya/senkrona girmez; `keycloak.crt` public, `keycloak.key` gizli.
- Kapsam dışı: nginx TLS, `AUTH_URL` https, redirect URI değişimi, `Secure` çerez (P12-B).

## Context (ölçülen)
- Keycloak compose: `start-dev --http-port=8081`, `KC_HOSTNAME=http://10.200.0.2:8081`, port `8081:8081`.
- Servis compose: `Auth__Issuers__0=http://keycloak:8081/...`, `__1=http://10.200.0.2:8081/...`;
  Booking/Payment'ta `*__CaPath=/certs/ca.crt` var (TLS istemcileri), JWKS için CA yok.
- `Kirala.Auth` `options.Authority = auth.Issuer` (iç adres) + `ValidIssuers` (iç+dış).
- BFF config zaten dış/iç URL'leri ayırıyor (`AUTH_AUTHORIZE_URL` vs `AUTH_TOKEN_URL`, D-P6-6/INC-43).
- `gen-dev-certs.sh` P10 sonrası `CERTS_DIR`/`CERT_DAYS` + `--status`/`--renew-before` destekliyor.

## Acceptance Criteria
- **AC-1** Geçici `CERTS_DIR` + `CERT_DAYS=2`: `keycloak.key/crt` üretilir; SAN'lar
  `DNS:keycloak, DNS:localhost, IP:10.200.0.2`; `--status` dört satır (CA + 3 set); `--renew-before 30`
  yalnız süresi gelenleri yeniler, CA sha256 sabit; `--force` hepsini yeniler.
- **AC-2** Canlı Keycloak `https://10.200.0.2:8443` discovery + token: dev CA ile doğrulanır (`--cacert`,
  `-k` yok); `http://10.200.0.2:8081` **erişilemez** (port yayınlanmaz).
- **AC-3** Token `iss=https://10.200.0.2:8443/realms/kirala`; `auth-smoke` PASS (login → booking → refresh →
  logout; P11 rotasyon adımları dahil).
- **AC-4** Booking/Payment/Availability JWT doğrulaması **https JWKS** üzerinden: `booking-smoke` PASS,
  `payment-smoke` PASS; servis loglarında `tls.ca_missing`/el sıkışma hatası yok. Negatif: `Auth:CaPath`
  yanlış CA'ya çevrilince doğrulama başarısız (401 `auth.invalid_token`; insecure'e düşmez).
- **AC-5** BFF iç çağrılar https: `NODE_EXTRA_CA_CERTS` olmadan login/refresh başarısız; doğru CA ile PASS
  (kanıt: env'siz web konteynerinde `auth-smoke` login adımı hata verir, env ile yeşil).
- **AC-6** Regresyon: `keycloak-smoke` PASS; `dotnet test Kirala.slnx` **297/297**; `tsc`/`next build` (BFF env değişti).
- **AC-7** Doküman: `docs/runbook.md` Keycloak HTTPS bölümü (sertifika üretimi, port, CA, tarayıcı notu);
  `docs/security.md` güncel TLS tablosu; `docs/projectstatus.md` #42'nin P12-A yarısı.

### Sınır değerleri (kanıtta ayrıca)
- Keycloak sertifikası süresi dolmuş/yanlış SAN → BFF login başarısız (net hata, sessiz düşüş yok).
- 8081 HTTP host'ta kapalı; konteyner içi backchannel http çalışır (INC-47 davranışı korunur).
- CA rotasyonu (`--force`) sonrası tüm taraflar yeni CA'yı okur (restart hatırlatması).

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.
- rev 2 (2026-11-06): uygulama sapmaları — (a) Keycloak 26.0 HTTPS açıkken management arayüzünü de HTTPS
  9000'e çeviriyor; imajda curl/openssl yok → `KC_LEGACY_OBSERVABILITY_INTERFACE=true` + healthcheck
  `127.0.0.1:8081/health/ready` (host'a kapalı; borç #48). (b) Booking servis-token endpoint'i iç ağda
  `http://keycloak:8081` kaldı (kapsam dışı; borç #49). (c) `DevCaTrust` politikası `CustomCaTrust` ile
  bilinçli kopya (borç #47). (d) `--status` artık dört satır (0015 AC-1'i bu paketle genişledi).

## Definition of Done
- [x] AC-1…AC-7 kanıtlı; 297 test korunur; BFF build yeşil
- [x] Keycloak 8443 HTTPS + yalnız 8443 yayın; issuer https
- [x] Üç .NET servisi https JWKS + dev CA; negatif CA testi
- [x] BFF iç https + `NODE_EXTRA_CA_CERTS`; smoke'lar CA ile
- [x] `docs/runbook.md` + `docs/security.md` + `docs/projectstatus.md`

## Verification Evidence
**Ajan kanıtı** (commit `fb49048`): 9 dosya; `bash -n` + `git diff --check` temiz; AC-1 geçici `CERTS_DIR`+
`CERT_DAYS=2` (keycloak crt/key, SAN'lar, dört satır status, renew CA sabit, `--force` hepsi); AC-2 8443
discovery `200 ssl_verify=0`, 8081 `000`, `docker port` 8081 yok; AC-3 token `iss=https://…:8443/…`,
`auth-smoke` PASS; AC-4 booking/payment smoke PASS + yanlış `Auth__CaPath` → 401 `auth.invalid_token` +
`auth.tls.handshake_failed`; AC-5 `NODE_EXTRA_CA_CERTS` boşken login 401, env ile PASS; AC-6 297/297 + build.

**Lead bağımsız kanıtı**:
- `curl --cacert ca.crt https://10.200.0.2:8443/...` → **200**, `ssl_verify_result=0`; `http://…:8081` →
  bağlantı yok (`000`); `docker port keycloak` yalnız `8443`.
- Direct-grant token (https + CA): `iss=https://10.200.0.2:8443/realms/kirala`, `aud=kirala-api`,
  `azp=kirala-smoke`, `exp-iat=300`.
- `keycloak-smoke` (https + CA) PASS; `auth-smoke` PASS (login→booking→refresh→logout, P11 adımları);
  `booking-smoke` PASS; `payment-smoke` PASS (HTTPS + `CA_FILE`).
- **Negatif:** `CA_FILE=payment.crt` ile `keycloak-smoke` → curl TLS doğrulama hatası (rc 60), `-k` yok.
- `--status` dört satır; `--renew-before 30` no-op ve **10 dosya sha256 sabit**; CA 3650 / üç set 397.
- Yüksüz tam koşu **297/297**, exit 0 (INC-51 tekrarı sonrası; bkz. projectstatus).

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 2 (health legacy, servis-token http, kopya, dört satır) |
| Düzeltme turu sayısı | 0 (ajan teslimi doğrudan; lead yalnız doğrulama) |
| Bulgu gerçek/gürültü | 3 gerçek sapma (health, servis-token, kopya), 1 belge genişlemesi |
| Regresyon | 0 (297/297, 4 smoke PASS) |
| Kaçan hata | 0 (https/CA negatifleri + canlı smoke'larla kapatıldı) |
