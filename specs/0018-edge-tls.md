# 0018 — Tarayıcı edge TLS: nginx :443 + https oturum (P12-B, borç #42'nin ikinci yarısı)

> Durum: **KAPANDI** (2026-11-06 14:05; merge `1b1eb98`, tag `p12b`). Plan: `specs/plans/0018-plan.md` (D-P12B-*).
> Borç #42: "Tarayıcı edge'i HTTP (nginx 8080)… `AUTH_URL` https, redirect URI'lar ve `Secure` çerez yok".
> **Önkoşul:** P12-A (Keycloak HTTPS 8443 + iç JWKS CA) merge edilmiş olmalı (main `p12a`).

## Intent
P12-A ile Keycloak HTTPS oldu ama tarayıcının gördüğü web hâlâ `http://10.200.0.2:8080`. Bu yüzden
oturum çerezleri `Secure` değil, login/logout yönlendirmeleri http, CSRF Origin'i http ve edge'de TLS yok.
P12-B nginx'i **HTTPS 443**'e alır, HTTP'yi https'e yönlendirir, `AUTH_URL`'i https yapar, Keycloak
redirect URI'larını ve `post_logout_redirect_uri`'yi günceller; böylece tarayıcı oturumu uçtan uca TLS olur.

## Requirements (davranış)
1. `scripts/gen-dev-certs.sh` dördüncü sunucu setini üretir: `web.key` + `web.crt` (PEM, PFX yok),
   SAN `DNS:web`, `DNS:localhost`, `IP:10.200.0.2`. `--status` beş satır (CA + availability + payment +
   keycloak + web); `--renew-before`/`--force` kapsar; CA'ya renew dokunmaz.
