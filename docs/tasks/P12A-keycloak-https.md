# Paket P12-A — Keycloak HTTPS + iç JWKS güveni (#42 ilk yarı)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0017-keycloak-https.md` (AC-1…AC-7).
> Plan: `specs/plans/0017-plan.md` (D-P12A-*). **P11 merge edilmiş olmalı** (main `p11`).
> Yeni bağımlılık **yok**. Kapsam dışı: nginx :443, `AUTH_URL` https, redirect URI'lar (P12-B).

## 1. Rol ve kapsam
- **Görev:** Keycloak'ı HTTPS'e al (8443, dev CA), üç .NET servisinin JWKS'i https+CA ile çekmesini sağla,
  BFF iç URL'lerini https yap, smoke'ları CA ile güncelle.
- **Yazma izni:** `scripts/gen-dev-certs.sh`, `deploy/compose/compose.yaml`,
  `src/Shared/Kirala.Auth/*.cs`, `scripts/keycloak-smoke.sh`, `scripts/auth-smoke.sh`,
  `scripts/payment-smoke.sh`, `scripts/booking-smoke.sh`.
- **Yazma YASAK:** `docs/`, `specs/`, `frontend/`, testler, diğer `src/` dosyaları, `infra/`.
  (BFF kod değişikliği gerekmiyorsa `frontend/` ellenmez; **gerekiyorsa DUR ve sor**.)
- **Okuma:** `AGENTS.md`, spec/plan 0017, `deploy/compose/compose.yaml`, `src/Shared/Kirala.Auth/*`,
  `src/Services/Booking/Booking.Api/Transport/CustomCaTrust.cs`, `scripts/*-smoke.sh`, `frontend/src/lib/auth/config.ts`.

## 2. Deliverable
### 2.1 `scripts/gen-dev-certs.sh`
- Üçüncü set: `keycloak.key` + `keycloak.crt` (PFX **yok**), SAN `DNS:keycloak,DNS:localhost,IP:10.200.0.2`.
- `--status`: CA + availability + payment + keycloak (dört satır; eksik/bozuk aynı semantik).
- `--renew-before`/`--force` keycloak setini de kapsar; CA'ya `--renew-before` dokunmaz (P10 semantiği).
- Yardım metni güncellenir; anahtar içeriği yazdırılmaz.

### 2.2 `deploy/compose/compose.yaml`
- keycloak: `KC_HTTPS_CERTIFICATE_FILE=/certs/keycloak.crt`, `KC_HTTPS_CERTIFICATE_KEY_FILE=/certs/keycloak.key`,
  `KC_HTTPS_PORT=8443`, `KC_HOSTNAME=https://10.200.0.2:8443`; `ports: ["8443:8443"]` (8081 **kaldırılır**),
  `/certs:ro` mount. `KC_HTTP_ENABLED`/8081 iç backchannel korunur (start-dev varsayılanı).
- booking/payment/availability: `Auth__Issuer=https://keycloak:8443/realms/kirala`,
  `Auth__Issuers__0=https://keycloak:8443/realms/kirala`, `Auth__Issuers__1=https://10.200.0.2:8443/realms/kirala`,
  `Auth__CaPath=/certs/ca.crt`; `/certs:ro` mount'ları doğrula.
- web: `AUTH_KEYCLOAK_ISSUER=https://10.200.0.2:8443/realms/kirala`,
  `AUTH_AUTHORIZE_URL=https://10.200.0.2:8443/realms/kirala/protocol/openid-connect/auth`,
  `AUTH_TOKEN_URL=https://keycloak:8443/realms/kirala/protocol/openid-connect/token`,
  `AUTH_JWKS_URL=https://keycloak:8443/realms/kirala/protocol/openid-connect/certs`,
  `AUTH_END_SESSION_URL=https://10.200.0.2:8443/realms/kirala/protocol/openid-connect/logout`,
  `NODE_EXTRA_CA_CERTS=/certs/ca.crt`, `/certs:ro` mount. `AUTH_URL` **http kalır**.

### 2.3 `src/Shared/Kirala.Auth`
- `AuthOptions`'a `CaPath` (env `Auth:CaPath`) ekle; boşsa mevcut davranış.
- Yeni `DevCaTrust.cs`: `SocketsHttpHandler` + `X509Chain` `CustomRootTrust`, `RevocationMode=NoCheck`,
  yalnız verilen CA; CA eksik/bozuk → istek başarısız (insecure fallback yok), log'da CA **içeriği** değil yolu.
