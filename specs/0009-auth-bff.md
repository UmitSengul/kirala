# 0009 — Kimlik: JWT ile müşteri, BFF oturumu (P6)

> Durum: **P6-A + P6-A2 + P6-B uygulandı** (rev 3, 2026-11-06; tag `p6a`/`p6a2`/`p6b`) — tüm AC'ler kapandı; UI ekran görüntüsü borç #36 (plan: `specs/plans/0009-plan.md`, D-P6-*).
> Bu dilim, P3'te bilerek bırakılan kimlik borcunu (#15) kapatır: `X-Customer-Id` başlığı
> **kaldırılır**, müşteri kimliği yalnız Keycloak token'ının `sub` claim'inden gelir ve
> tarayıcı token'ı hiç görmez (BFF oturum çerezi).

## Intent
Bugün rezervasyon kimliği istemcinin gönderdiği `X-Customer-Id` başlığından geliyor; herkes başkasının
kimliğine bürünüp rezervasyon açabilir, iptal edebilir. Bu, platformun para ve kişisel veri taşıyan tek
yazma yolunda **kimlik doğrulaması yok** demek. P6 bunu kapatır: müşteri Keycloak'ta giriş yapar, tarayıcı
yalnız httpOnly oturum çerezi taşır, BFF sunucu tarafında Bearer token'ı ekler; servisler token'ı
imza/issuer/audience/rol açısından doğrular ve sahiplik filtresini `sub` üzerinden uygular.

Başarı: token'sız rezervasyon **401**; başka müşterinin rezervasyonu **404**; `X-Customer-Id` gönderilse
bile kimlik değişmez; tarayıcıda access/refresh token görünmez; BFF üzerinden uçtan uca rezervasyon çalışır.

