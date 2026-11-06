# 0016 — Token ömrü, refresh rotasyonu ve logout iptali (P11, borç #38)

> Durum: **KAPANDI** (2026-11-06 12:45; merge `cb9f2e2`, tag `p11`). Plan: `specs/plans/0016-plan.md` (D-P11-*).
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
- rev 2 (2026-11-06): uygulama sapmaları — AC-1 kontrolü `auth-smoke` içine kondu (`keycloak-smoke.sh`
  yazma izni dışındaydı, kendisi PASS); AC-4 logout'u ile mevcut AC-15 logout'u aynı Keycloak oturumunu
  paylaşıyor (ikinci logout da 302 + çerez silme verdi); worktree'de `frontend/node_modules` hardlink kopya
  (Turbopack symlink'i reddetti; commit dışı). AC-5 kanıtı iki yanıtın `Set-Cookie: kirala.rt` değerinin
  birebir aynı olmasıyla güçlendirildi.

## Definition of Done
- [x] AC-1…AC-7 kanıtlı; 297 test korunur; frontend build yeşil
- [x] `realm-kirala.json` alanları + `keycloak-smoke` PUT sonrası canlı doğrulama
- [x] BFF tek uçuş + rotasyon + logout iptali canlı kanıt (auth-smoke yeni adımlar)
- [x] `docs/security.md` + `docs/runbook.md` + `docs/projectstatus.md` (#38 kapanışı, kalan pencere borcu)

## Verification Evidence
**Ajan kanıtı** (commit `38675e6`): yalnız 3 dosya; realm 6 alan; `auth-smoke` 3× PASS; keycloak-smoke,
booking-smoke, payment-smoke PASS; `dotnet test` 297/297 (desktop, paylaşılan Postgres/Rabbit/Mongo);
`tsc --noEmit` 0; `next build` OK. Canlı realm GET: `{accessTokenLifespan:300, accessCodeLifespan:60,
revokeRefreshToken:true, refreshTokenMaxReuse:0, ssoSessionIdleTimeout:1800, ssoSessionMaxLifespan:36000}`.

**Lead bağımsız kanıtı** (kendi komutları, script'in iç mantığından bağımsız):
- Realm GET (admin API): 6 alan birebir yukarıdaki değerlerde.
- Direct-grant probe: `exp-iat=300`; refresh → yeni rt (≠ eski); eski rt replay → `invalid_grant`;
  reuse sonrası yeni rt → `invalid_grant` (oturum iptal edildi).
- Keycloak logout (refresh_token grant, 204) sonrası aynı rt → `invalid_grant`.
- `keycloak-smoke.sh` PASS — realm PUT 204 + istemci/rol/token kontrolleri.
- `auth-smoke.sh` PASS — AC-1/2/3/4/5 satırları + AC-10…AC-16 korunmuş; BFF logout 302 + 3 çerez silme,
  logout sonrası güncel rt `invalid_grant`, paralel 2 istek 201/201 + tek yeni rt çerezi, `exp-iat=300`.
- **Mutasyon:** `proxy.ts`'te tek uçuş kaldırıldı (`refreshTokensSingleFlight` → `refreshTokens`) ve web
  imajı yeniden derlendi → `auth-smoke` AC-5 **401 `auth.invalid_token`** ile kırmızı; kod geri alınıp
  imaj yeniden derlenince aynı adım **201/201** yeşil.
- `booking-smoke` PASS, `payment-smoke` PASS (HTTPS + `CA_FILE`).
- Tam süit lead koşusu: **297/297** (4+16+66+44+64+103), exit 0.
- Çıktılarda token/secret değeri yok; yalnız kod, hata adı, `exp-iat`, varlık bilgisi.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 2 (rev 2: AC-1 yeri, çift logout, node_modules) |
| Düzeltme turu sayısı | 0 (ajan teslimi doğrudan; lead yalnız mutasyon + doküman) |
| Bulgu gerçek/gürültü | 2 gerçek (AC-1 konumu, çift logout semantiği), 1 süreç notu (node_modules hardlink) |
| Regresyon | 0 (297/297, 4 smoke PASS) |
| Kaçan hata | 0 (logout/rotasyon/parallel canlı kanıtlandı; tek uçuş mutasyonla sınandı) |
