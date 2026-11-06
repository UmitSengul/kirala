# Paket P6-B — BFF oturumu + minimal rezervasyon UI'ı

> Şablon: `docs/agent-brief.md`. Spec: `specs/0009-auth-bff.md` §B (AC-10…AC-18).
> Plan: `specs/plans/0009-plan.md` (D-P6-5…D-P6-11). **P6-A merge edilmiş olmalı.**
> Yeni npm bağımlılığı **yok**; OIDC elle yazılır.

## 1. Rol ve kapsam
- **Rol:** Developer (frontend + güvenlik).
- **Görev:** Next.js BFF: OIDC Authorization Code + PKCE, httpOnly oturum çerezleri, booking proxy'si
  (refresh + CSRF), item detayında giriş durumu ve rezervasyon formu, 4 dil, `auth-smoke.sh`.
- **Yazma izni:** `frontend/**`, `scripts/auth-smoke.sh`, `infra/keycloak/realm-kirala.json`
  (yalnız `kirala-web` redirect URI'ları), `deploy/compose/compose.yaml` (yalnız `web` servisi env).
- **Yazma YASAK:** `docs/`, `specs/`, backend servisleri, nginx.
- **Okuma:** `AGENTS.md`, `docs/frontend.md`, `docs/conventions.md`, spec/plan 0009,
  `docs/contracts/openapi/booking.yaml`, `frontend/src/lib/api.ts`, `frontend/src/lib/market.ts`,
  `frontend/src/app/[locale]/items/[id]/page.tsx`, `scripts/keycloak-smoke.sh` (desen).

## 2. Deliverable

### 2.1 OIDC (elle)
- `frontend/src/lib/auth/config.ts`: `AUTH_URL` (tarayıcı origin'i, örn. `http://localhost:3000`),
  `AUTH_KEYCLOAK_ISSUER=<tarayıcı origin'inin Keycloak adresi>` (yalnız `iss` doğrulaması; compose'da
  `http://10.200.0.2:8081/realms/kirala`, laptop dev'de de aynı), `AUTH_CLIENT_ID=kirala-web`,
  ve taşıma adresleri: `AUTH_AUTHORIZE_URL` (tarayıcı, örn. `http://10.200.0.2:8081/realms/kirala/protocol/openid-connect/auth`),
  `AUTH_TOKEN_URL`, `AUTH_JWKS_URL`, `AUTH_END_SESSION_URL` (varsayılan: issuer'a göre; laptop dev'de dış adres,
  compose web'de `http://keycloak:8081/...`).
  D-P6-6: konteynerler host yayın portlarına erişemez; `iss` iç adrestir, taşıma dış adresten yapılır.
- `GET /api/auth/login`:
  - `state`, `nonce`, PKCE `code_verifier` üretir (S256); üçünü **httpOnly**, `SameSite=Lax`,
    `Max-Age=600` çerezlerde tutar (`kirala.state`, `kirala.nonce`, `kirala.verifier`).
  - `returnTo` yalnız `/` ile başlayan ve `//` ile başlamayan yerel yol; aksi halde `/`.
  - Keycloak authorize'a 302 (`scope=openid profile email`).
- `GET /api/auth/callback`:
  - `state` çereziyle birebir eşleşmezse `400` problem+json `auth.state_mismatch`.
  - Kodu `code_verifier` ile değişir; hata → `401 auth.login_failed`.
  - **ID token doğrulanır**: JWKS'ten `kid` ile anahtar, RS256 imza (`crypto.verify`), `iss` = issuer,
    `aud` ⊇ `kirala-web`, `nonce` = çerez, `exp` gelecekte. Hata → `401 auth.login_failed`.
  - `kirala.at`, `kirala.rt`, `kirala.id` httpOnly (+`Max-Age` refresh ömrü kadar) yazılır;
    state/nonce/verifier çerezleri silinir; 302 `returnTo`.
- `POST /api/auth/logout`:
  - Çerezleri siler; discovery'deki `end_session_endpoint`'e `id_token_hint` + `post_logout_redirect_uri`
    (`${AUTH_URL}/`) ile 302. `id_token_hint` yoksa doğrudan `${AUTH_URL}/`.
- Tüm token'lar yalnız sunucuda; yanıt gövdelerinde token yok (AC-12).

### 2.2 Booking proxy
- `frontend/src/app/api/bookings/route.ts` (POST), `.../bookings/[id]/route.ts` (GET),
  `.../bookings/[id]/cancel/route.ts` (POST).
- Ortak `frontend/src/lib/auth/proxy.ts`: `kirala.at` yoksa `401 auth.unauthenticated` (problem+json).
  `Origin` başlığı `AUTH_URL` origin'iyle eşleşmiyorsa `403 auth.csrf` (başlık yoksa da reddet).
  `Authorization: Bearer <at>`, `X-Market`, `Idempotency-Key`, `Content-Type`, `Accept-Language` iletilir;
  gövde olduğu gibi aktarılır. Yanıt durumu + `content-type` + gövde aynen döner.
- Booking 401 dönerse **bir kez** refresh (`grant_type=refresh_token`, `client_id=kirala-web`) denenir;
  yeni access token çereze yazılır, istek tekrarlanır. Refresh başarısızsa çerezler silinir → 401.
- `BOOKING_API_URL` (sunucu tarafı, örn. `http://localhost:5082`).

### 2.3 UI
- `frontend/src/app/[locale]/items/[id]/page.tsx`: oturum çerezini okur; başlıkta giriş/çıkış durumu
  (mevcut `site-header`'a oturum bilgisi geçir veya ayrı bileşen), form görünür.
- `frontend/src/components/booking-form.tsx` (client): tarih aralığı (varsayılan yarın → +3 gün, ISO),
  gönder → `POST /api/bookings`; başarıda id/durum/toplam kartı; `401` → `/api/auth/login?returnTo=<yol>`;
  hata → problem `code` (ör. `availability.conflict`).
- `frontend/messages/{en,de,tr,ru}.json`: `auth` + `booking` anahtarları; eksik çeviri yok.
- `frontend/src/lib/api.ts` değişmez; sayfa fetch'i sunucu tarafında kalır.

### 2.4 Realm + compose
- `infra/keycloak/realm-kirala.json`: `kirala-web` redirect URI'larına `http://localhost:8080/*` **ve**
  `http://10.200.0.2:8080/*` ekle (nginx üzerinden compose web; tarayıcı laptop'tan 10.200.0.2:8080'e
  gider). Mevcut `localhost:3000` ve `*.kirala.test` korunur. Realm dosyası değişikliği ancak
  `keycloak-smoke.sh` PUT'u ile canlıya uygulanır (lead yapar).
- `deploy/compose/compose.yaml` `keycloak`: `KC_HOSTNAME=http://10.200.0.2:8081`,
  `KC_HOSTNAME_STRICT=false`, `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true` (INC-47: refresh iç endpoint'te
  kabul edilsin; iç keşifte `jwks_uri` iç adrese çözülsün).
- `deploy/compose/compose.yaml` `web`: `AUTH_URL=http://10.200.0.2:8080` (tarayıcı laptop'tan nginx'e bu adresten gider; `localhost:8080`
desteklenmez — Origin/CSRF `AUTH_URL` ile birebir olmalı),
  `AUTH_KEYCLOAK_ISSUER=http://10.200.0.2:8081/realms/kirala` (**dış** — ID token `iss`'i authorize
  host'undan gelir, INC-46; token/JWKS iç adreste kalır), `AUTH_CLIENT_ID=kirala-web`,
  `AUTH_AUTHORIZE_URL=http://10.200.0.2:8081/realms/kirala/protocol/openid-connect/auth`,
  `AUTH_TOKEN_URL=http://keycloak:8081/realms/kirala/protocol/openid-connect/token`,
  `AUTH_JWKS_URL=http://keycloak:8081/realms/kirala/protocol/openid-connect/certs`,
  `AUTH_END_SESSION_URL=http://10.200.0.2:8081/realms/kirala/protocol/openid-connect/logout`,
  `BOOKING_API_URL=http://booking:8080`; `depends_on` booking sağlıklı + keycloak sağlıklı.
  `CATALOG_API_URL` korunur.

### 2.5 Smoke — `scripts/auth-smoke.sh`
Env: `WEB_URL` (varsayılan `http://localhost:3000`), `BOOKING_URL` (varsayılan `http://localhost:5082`),
`KC_URL` (varsayılan `http://10.200.0.2:8081`), `KC_ADMIN_PASSWORD`, `KC_USER`, `KC_USER_PASSWORD`.
1. `keycloak-smoke.sh` deseniyle `kirala-smoke` secret'ını admin API'den oku; direct grant ile token al.
2. Booking: token'sız 401 (`auth.unauthenticated`), token'lı 201, başka `sub` ile 404.
3. BFF: `curl -c jar -b jar "$WEB_URL/api/auth/login"` → 302 + `code_challenge_method=S256`;
   Keycloak login sayfasını çek, form `action`'ını ayrıştır, kullanıcı/parola POST et (cookie jar),
   callback'e kadar takip et (`-L`); `kirala.at` çerezi set edilmiş olmalı.
4. `POST $WEB_URL/api/bookings` (Origin: `$WEB_URL`) → 201; oturumsuz (yeni jar) → 401;
   Origin uyuşmazlığı → 403; logout → 302 + `kirala.at` silinmiş.
5. Her adım `ok …`; hata `FAIL: …` + `exit 1`. Token'ları ekrana yazma.

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-10 | smoke adım 3: 302 + `state`/`nonce`/`code_challenge_method=S256`; `returnTo` sınır testi (script) |
| AC-11 | smoke: bozuk state → 400; kod değişimi reddi (HTTP 401, script'te elle bozuk kod) |
| AC-12 | smoke: `Set-Cookie` httpOnly + gövdede token yok |
| AC-13 | smoke adım 4 (201/401) |
| AC-14 | smoke: access çerezini sil + refresh yok → 401; geçerli refresh ile yenileme (script) |
| AC-15 | smoke: logout 302 + çerez silinmiş |
| AC-16 | smoke: Origin uyuşmazlığı → 403 |
| AC-17 | lead UI kontrolü + smoke akışı; 4 dil dosyası `jq` |
| AC-18 | `grep -rn "X-Customer-Id" frontend/ scripts/` → yok |

## 4. Kapılar
```bash
cd frontend && npx tsc --noEmit && npm run build
jq empty frontend/messages/en.json frontend/messages/de.json frontend/messages/tr.json frontend/messages/ru.json
jq empty infra/keycloak/realm-kirala.json
python3 -c "import yaml;yaml.safe_load(open('deploy/compose/compose.yaml'))"
# Laptop dev (Keycloak desktop'ta; laptop `keycloak` adını çözmez → dış adres):
AUTH_URL=http://localhost:3000 AUTH_KEYCLOAK_ISSUER=http://10.200.0.2:8081/realms/kirala \
  AUTH_AUTHORIZE_URL=http://10.200.0.2:8081/realms/kirala/protocol/openid-connect/auth \
  AUTH_TOKEN_URL=http://10.200.0.2:8081/realms/kirala/protocol/openid-connect/token \
  AUTH_JWKS_URL=http://10.200.0.2:8081/realms/kirala/protocol/openid-connect/certs \
  AUTH_END_SESSION_URL=http://10.200.0.2:8081/realms/kirala/protocol/openid-connect/logout \
  BOOKING_API_URL=http://10.200.0.2:5082 CATALOG_API_URL=http://10.200.0.2:5080 npm run dev
# Ayrı terminalde:
WEB_URL=http://localhost:3000 BOOKING_URL=http://10.200.0.2:5082 KC_ADMIN_PASSWORD=change_me ./scripts/auth-smoke.sh
```
Sandbox'tan `10.200.0.2:8081` ve `:5082` erişilebilir (backend testleri oraya bağlanıyor); `auth-smoke`
senin tarafından koşulmalı. Kanıt: smoke çıktısı + `next build` + `tsc --noEmit`. Ekran görüntüsü
tarayıcı olmadığı için alınamaz; bunu raporda **risk/borç** olarak belirt (lead UI'ı ayrıca kontrol eder).
Compose doğrulaması (web healthy + nginx üzerinden login) desktop'ta lead tarafından yapılır.

## 5. Durma koşulları (Kural 0)
- Keycloak login formu curl ile ayrıştırılamıyorsa (JSF farklıysa) → dur, sor; smoke'u "BFF'i atla" diye
  zayıflatma.
- ID token doğrulaması için JWKS erişimi/CORS sorusu → dur.
- `AUTH_URL`/issuer origin uyuşmazlığı (laptop `localhost:3000` vs desktop `10.200.0.2:8081`) → dur, sor.
- Yeni npm bağımlılığı gerekirse → dur, sor (D-P6-5: yok).

## 6. Rapor
```
Değişen dosyalar:
AC↔kanıt:
build: (tsc + next build)
smoke: auth-smoke çıktısı
Mutasyon: çerez kontrolü kaldır → AC-13 kırmızı; Origin kaldır → AC-16 kırmızı; state kaldır → AC-11 kırmızı
UI: ekran görüntüleri (giriş öncesi/sonrası, başarılı rezervasyon, hata)
Açık sorular/riskler:
```
