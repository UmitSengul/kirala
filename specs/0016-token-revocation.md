# 0016 — Token ömrü, refresh rotasyonu ve logout iptali (P11, borç #38)

> Durum: **TASLAK — onay bekliyor** (2026-11-06). Plan: `specs/plans/0016-plan.md` (D-P11-*).
> Borç #38: "Servis token'ı iptal/revocation yok; token ömrü boyunca geçerli".

## Intent
JWT stateless olduğu için **imzalanmış bir access token** süresi dolana kadar geçerlidir; hiçbir servis
"iptal edildi" diyemez. Bugünkü durum:

- Access token ömrü **300 sn** (Keycloak varsayılanı; realm dosyasında **explicit değil** — sessizce değişebilir).
- `revokeRefreshToken=false` → refresh token **rotasyonu yok**; çalınan refresh token oturum boyunca
  (idle 30 dk) yeniden kullanılabilir.
- BFF logout `end_session` ile oturumu kapatıyor; ancak BFF refresh'i **tek uçuş** değil. Rotasyon açılınca
  iki paralel 401 aynı refresh token'la yarışırsa biri "reuse" sayılır ve **oturum iptal edilir** (rastgele logout).

P11 iptal edilebilirliği ** dürüst sınırlarıyla** kurar: ömrü explicit yapar, refresh'i tek kullanımlık
rotasyona çevirir, BFF'te tek uçuş ekler ve logout'un refresh token'ı gerçekten öldürdüğünü kanıtlar.
**Anında access-token iptali (jti denylist) kapsam dışıdır**; kalan pencere ≤300 sn olarak belgelenir.

## Requirements (davranış)
1. `infra/keycloak/realm-kirala.json` explicit token/oturum ayarları (Keycloak 26 alan adları):
   `accessTokenLifespan=300`, `accessCodeLifespan=60`, `revokeRefreshToken=true`,
   `refreshTokenMaxReuse=0`, `ssoSessionIdleTimeout=1800`, `ssoSessionMaxLifespan=36000`.
   Bu dosya `keycloak-smoke.sh` tarafından zaten PUT ediliyor (idempotent); ek araç yok.
2. **Refresh rotasyonu:** her refresh yeni refresh token üretir; eski token geçersizdir. Eski token
   yeniden kullanılırsa token endpoint **400 `invalid_grant`** döner ve Keycloak oturumu iptal eder
   (yenilenen token da geçersiz olur). Bu davranış canlıda doğrulanır; farklıysa DUR ve raporla.
3. **BFF tek uçuş (single-flight):** aynı refresh token için eşzamanlı istekler **tek** refresh grant'i
   paylaşır. Uçuş anahtarı token'ın kendisi değil **SHA-256 özeti**; token/özet loglanmaz; kayıt
   grant bitince silinir. Bu olmadan rotasyon, paralel 401'lerde rastgele logout üretir.
4. **Logout:** mevcut `end_session` akışı korunur (admin API yok). Logout sonrası o oturumun **güncel**
   refresh token'ı ile refresh → **400 `invalid_grant`**; çerezler silinir.
5. **Kalan risk açıkça yazılır:** logout'tan sonra access token en fazla 300 sn daha geçerlidir; bunu
   kapatmak jti denylist gerektirir ve bu paket kapsamı dışıdır (borç olarak kaydedilir).

## Constraints
- Yeni bağımlılık yok; Keycloak 26 alan adları dışında varsayım yok.
- Secret/token değerleri hiçbir çıktıya/log'a yazılmaz (yalnız çerez varlığı, HTTP kodu, token ömrü).
- 297 .NET testi değişmez (kimlik doğrulama kodu değişmiyor); frontend'e dokunulduğu için `tsc` + `next build`.
- Frontend tek uçuş Node runtime'da (`proxy.ts`); yeni bir kütüphane eklenmez (`node:crypto` yeterli).
- Değişiklik canlı realm'e `keycloak-smoke` PUT'u ile uygulanır; mevcut oturumlar yeniden login ister (dev).

