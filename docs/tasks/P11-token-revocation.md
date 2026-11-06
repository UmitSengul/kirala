# Paket P11 — Token ömrü, refresh rotasyonu ve logout iptali (#38)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0016-token-revocation.md` (AC-1…AC-7).
> Plan: `specs/plans/0016-plan.md` (D-P11-1…D-P11-6). **P10 merge edilmiş olmalı** (main `p10`).
> Yeni bağımlılık **yok**.

## 1. Rol ve kapsam
- **Görev:** realm token/oturum ayarlarını explicit yap; BFF refresh'ini tek uçuşlu hale getir; rotasyon ve
  logout iptalini `auth-smoke` ile kanıtla. Anında access-token iptali (denylist) **kapsam dışı**.
- **Yazma izni:** `infra/keycloak/realm-kirala.json`, `frontend/src/lib/auth/proxy.ts`,
  `scripts/auth-smoke.sh`.
- **Yazma YASAK:** `docs/`, `specs/`, diğer servisler (`src/`), testler, `deploy/`, diğer script'ler.
- **Okuma:** `AGENTS.md`, spec/plan 0016, `frontend/src/lib/auth/{oidc,proxy,cookies}.ts`,
  `scripts/keycloak-smoke.sh`, `scripts/auth-smoke.sh`, `docs/security.md`.

## 2. Deliverable
### 2.1 `infra/keycloak/realm-kirala.json`
Realm köküne ekle (mevcut alanları bozma): `accessTokenLifespan: 300`, `accessCodeLifespan: 60`,
`revokeRefreshToken: true`, `refreshTokenMaxReuse: 0`, `ssoSessionIdleTimeout: 1800`,
`ssoSessionMaxLifespan: 36000`. JSON geçerli kalmalı.

### 2.2 `frontend/src/lib/auth/proxy.ts`
- Aynı refresh token için eşzamanlı isteklerde **tek** `refreshTokens()` çağrısı: modül düzeyinde Map,
  anahtar `SHA-256(refresh token)` (`node:crypto`), `finally` ile sil.
- Bekleyen istek aynı promise'i await eder; sonuç tüm çağıranlara aynı yeni token'ları verir.
- Token/özet log'a yazılmaz; hata davranışı mevcutla aynı (refresh başarısız → 401 + çerez silme).
- Rotasyon zaten `setRefreshedAuthCookies` ile yeni `refresh_token`'ı çereze yazıyor; gerekirse doğrula.

### 2.3 `scripts/auth-smoke.sh`
Mevcut AC-10…AC-16 adımlarını **bozmadan** yeni adımlar ekle:
- AC-1/AC-2: token endpoint/çerezden access token payload'ı çöz (`exp-iat=300`); realm alanları admin
  `GET /admin/realms/kirala` ile doğrulanabilir (admin token zaten var).
- AC-3: direct-grant oturumu (`kirala-smoke` + demo kullanıcı) ile refresh → yeni rt; eski rt replay → 400
  `invalid_grant`; reuse sonrası yeni rt → 400 (oturum iptali; farklıysa DUR/raporla).
- AC-4: BFF logout **öncesi** o oturumun güncel refresh token'ı yakalanır; logout sonrası refresh → 400.
- AC-5: geçersiz access + geçerli refresh ile **iki paralel** proxy isteği → ikisi de 201; rt çerezi tek
  yeni değer.
- Sır politikası: token değerleri ekrana yazılmaz; yalnız varlık/kod/exp-iat.
- Çıkış: tüm adımlar geçerse `SMOKE PASS`.

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | `keycloak-smoke` → admin GET (6 alan beklenen değer) |
| AC-2 | login sonrası `kirala.at` payload `exp-iat=300` |
| AC-3 | direct-grant: refresh → yeni rt; eski rt → 400; yeni rt → 400 |
| AC-4 | logout 302 + çerez silme; logout öncesi güncel rt → 400 |
| AC-5 | iki paralel proxy isteği → 201/201; tek yeni rt |
| AC-6 | auth-smoke/keycloak-smoke/booking-smoke/payment-smoke PASS; 297/297; tsc 0; next build |
| AC-7 | Doküman lead'de (ajan yazmaz) |

## 4. Kapılar
```bash
jq empty infra/keycloak/realm-kirala.json
(cd frontend && npx tsc --noEmit && npm run build)
KC_URL=http://10.200.0.2:8081 KC_ADMIN_PASSWORD=change_me ./scripts/keycloak-smoke.sh   # desktop'ta
WEB_URL=http://10.200.0.2:8080 BOOKING_URL=http://10.200.0.2:5082 \
  KC_ADMIN_PASSWORD=change_me ./scripts/auth-smoke.sh                                   # desktop'ta (P8-C sonrası https)
dotnet test Kirala.slnx   # 297/297 (kimlik kodu değişmiyor)
```
Not: `auth-smoke`/`keycloak-smoke` desktop'ta koşulur (laptop'ta docker yok); komutları raporda birebir ver.

## 5. Durma koşulları (Kural 0)
- Rotasyon sonrası Keycloak beklendiği gibi davranmazsa (reuse oturumu iptal etmiyorsa) **dur, raporla**.
- Tek uçuş için `node:crypto`/`crypto.subtle` kullanılamıyorsa **dur, sor**.
- Realm PUT mevcut oturumları düşürüp smoke'ları kırıyorsa **dur, raporla**.
- Değişiklik `docs/`, `specs/` veya servis koduna taşmak zorunda kalırsa **dur, sor**.
- Süit 297'den farklı çıkarsa (flake dışında) **dur, raporla** (INC-50 flake'i tek başına PASS ile ayrıştır).

## 6. Rapor
`git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0016/P11]`), AC↔kanıt tablosu,
komut çıktıları (realm GET, exp-iat, replay/logout/paralel sonuçları), sapmalar/riskler.
Secret/token yazma; yalnız kod, süre ve varlık bilgisi.