Bilinçli olarak yapılmayacak: servisler arası client-credentials kimliği (P6-C, ayrı spec), kısmi iade
(#25), iade çökme penceresi (#26), satıcı/`vendor_id` yetkisi, `market_id` claim'i (pazar hâlâ `X-Market`
başlığından), "rezervasyonlarım" listesi (Booking'de list ucu yok), sosyal giriş/MFA, parola sıfırlama UI'ı.

## Requirements (davranış)
- Rezervasyon uçları (`POST /api/bookings`, `GET/POST /api/bookings/{id}`) **Bearer token zorunlu** kılar.
- Token yoksa 401 `auth.unauthenticated`; imza/süre/issuer/audience hatasında 401 `auth.invalid_token`;
  `sub` UUID değilse 401 `auth.invalid_principal`; `customer` rolü yoksa yazma 403 `auth.forbidden`.
- Kimlik **yalnız** token `sub`'dan gelir; `X-Customer-Id` başlığı yok sayılır (kabul edilmez).
- Sahiplik: başka müşterinin rezervasyonu detayda ve iptalde **404** (varlık sızdırmaz).
- Idempotency anahtarı müşteri başına kapsanır: aynı anahtar farklı `sub` ile yeni rezervasyon üretir.
- BFF tarayıcı oturumunu httpOnly çerezle tutar; token'lar tarayıcıya/Javascript'e verilmez.
- BFF yalnız rezervasyon uçlarını proksiler; Catalog/Availability/Search okuma uçları **anonim** kalır.
- Oturum yokken BFF proxy 401 döner; access token süresi dolmuşsa bir kez refresh dener, başarısızsa
  çerezleri temizleyip 401 döner.
- Çıkışta çerezler temizlenir ve Keycloak oturumu `id_token_hint` ile kapatılır.
- Item detay sayfasında giriş/çıkış durumu ve tarih aralığı seçip rezervasyon yapan minimal form vardır;
  metinler 4 dilde (en/de/tr/ru) tanımlıdır.

## Constraints
- **Kimlik:** Keycloak 26, `kirala` realm, `kirala-api` audience, roller `customer/support/admin`.
- **JWT doğrulama:** RS256, JWKS; yalnız `Microsoft.AspNetCore.Authentication.JwtBearer` (yeni NuGet yok).
- **BFF:** Next.js 16 route handlers; OIDC Authorization Code + PKCE **elle** (yeni npm bağımlılığı yok).
- **Çerez:** `HttpOnly`, `SameSite=Lax`, üretimde `Secure`; token'lar yalnız sunucu tarafında.
- **CSRF:** durum değiştiren proxy yollarında `Origin` kontrolü + SameSite.
- **Zaman:** `TimeProvider`; `DateTime.UtcNow` yasak. Testlerde sabit/negatif ömürlü token.
- **Hata gövdesi:** RFC 7807 + `code` (+ `errors` yalnız alan doğrulamasında).
- **Smoke:** docker sandbox'ta yok; Keycloak/BFF doğrulaması desktop + laptop'ta koşulur.
- **KAPSAM DIŞI:** P6-C servis kimliği, satıcı yetkisi, MFA, parola sıfırlama, rezervasyon listesi, `market_id` claim'i.

## Context
- ADR-0002 (senkron/asenkron), ADR-0005 (dil IP'den türetilmez).
- P2-B: `infra/keycloak/realm-kirala.json` — istemciler (`kirala-web` public + PKCE, `kirala-smoke` dev,
  `kirala-api` bearer-only) ve roller hazır; P6 realm'i **yalnız** gerekli redirect URI ile genişletir.
- P3-A2: `docs/tasks/P3-A2-booking-surface.md` — `X-Customer-Id` kararı (D-P3-2), "P6'da JWT `sub`" sözü.
- Sözleşme: `docs/contracts/openapi/booking.yaml` — `bearerAuth` güvenlik şeması + 401/403.
- `docs/security.md` — kimlik hedefi (tarayıcıda token yok, BFF çerezi).

## Acceptance Criteria

### A. Booking JWT (P6-A)
| ID | Kriter (tek başına test edilebilir) | Test |
|---|---|---|
| AC-1 | Token yoksa üç rezervasyon ucunun tamamı `401 auth.unauthenticated` döner; `WWW-Authenticate: Bearer` başlığı vardır | `AuthTests.AC_1_tokensiz_401` |
| AC-2 | Geçersiz imza, yanlış issuer, yanlış audience ve süresi geçmiş token `401 auth.invalid_token`; dördü de aynı kodu döner | `AuthTests.AC_2_gecersiz_token_401` |
| AC-3 | `sub` yok veya UUID değil → `401 auth.invalid_principal` | `AuthTests.AC_3_sub_uuid_degil` |
| AC-4 | `customer` rolü olmayan geçerli token ile `POST` → `403 auth.forbidden`; `GET`/iptal sahiplikle çalışır | `AuthTests.AC_4_rol_yok_403` |
| AC-5 | Kimlik token `sub`'dan gelir: `X-Customer-Id` başlığı başka bir UUID taşısa bile rezervasyonun `customer_id`'si `sub` olur | `AuthTests.AC_5_baslik_yok_sayilir` |
| AC-6 | A token'ı ile oluşturulan rezervasyon B token'ı ile detayda/iptalde `404` (sahiplik) | `AuthTests.AC_6_baska_musteri_404` |
| AC-7 | Aynı `Idempotency-Key` farklı `sub` ile → iki ayrı rezervasyon (201+201); aynı `sub` ile → 200 + aynı id | `AuthTests.AC_7_idempotency_musteri_bazli` |
| AC-8 | Geçerli token + geçerli gövde akışı bozulmaz: 201, `Confirmed` (fake payment senkron), hold alınır | `AuthTests.AC_8_mutlu_yol` |
| AC-9 | `docs/contracts/openapi/booking.yaml`: üç uçta `bearerAuth`, 401/403 Problem yanıtları tanımlı | `AuthContractTests.AC_9_openapi` |

### B. BFF oturumu (P6-B)
| ID | Kriter | Test |
|---|---|---|
| AC-10 | `GET /api/auth/login` → Keycloak authorize'a 302; `state`, `nonce`, PKCE `code_verifier` httpOnly çerezde, `code_challenge_method=S256`; `returnTo` yalnız yerel yol kabul eder (`//evil.com`, `http://evil` reddedilir) | `auth-smoke.sh` (+ birim testi yok, mutation) |
| AC-11 | Callback: `state` uyuşmazsa `400 auth.state_mismatch`; kod değişimi veya ID token doğrulaması (imza, issuer, audience, nonce) başarısızsa `401 auth.login_failed` | `auth-smoke.sh` |
| AC-12 | Callback başarılıysa access/refresh/id token **httpOnly** çerezlerde saklanır, tarayıcıya token gövdesi dönmez, 302 `returnTo`'ya gider | `auth-smoke.sh` |
| AC-13 | Oturum çerezi yokken `POST /api/bookings` (BFF) → `401 auth.unauthenticated`; varken Booking'e Bearer + `X-Market` + `Idempotency-Key` iletilir ve 201 gövdesi aynen döner | `auth-smoke.sh` |
| AC-14 | Access token süresi dolmuşsa proxy bir kez refresh dener; refresh başarısızsa çerezler silinir ve 401 döner | `auth-smoke.sh` |
| AC-15 | `POST /api/auth/logout` çerezleri siler, Keycloak `end_session` adresine `id_token_hint` ile 302 yapar | `auth-smoke.sh` |
| AC-16 | CSRF: `Origin` başlığı uygulama origin'iyle uyuşmayan durum değiştiren istek `403 auth.csrf` | `auth-smoke.sh` |
| AC-17 | Item detay sayfası giriş durumunu gösterir (giriş/çıkış), oturum yokken "giriş yap" yönlendirmesi verir; form tarih aralığıyla rezervasyon oluşturur ve sonucu gösterir; tüm metinler 4 dilde | `auth-smoke.sh` + lead UI kontrolü |
| AC-18 | Catalog/Availability/Search okuma uçları anonim kalır; `X-Customer-Id` hiçbir yerde kullanılmaz (kod + smoke) | `AuthTests` + grep kanıtı |

### Sınır değerleri (testte ayrıca)
| Alan | Değerler |
|---|---|
| token | yok, boş `Bearer `, imza bozuk, süresi 1 sn geçmiş, `aud=other`, `iss=other`, `sub` boş/`abc` |
| rol | `customer`, `support`, `admin`, rol yok |
| `Idempotency-Key` | aynı `sub` ×2, farklı `sub` ×2 |
| `returnTo` | `/items/1`, `//evil.com`, `http://evil.com`, `/%2F%2Fevil.com` |
| `Origin` | yok, aynı origin, `https://evil.test` |
| çerez | oturum yok, geçerli, access süresi geçmiş + refresh geçerli, ikisi de geçersiz |

## Revizyonlar
| Rev | Tarih | Değişiklik | Neden |
|---|---|---|---|
| 1 | 2026-11-05 | İlk taslak | — |
| 2 | 2026-11-06 | AC-8 `Confirmed` olarak düzeltildi; P6-A uygulandı (267/267 + canlı smoke) | Fake payment senkron; spec yanlış varsayım |
| 3 | 2026-11-06 | D-P6-6 rev 3: `KC_HOSTNAME` yok, Booking iki issuer kabul eder | Login formu iç adrese sabitlenince tarayıcı kırılıyor (INC-44) |

## Definition of Done
- [x] P6-A: AC-1…AC-9 + AC-18 testli/canlı smoke'lı ve yeşil (268/268; AC-2 ikinci issuer dahil)
- [x] P6-B: AC-10…AC-17 smoke'lı ve yeşil (`auth-smoke` laptop dev + compose)
- [x] Mevcut 257 test korunur (Booking testleri gerçek RS256 test issuer'ı kullanır)
- [x] Sınır değerler testte (state/returnTo/Origin/refresh yolları; BFF için `auth-smoke` adımları)
- [x] `booking.yaml` sözleşmesi + `docs/security.md` uyumlu (BFF: `auth.*` problem kodları, çerez politikası)
- [x] Mutasyon kanıtı: auth'u kaldır → AC-1 kırmızı; sahiplik filtresini kaldır → AC-6 kırmızı; BFF çerez kontrolü → AC-13 kırmızı; Origin kontrolü → AC-16 kırmızı; `state` eşleşmesi → AC-11 kırmızı
- [x] Kanıt paketi tamam (ekran görüntüsü hariç — borç #36)

## Verification Evidence
- Build/test çıktısı: P6-A — `dotnet build` 0 hata; `dotnet test Kirala.slnx` **267/267** (Booking 93).
- Mutasyon notu: P6-A — `.RequireAuthorization()` kaldırıldı → `AC_1_tokensiz_401` kırmızı;
  sahiplik `CustomerId` filtresi kaldırıldı → `AC_6_baska_musteri_404` kırmızı (lead bağımsız yeniden koştu).
- Smoke: `scripts/booking-smoke.sh` (token'lı) desktop'ta **PASS** — 401/201/200/409/404/404/200/200;
  canlı `iss=http://keycloak:8081/realms/kirala`, DB `customer_id` = token `sub`. `auth-smoke.sh` P6-B'de.
- P6-A2 (D-P6-6 rev 3): `KC_HOSTNAME` kaldırıldı; Booking iki issuer kabul eder (iç `keycloak:8081`, dış `10.200.0.2:8081`).
  268/268, merge `8cae8b8`, tag `p6a2`; booking imajı main'den derlenip yeniden başlatıldı, `keycloak-smoke` + `booking-smoke` **PASS**.
- P6-B: `next build` + `tsc --noEmit` temiz; `scripts/auth-smoke.sh` laptop dev'te **PASS** ve compose
  (`WEB_URL=http://10.200.0.2:8080`) üzerinden **PASS** — gerçek Keycloak login formu, PKCE S256, httpOnly
  `kirala.at/rt/id`, gövdede token yok, 401→refresh→201, CSRF 403, logout `end_session`.
- P6-B mutasyonları (lead koştu): çerez kontrolü kaldırıldı → `BFF oturumsuz` kırmızı (401 yerine
  `auth.invalid_token`); Origin kontrolü kaldırıldı → `BFF CSRF` kırmızı (201 döndü); `state` eşleşmesi
  kaldırıldı → `BFF callback bozuk state` kırmızı (401). Her mutasyon geri alındı, smoke yeniden PASS.
- Compose kimlik yapılandırması: `KC_HOSTNAME=http://10.200.0.2:8081` + `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true`;
  BFF `AUTH_KEYCLOAK_ISSUER` dış adres, token/JWKS iç adres (INC-46/47). `booking-smoke` + `keycloak-smoke` PASS.
- Ekran görüntüsü (UI): item detay — giriş öncesi/sonrası + rezervasyon sonucu

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | |
| Düzeltme turu sayısı | |
| Bulgu gerçek/gürültü | |
| Regresyon | |
| Kaçan hata | |
