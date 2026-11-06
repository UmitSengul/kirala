# Paket P16 — BFF oturum deposu: Redis + opak `sid` çerezi

> Şablon: `docs/agent-brief.md`. Spec: `specs/0022-bff-session-store.md` (AC-1…AC-8).
> Plan: `specs/plans/0022-plan.md` (D-P16-1…7). **P15 merge edilmiş olmalı** (main `p15`, docs `86f6c13`).
> Yeni bağımlılık: `redis` (onaylandı). .NET tarafı **değişmez**.

## 1. Rol ve kapsam
- **Görev:** BFF oturumunu çerezdeki 3 JWT'den Redis destekli `sid`'e taşı; callback başlığını ~4 KB'dan
  ~0.3 KB'a indir; refresh'i Redis kilidiyle tek uçuş yap; logout'ta oturumu sil; `auth-smoke`'u güncelle.
- **Yazma izni (yalnız bunlar):**
  - `frontend/src/lib/auth/session-store.ts` (**yeni**), `frontend/src/lib/auth/cookies.ts`,
    `frontend/src/lib/auth/session.ts`, `frontend/src/lib/auth/proxy.ts`, `frontend/src/lib/auth/config.ts`
    (yalnız `REDIS_URL` alanı), `frontend/src/lib/auth/oidc.ts` (yalnız gerekirse: id_token alanı),
    `frontend/src/app/api/auth/callback/route.ts`, `frontend/src/app/api/auth/logout/route.ts`,
    `frontend/src/app/[locale]/bookings/page.tsx`, `frontend/src/middleware.ts` (yalnız eski çerez temizliği
    gerekiyorsa), `frontend/package.json` + lockfile (`redis`), `deploy/compose/compose.yaml` (yalnız `web`
    servisi: `REDIS_URL` + `depends_on: redis healthy`), `scripts/auth-smoke.sh`.
- **Yazma YASAK:** `docs/`, `specs/`, `src/Services/**`, `tests/**`, `infra/**`, diğer `deploy/` dosyaları,
  `frontend/src/app/[locale]` altındaki diğer sayfalar, `frontend/messages/**`, `deploy/compose/.env`.
- **Okuma:** `AGENTS.md`, spec/plan 0022, `frontend/src/lib/auth/*`, `frontend/src/app/api/**`,
  `frontend/src/app/[locale]/bookings/page.tsx`, `frontend/src/middleware.ts`, `deploy/compose/compose.yaml`,
  `scripts/auth-smoke.sh`, `docs/runbook.md` (P6-B/P11/P12-B bölümleri).

## 2. Deliverable

### 2.1 `session-store.ts` (yeni)
- `createClient({ url: process.env.REDIS_URL ?? "redis://redis:6379" })` singleton (`globalThis` üzerinde
  tut; Next dev/HMR'de yeniden bağlanmayı önle). Yalnız `runtime = "nodejs"` yollarında kullanılır.
- Tipler: `SessionRecord { at, rt, id, atExp, createdAt }`.
- API: `newSessionId()` (32 bayt → base64url), `readSession(sid)`, `writeSession(sid, record, ttlSeconds)`,
  `touchSession(sid, ttlSeconds)`, `deleteSession(sid)`, `acquireRefreshLock(sid, ms)`,
  `releaseRefreshLock(sid)`, `waitForNewAccessToken(sid, oldAt, timeoutMs)`.
- Hata yönetimi: Redis hatası `SessionStoreUnavailable` sınıfına sarılır (çağıran 503 üretir).

### 2.2 `cookies.ts`
- `SID_COOKIE = "kirala.sid"`; `ACCESS_COOKIE/REFRESH_COOKIE/ID_COOKIE` sabitleri `LEGACY_*` olarak kalır
  (temizlik için) ama **yazılmaz**. `setSessionCookie(response, sid, maxAge)`, `clearSessionCookie`,
  `clearLegacyCookies` (at/id/rt Max-Age=0). Geçici OIDC çerezleri (state/nonce/verifier) aynı kalır.

### 2.3 `callback/route.ts`
- Kod → token → ID token doğrulama (mevcut `exchangeCode`/`verifyIdToken` aynı) →
  `sid = newSessionId()` → `writeSession` (TTL = `tokenMaxAge`) → `setSessionCookie` → geçici çerezler silinir →
  `302 returnTo`. `id_token` Redis'te saklanır (logout hint; çereze yazılmaz).
- Eski `kirala.at/rt/id` varsa `clearLegacyCookies` (AC-7).

### 2.4 `proxy.ts`
- `sid` yok → 401 `auth.unauthenticated`. Oturum yok → 401 + `clearSessionCookie`.
- Booking 401 VEYA `atExp` ≤ now+5 sn → refresh: `acquireRefreshLock` → kazanan `refreshTokens(rt)` →
  `writeSession` (yeni at/rt + `id` yanıtta varsa) → `setSessionCookie` (kayan) → kilidi bırak.
  Kaybeden: `waitForNewAccessToken` (≤3 sn) → yeni `at` ile tekrar dene; olmazsa 401 + çerez silme.
- Refresh hatası → `deleteSession` + 401 (mevcut davranışın oturum karşılığı).
- Redis hatası → **503 `auth.unavailable`** (`problemResponse(503, "auth.unavailable")`; ProblemDetails
  üretimi mevcut deseni izler).

### 2.5 `session.ts` ve `bookings/page.tsx`
- `getSession()`: `sid` → `readSession` → `id` claim'lerinden ad/e-posta (mevcut base64url çözümü korunur ama
  kaynak çerez değil oturum kaydı). Redis hatasında `{ signedIn: false }` **değil**: sayfa hata paneli
  göstermeli; `getSession` `SessionStoreUnavailable` fırlatır, sayfa yakalar (mevcut hata paneli + retry).
