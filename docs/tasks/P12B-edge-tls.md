# Paket P12-B — Tarayıcı edge TLS: nginx :443 + https oturum (#42/2)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0018-edge-tls.md` (AC-1…AC-6).
> Plan: `specs/plans/0018-plan.md` (D-P12B-*). **P12-A merge edilmiş olmalı** (main `p12a`).
> Yeni bağımlılık **yok**.

## 1. Rol ve kapsam
- **Görev:** nginx'i HTTPS 443'e al, HTTP 8080'i https'e yönlendir, `AUTH_URL`/realm redirect'lerini https yap,
  smoke'ları https web + CA ile güncelle. `frontend` kodu değişmez.
- **Yazma izni:** `scripts/gen-dev-certs.sh`, `infra/nginx/nginx.conf`, `deploy/compose/compose.yaml`,
  `infra/keycloak/realm-kirala.json`, `scripts/auth-smoke.sh`.
- **Yazma YASAK:** `docs/`, `specs/`, `frontend/`, testler, diğer script'ler.
- **Okuma:** `AGENTS.md`, spec/plan 0018, `infra/nginx/nginx.conf`, `deploy/compose/compose.yaml`,
  `infra/keycloak/realm-kirala.json`, `frontend/src/lib/auth/{config,cookies}.ts`, `scripts/auth-smoke.sh`,
  `scripts/keycloak-smoke.sh`.

## 2. Deliverable
### 2.1 `scripts/gen-dev-certs.sh`
- Dördüncü set: `web.key` + `web.crt` (PEM, PFX yok), SAN `DNS:web,DNS:localhost,IP:10.200.0.2`.
- `--status` beş satır (CA + availability + payment + keycloak + web); `--renew-before`/`--force` kapsar;
  CA'ya renew dokunmaz; restart satırı yenilenen setlere göre.
- Yardım metni güncel; anahtar içeriği yazdırılmaz.

### 2.2 `infra/nginx/nginx.conf`
- Mevcut `listen 80` bloğu: `/healthz` yine 200; diğer tüm yollar **301** `https://$host$request_uri`.
- Yeni `server { listen 443 ssl; ... }`: `ssl_certificate /certs/web.crt`,
  `ssl_certificate_key /certs/web.key`, `ssl_protocols TLSv1.2 TLSv1.3`; mevcut `X-Forwarded-Proto`,
  `X-Market`, upgrade başlıkları ve `location /` proxy'si (web:3000) aynen.
- HSTS yok.

### 2.3 `deploy/compose/compose.yaml`
- nginx: `ports: ["443:443", "8080:80"]` + `../../deploy/certs:/certs:ro,Z`.
- web: `AUTH_URL: https://10.200.0.2` (port yok); diğer AUTH_* P12-A değerleri korunur.
- Keycloak/booking/payment/availability P12-A değerleri **değişmez**.

### 2.4 `infra/keycloak/realm-kirala.json` (`kirala-web`)
- `redirectUris`: `https://10.200.0.2/*`, `https://10.200.0.2:443/*` ekle (mevcutlar kalır).
- `webOrigins`: `https://10.200.0.2` ekle.
- `attributes["post.logout.redirect.uris"]`:
  `https://10.200.0.2/*##http://10.200.0.2:8080/*##http://localhost:3000/*`.
- JSON geçerli; başka istemci/alan bozulmaz.

### 2.5 `scripts/auth-smoke.sh`
- Varsayılan `WEB_URL=https://10.200.0.2`; `CA_FILE` zorunlu (P12-A ile aynı değişken).
- **Web çağrılarında da** `--cacert "$CA_FILE"` (yeni `web_curl` yardımcısı); `Origin` başlığı https origin.
- Mevcut AC-10…AC-16 ve P11/P12-A adımları korunur; `-k` yok.
- Ek doğrulama (AC-3): login sonrası `Set-Cookie` satırlarında `Secure` bayrağı var (üç çerez değil, en az
  `kirala.at`/`kirala.rt`), `HttpOnly` + `SameSite=Lax` korunur.
- `http://10.200.0.2:8080` → 301 testi ayrı `ok` satırı (curl `-I`, `-k` yok; http olduğu için CA gerekmez).

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | Geçici `CERTS_DIR`+`CERT_DAYS=2`: web.key/crt, SAN'lar, beş satır status, renew CA sabit, `--force` hepsi |
| AC-2 | `curl --cacert ca.crt https://10.200.0.2/` 200; `curl -I http://10.200.0.2:8080/` 301 → https; `/healthz` 200 |
| AC-3 | `auth-smoke` PASS; çerezlerde `Secure`; Origin https; CSRF adımı PASS |
| AC-4 | realm GET: redirectUris + post.logout https içerir; logout 302 zinciri hata vermez |
| AC-5 | 4 smoke PASS; 297/297; (frontend değişmedi) tsc/build gerekmiyorsa not |
| AC-6 | Doküman lead'de |

## 4. Kapılar
```bash
bash -n scripts/gen-dev-certs.sh scripts/auth-smoke.sh
TMP=$(mktemp -d); CERTS_DIR=$TMP CERT_DAYS=2 GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh
CERTS_DIR=$TMP GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh --status
CERTS_DIR=$TMP GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh --renew-before 30
rm -rf "$TMP"
# Desktop:
GRPC_CERT_PASSWORD='<.env>' ./scripts/gen-dev-certs.sh        # web seti üretir
docker compose -f deploy/compose/compose.yaml --profile single up -d --force-recreate nginx web
CA_FILE=deploy/certs/ca.crt WEB_URL=https://10.200.0.2 BOOKING_URL=http://10.200.0.2:5082 \
  KC_ADMIN_PASSWORD=change_me ./scripts/auth-smoke.sh
KEYCLOAK → `keycloak-smoke` P12-A komutuyla PASS
dotnet test Kirala.slnx   # 297/297
```
Not: nginx imajı değişmiyorsa (yalnız conf/volume) `--force-recreate nginx` yeterli; web env değiştiği için
`--force-recreate web`. Keycloak realm PUT için `keycloak-smoke` çalıştır.

## 5. Durma koşulları (Kural 0)
- Next.js https origin/redirect'lerde döngü veya yanlış `Location` üretiyorsa **dur, raporla**.
- Keycloak `post_logout_redirect_uri` https'i reddediyorsa (attribute biçimi/`##` sorunu) **dur, raporla**.
- nginx `web.key`'i okuyamıyorsa (izin) **dur, sor** (izin gevşetmek yerine).
- Değişiklik `frontend/`e taşmak zorundaysa **dur, sor**.
- Kapsam P12-A dosyalarına (Keycloak/booking/payment/availability) taşmak zorundaysa **dur, sor**.
- 297 dışı süit (flake dışında) → **dur, raporla** (süit sırasında canlı smoke çalıştırma — INC-51).

## 6. Rapor
`git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0018/P12B]`), AC↔kanıt tablosu,
komut çıktıları (443/301/healthz, auth-smoke Secure çerez satırları, realm GET, smoke'lar, 297/297),
sapmalar/riskler. Secret/anahtar içeriği yazma.