2. nginx (`infra/nginx/nginx.conf`):
   - `listen 443 ssl` + `ssl_certificate /certs/web.crt` + `ssl_certificate_key /certs/web.key`;
     mevcut proxy başlıkları (`X-Forwarded-Proto $scheme`, `X-Market`, upgrade) korunur.
   - `listen 80`: `/healthz` yine 200 (konteyner healthcheck'i); diğer tüm yollar **301/308 https**'e.
   - TLS sürümleri: TLS1.2+; HSTS **yok** (dev, IP + self-signed CA).
3. Compose: nginx `ports: ["443:443", "8080:80"]` + `../../deploy/certs:/certs:ro`; web
   `AUTH_URL: https://10.200.0.2` (443, port yazılmaz). `AUTH_KEYCLOAK_ISSUER`/authorize/end_session 8443
   kalır (P12-A). BFF kodu değişmez; `cookieSecure` şemadan türediği için `Secure` açılır.
4. Realm (`infra/keycloak/realm-kirala.json`, `kirala-web`): redirect URI'lara `https://10.200.0.2/*` ve
   `https://10.200.0.2:443/*`; `webOrigins`'e `https://10.200.0.2`; `post.logout.redirect.uris` attribute'u
   `https://10.200.0.2/*##http://10.200.0.2:8080/*##http://localhost:3000/*` (Keycloak `##` ayırıcı).
   Mevcut http girdileri geriye dönük uyum için kalır (laptop dev `localhost:3000`).
5. Smoke'lar: `auth-smoke` varsayılan `WEB_URL=https://10.200.0.2` + `CA_FILE` ile **web** çağrılarında da
   `--cacert` (BFF/Booking iç çağrıları değişmez); `Origin` https; `keycloak-smoke`/`booking-smoke`/
   `payment-smoke` P12-A davranışını korur. `-k` yok.
6. `http://10.200.0.2:8080/...` → **301/308** `https://10.200.0.2/...`; `https` üzerinde login → booking →
   refresh → logout akışı PASS; çerezler `Secure; HttpOnly; SameSite=Lax`.

## Constraints
- Yeni bağımlılık yok; `frontend` kodu değişmez (yalnız env + nginx + realm + script).
- `deploy/certs` repoya/senkrona girmez; `web.key` gizli, `web.crt` public.
- Kapsam dışı: gerçek alan adı/LE sertifikası, HSTS, mTLS (#43), tarayıcı otomasyonu.

## Context (ölçülen)
- nginx yalnız `listen 80`; compose `8080:80`; web `AUTH_URL=http://10.200.0.2:8080`.
- Realm `kirala-web` redirect: `http://localhost:3000/*`, `http://*.kirala.test/*`, `http://localhost:8080/*`,
  `http://10.200.0.2:8080/*`; `webOrigins`: localhost + `*.kirala.test`; post-logout attribute yok.
- `cookieSecure = new URL(AUTH_URL).protocol === "https:"` (kod hazır).
- Keycloak artık 8443 HTTPS (P12-A); BFF dış URL'leri 8443.

## Acceptance Criteria
- **AC-1** Geçici `CERTS_DIR`+`CERT_DAYS=2`: `web.key/crt` üretilir; SAN `DNS:web,DNS:localhost,IP:10.200.0.2`;
  `--status` beş satır; `--renew-before` web setini yeniler, CA sabit; `--force` hepsi + genişletilmiş restart.
- **AC-2** Canlı `https://10.200.0.2/` (443) dev CA ile 200; `http://10.200.0.2:8080/` → **301/308**
  `https://10.200.0.2/`; `/healthz` HTTP'de 200.
- **AC-3** BFF login akışı https üzerinden PASS (`auth-smoke`): login → callback → booking → refresh →
  logout; çerezlerde `Secure` bayrağı **var**, `HttpOnly` + `SameSite=Lax` korunur; `Origin` https.
- **AC-4** Keycloak `kirala-web` redirect URI'ları ve `post.logout.redirect.uris` https'i içerir; logout
  sonrası dönüş `https://10.200.0.2/` (302 zinciri hata vermez).
- **AC-5** Regresyon: `auth-smoke`/`keycloak-smoke`/`booking-smoke`/`payment-smoke` PASS; **297/297**;
  `tsc`/`next build` değişmediyse gerekmez (env-only).
- **AC-6** Doküman: runbook P12-B (edge TLS, http→https, CA güveni, cookie), security.md edge TLS kapanışı,
  projectstatus #42 kapanışı.

### Sınır değerleri (kanıtta ayrıca)
- HTTP 8080 üzerinden BFF uçlarına POST → 301/308 (istek gövdesi işlenmez; tarayıcı https'e geçer).
- `WEB_URL=http://...` ile `auth-smoke` çalıştırılırsa (`AUTH_URL` https iken) anlaşılır hata/uyarı.
- `Secure` çerez http üzerinde gönderilmez (curl http jar'da yok) — beklenen.
- `AUTH_URL=https://10.200.0.2` iken `post_logout_redirect_uri` Keycloak tarafından kabul edilir.

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.
- rev 2 (2026-11-06): uygulama sapmaları — (a) `keycloak-smoke` realm PUT'u mevcut istemci alt nesnelerini
  güncellemiyordu; `kirala-web` için `PUT /clients/{id}` senkronu eklendi (INC-52). (b) Kök `/` literal 200
  değil, Next.js locale middleware ile **307 `/en`** → 200 (TLS/edge kaynaklı döngü yok). (c) TLS1.1 negatifi
  yerel openssl kısıtıyla koşulamadı; TLS1.2/1.3 pozitif doğrulandı. (d) `auth-smoke` doğrudan
  rezervasyonu iptal etmiyor; tekrar koşularda 409 riski (borç #50).

## Definition of Done
- [x] AC-1…AC-6 kanıtlı; 297 test korunur
- [x] nginx 443 + http→https; web cert seti; compose port/mount
- [x] `AUTH_URL` https + `Secure` çerez; realm redirect/post-logout
- [x] smoke'lar https web + CA ile PASS
- [x] runbook/security/projectstatus

## Verification Evidence
**Ajan kanıtı** (commit `b2e9473` + `8b111f2`): 6 dosya; `--status` beş satır; web seti SAN'ları;
`--renew-before` CA sabit / `--force` hepsi + geniş restart; https `/` 307→`/en` 200; http 8080 301;
`/healthz` 200; auth-smoke 37 ok (Secure/HttpOnly/SameSite, Origin https, CSRF 403); realm GET https
redirect + post-logout; logout zinciri 302 `https://10.200.0.2/`; 4 smoke PASS; 297/297.

**Lead bağımsız kanıtı**:
- `curl --cacert ca.crt https://10.200.0.2/` → **307** `/en`; `/en` → **200**, `ssl_verify=0`;
  `http://10.200.0.2:8080/` → **301** `https://10.200.0.2/`; `/healthz` → **200**.
- `auth-smoke` (CA, https origin) PASS — P11 rotasyon adımları dahil; oturum çerezlerinde `Secure`
  (script assertion), CSRF 403.
- `keycloak-smoke` PASS; canlı `kirala-web` GET: https redirect'ler + `post.logout.redirect.uris`.
- **INC-52 kanıtı:** canlı istemci bilinçli bozuldu (`redirectUris` yalnız localhost, `postLogout="+"`);
  `keycloak-smoke` → `kirala-web ... senkronlandı` (204) ve GET JSON değerlerini geri yükledi.
- `booking-smoke` PASS, `payment-smoke` PASS; yüksüz tam koşu **297/297**, exit 0.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 2 (client senkronu, locale 307, TLS1.1, leftover 409) |
| Düzeltme turu sayısı | 1 (INC-52 client senkronu lead fix'i) |
| Bulgu gerçek/gürültü | 3 gerçek (realm PUT istemci, 307, leftover 409), 1 ortam kısıtı (TLS1.1) |
| Regresyon | 0 (297/297, 4 smoke PASS) |
| Kaçan hata | 0 (https/301/Secure/realm canlı doğrulandı) |