- `page.tsx`: Bearer = oturumdaki `at`; access süresi dolmuşsa sayfa sunucu tarafında refresh **etmez**
  (proxy deseniyle aynı değil — RSC'de yazma yok); 401'de mevcut "oturum süresi doldu" paneli.
  (`atExp` ≤ now ise doğrudan 401 paneli — dürüst davranış; kullanıcı bir sonraki istekte proxy ile yeniler.)

### 2.6 `logout/route.ts`
- `sid` → `readSession` → `id` varsa `end_session` URL'ine `id_token_hint` → `deleteSession(sid)` →
  `clearSessionCookie` + `clearLegacyCookies` → 302.

### 2.7 compose (yalnız `web`)
- `environment`: `REDIS_URL: redis://redis:6379`
- `depends_on`: `redis: { condition: service_healthy }` (mevcut bağımlılıklar korunur)

### 2.8 `scripts/auth-smoke.sh`
- `kirala.at/rt/id` yerine **tek** `kirala.sid` çerezi: varlık, `HttpOnly`, `Secure`, `SameSite=Lax`,
  değer uzunluğu ≤100 ve JWT biçimli **değil**. Callback yanıtında token yok (gövde + başlık taraması).
- Callback yanıt başlık boyutu **≤1024 bayt** ölçümü (AC-2) — yeni adım, PASS/FAIL satırı.
- Proxy/refresh/logout adımları `sid`'e uyarlanır; **iki paralel istek** adımı `invalid_grant`/401
  görmemeli (AC-4).
- Eski çerez senaryosu: yalnız `kirala.at` gönderen istek → 401 + çerez silme (AC-7).
- Redis kapalı senaryosu `REDIS_DOWN=1` ile opsiyonel bölüm (AC-6): `/api/bookings` → 503 `auth.unavailable`.

### 2.9 Kapılar
```bash
(cd frontend && npm install --no-audit --no-fund redis && npx tsc --noEmit && npm run build)
# .NET kodu değişmedi; yine de lead 301/301 koşacak (ajan koşmak zorunda değil, laptop'ta süit yavaş)
bash -n scripts/auth-smoke.sh
# canlı doğrulama lead'de: web imajı yeniden derlenir, auth-smoke + booking-smoke + sayfa
```
Worktree notu: `frontend/node_modules` yoksa main checkout'tan hardlink kopya; `npm install` lockfile'ı
günceller, commit'e **package-lock.json** dahil.

## 3. AC ↔ kanıt
| AC | Kanıt | Kim |
|---|---|---|
| AC-1 tek sid çerezi, ≤100 bayt | auth-smoke adımı + set-cookie taraması | ajan + lead |
| AC-2 callback başlığı ≤1024 | auth-smoke ölçümü | ajan + lead |
| AC-3 oturum/401 | auth-smoke proxy adımları | lead |
| AC-4 tek uçuş refresh | auth-smoke paralel adımı (`invalid_grant` yok) | lead |
| AC-5 logout anında | auth-smoke logout adımı + Redis `EXISTS` | lead |
| AC-6 fail-closed 503 | `REDIS_DOWN=1` adımı | lead |
| AC-7 eski çerez | auth-smoke eski çerez adımı | lead |
| AC-8 regresyon | 301/301 + tsc/build + booking-smoke + sayfa | lead |

## 4. Notlar
- Eski çerezle gelen oturumlar **bir kez** yeniden giriş yapar (D-P16-6) — runbook'a lead yazacak.
- `redis` paketi `npm ci` ile imaja girer; `frontend/Dockerfile` değişmez (lockfile yeterli).
- Kanıt raporunda: diff özeti, `tsc`/`build` çıktısı, `bash -n`, ve canlı doğrulanmayan maddeler.
- Commit atma; lead commit'leyecek. Şüphedeysen dur ve sor (Kural 0).