## Context (ölçülen)
- Canlı realm: `accessTokenLifespan=300`, `revokeRefreshToken=false`, `refreshTokenMaxReuse=0`,
  `ssoSessionIdleTimeout=1800`, `ssoSessionMaxLifespan=36000` (varsayılanlar).
- `infra/keycloak/realm-kirala.json` bu alanları **içermiyor**; `keycloak-smoke.sh` dosyayı PUT ediyor.
- BFF `lib/auth/proxy.ts:120-151`: upstream 401 → `refreshTokens()` → tekrar forward → `setRefreshedAuthCookies`
  (dönen yeni `refresh_token` çereze yazılıyor; rotasyon için kod hazır).
- `auth-smoke.sh` AC-14: refresh çalışıyor/başarısız yolları; AC-15: logout 302 + çerez silme.
  Eski token replay / paralel refresh / logout-sonrası-refresh senaryoları **yok**.
- Servisler `Kirala.Auth` ile stateless doğruluyor (`ClockSkew=Zero`); bu paket onları değiştirmez.

## Acceptance Criteria
- **AC-1** `keycloak-smoke` sonrası admin `GET /admin/realms/kirala`: `accessTokenLifespan=300`,
  `accessCodeLifespan=60`, `revokeRefreshToken=true`, `refreshTokenMaxReuse=0`,
  `ssoSessionIdleTimeout=1800`, `ssoSessionMaxLifespan=36000`.
- **AC-2** BFF login sonrası access token çerezi çözüldüğünde `exp - iat = 300` (±1 sn).
- **AC-3** Direct-grant oturumuyla: refresh → yeni refresh token (≠ eski); **eski** token ile refresh →
  **400 `invalid_grant`**; reuse sonrası **yeni** token ile refresh → **400** (oturum iptal edildi).
- **AC-4** BFF logout: 302 `end_session` + üç çerez silinir; logout **öncesi** o oturumun güncel refresh
  token'ı ile refresh → **400 `invalid_grant`**.
- **AC-5** Aynı BFF oturumu, geçersiz access + geçerli refresh ile **iki paralel** proxy isteği → ikisi de
  **201**; refresh token çerezi tek yeni değer (tek uçuş; reuse tespiti tetiklenmez).
- **AC-6** Regresyon: `auth-smoke` PASS (AC-10…AC-16 korunur), `keycloak-smoke` PASS, `booking-smoke` PASS,
  `payment-smoke` PASS; `dotnet test Kirala.slnx` **297/297**; `tsc --noEmit` 0; `next build` başarılı.
- **AC-7** Doküman: `docs/security.md` token ömrü/rotasyon/logout ve kalan ≤300 sn pencere;
  `docs/runbook.md` "oturum/token iptali" bölümü; `docs/projectstatus.md` borç #38 kapanışı.

### Sınır değerleri (kanıtta ayrıca)
- `exp - iat` tam 300 sn; 300 sn'yi aşan access token yok.
- Access token süresi dolmuş + refresh geçerli → tek refresh ile 201 (AC-14 korunur).
- Eski refresh token tam bir kez kullanılmışken replay → 400; ikinci replay de 400 (idempotent hata).
- Logout iki kez → ikisi de 302/400? (ikinci logout id_token'sız olabilir; davranış raporlanır).
- Paralel istek sayısı 2; tek grant kanıtı "ikisi de 201" + eski token'ın sonradan 400 vermesi.

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.

## Definition of Done
- [ ] AC-1…AC-7 kanıtlı; 297 test korunur; frontend build yeşil
- [ ] `realm-kirala.json` alanları + `keycloak-smoke` PUT sonrası canlı doğrulama
- [ ] BFF tek uçuş + rotasyon + logout iptali canlı kanıt (auth-smoke yeni adımlar)
- [ ] `docs/security.md` + `docs/runbook.md` + `docs/projectstatus.md` (#38 kapanışı, kalan pencere borcu)

## Verification Evidence
- (P11 tamamlanınca doldurulacak)

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | |
| Düzeltme turu sayısı | |
| Bulgu gerçek/gürültü | |
| Regresyon | |
| Kaçan hata | |