- `AuthSetup`: `CaPath` varsa `options.BackchannelHttpHandler = DevCaTrust.CreateHandler(caPath)`.
- Test host'ları `Auth:CaPath` vermez → değişiklik yok.

### 2.4 Smoke'lar
- `keycloak-smoke.sh`: `KC_URL` varsayılan `https://10.200.0.2:8443`; `CA_FILE` (varsayılan `deploy/certs/ca.crt`)
  zorunlu; tüm curl'ler `--cacert`; `-k` yasak.
- `auth-smoke.sh`: `KC_URL` https + `CA_FILE`; tüm Keycloak çağrıları `--cacert`; BFF tarafı değişmez.
- `payment-smoke.sh`/`booking-smoke.sh`: Keycloak admin/token çağrılarına `--cacert`; mevcut Payment TLS `CA_FILE` korunur.
- Eksik CA → net hata mesajı, sessiz düşüş yok.

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | Geçici `CERTS_DIR`+`CERT_DAYS=2`: keycloak crt/key; SAN'lar; `--status` 4 satır; renew CA sabit; `--force` hepsi |
| AC-2 | `curl --cacert … https://10.200.0.2:8443/realms/kirala/.well-known/...` 200; `http://10.200.0.2:8081` bağlantı yok |
| AC-3 | token `iss=https://…:8443/…`; `auth-smoke` PASS |
| AC-4 | `booking-smoke`/`payment-smoke` PASS; üç servis logunda TLS/CA hatası yok; yanlış `Auth__CaPath` → 401 (negatif) |
| AC-5 | web `NODE_EXTRA_CA_CERTS` olmadan login başarısız; env ile PASS |
| AC-6 | keycloak-smoke PASS; 297/297; tsc/build (env değiştiyse) |
| AC-7 | Doküman lead'de |

## 4. Kapılar
```bash
bash -n scripts/gen-dev-certs.sh scripts/keycloak-smoke.sh scripts/auth-smoke.sh scripts/payment-smoke.sh scripts/booking-smoke.sh
TMP=$(mktemp -d); CERTS_DIR=$TMP CERT_DAYS=2 GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh
CERTS_DIR=$TMP GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh --status
rm -rf "$TMP"
# Desktop (docker): imajlar + compose up; sonra
KC_URL=https://10.200.0.2:8443 KC_ADMIN_PASSWORD=change_me CA_FILE=deploy/certs/ca.crt ./scripts/keycloak-smoke.sh
WEB_URL=http://10.200.0.2:8080 BOOKING_URL=http://10.200.0.2:5082 KC_ADMIN_PASSWORD=change_me \
  CA_FILE=deploy/certs/ca.crt ./scripts/auth-smoke.sh
dotnet test Kirala.slnx   # 297/297
```
Not: desktop'ta çalıştır; imajları `DOCKER_BUILDKIT=0 docker build --network=host` ile yeniden derle
(`booking`, `payment`, `availability`, `web`), sonra `docker compose ... up -d --force-recreate`.
Sertifikalar: `GRPC_CERT_PASSWORD='<.env>' ./scripts/gen-dev-certs.sh` (keycloak seti yoksa üretir).

## 5. Durma koşulları (Kural 0)
- Keycloak PEM anahtarı konteynerde okunamıyorsa (izin/UID) **dur, raporla** (izin gevşetmek yerine önce sor).
- `KC_HOSTNAME=https://…` login formu/redirect'leri kırıyorsa (INC-44 tekrarı) **dur, raporla**.
- `NODE_EXTRA_CA_CERTS` Next.js fetch'te çalışmıyorsa **dur, sor** (undici dispatcher değişikliği gerekir).
- .NET JWKS https+CA yolu insecure'e düşüyorsa (doğrulamayı atlıyorsa) **dur, raporla**.
- Kapsam `frontend/` veya P12-B dosyalarına taşmak zorundaysa **dur, sor**.
- 297 dışında süit sonucu (flake dışında) → **dur, raporla**.

## 6. Rapor
`git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0017/P12A]`), AC↔kanıt tablosu,
komut çıktıları (status 4 satır, 8443 discovery, 8081 kapalı, iss, smoke'lar, negatif CA, 297/297),
sapmalar/riskler. Secret/anahtar içeriği yazma.
