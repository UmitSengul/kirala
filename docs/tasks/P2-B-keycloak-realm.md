# Paket P2-B — Keycloak realm (kimlik, rol, istemci)

> Şablon: `docs/agent-brief.md`. **Yeni paket yok, uygulama kodu yok, DB yok.**
> Amaç: P3'te kullanılacak kimlik zemini; 4 dilli (en/de/tr/ru) arayüz için hazır realm.

## 1. Rol ve kapsam
- **Rol:** Developer (altyapı/konfigürasyon).
- **Görev:** `kirala` realm'ini deklaratif olarak tanımla, compose ile içe aktarılabilir yap, smoke testle kanıtla.
- **Yazma izni:** `infra/keycloak/`, `scripts/keycloak-smoke.sh`, `deploy/compose/compose.yaml` (yalnız `keycloak` servisi), `deploy/compose/.env.example` (yalnız yorum satırı).
- **Yazma YASAK:** diğer compose servisleri, `src/`, `tests/`, `docs/`, `specs/`, `nginx.conf`.
- **Okuma:** `AGENTS.md`, plan 0001, `deploy/compose/compose.yaml`, `infra/nginx/nginx.conf` (pazar alt alan adları için).

## 2. Deliverable
1. `infra/keycloak/realm-kirala.json` — realm tanımı (aşağıdaki şartlar).
2. `deploy/compose/compose.yaml` — keycloak servisi `--import-realm` ile başlar, `infra/keycloak` salt-okunur mount edilir, curl gerektirmeyen bir healthcheck eklenir.
3. `scripts/keycloak-smoke.sh` — idempotent kurulum + doğrulama.

## 3. Realm şartları
- `realm: "kirala"`, `enabled: true`, `sslRequired: "none"` (yerel HTTP; P8'de TLS).
- `internationalizationEnabled: true`, `supportedLocales: ["en","de","tr","ru"]`, `defaultLocale: "en"`.
- **Realm rolleri:** `customer`, `support`, `admin` (düz, kompozit değil).
- **İstemciler:**
  | clientId | tip | ayar |
  |---|---|---|
  | `kirala-web` | public | standard flow + PKCE (`S256`), redirect `http://localhost:3000/*`, `http://*.kirala.test/*`, direct grant **kapalı** |
  | `kirala-smoke` | confidential | yalnız direct grant + refresh, **dev**; yorumda "üretimde silinir" |
  | `kirala-api` | bearer-only | audience mapper: token içinde `aud: kirala-api` |
- **Kullanıcılar:** `demo@kirala.test` (customer), `support@kirala.test` (support), `admin@kirala.test` (admin). **Şifre JSON'a yazılmaz** — smoke script `PUT .../users/{id}/reset-password` ile env'den ayarlar. Gerekçe: repoya sır koymuyoruz.
- Her kullanıcıda `emailVerified: true`, `firstName/lastName` dolu.

## 4. Smoke script davranışı
```
./scripts/keycloak-smoke.sh
# env: KC_URL (varsayılan http://localhost:8081), KC_ADMIN_USER/PASSWORD (varsayılan admin/admin),
#      KC_DEMO_PASSWORD (varsayılan kirala_dev)
```
1. Admin token al (`master`, `admin-cli`).
2. `GET /admin/realms/kirala` → 404 ise `POST /admin/realms` (JSON'dan), varsa `PUT` (idempotent).
3. Üç kullanıcının şifresini env'den ayarla.
4. `kirala-smoke` ile password grant → access token al, payload'ı base64 çöz.
5. **Assert:** `realm_access.roles` ⊇ `customer`; `aud` içinde `kirala-api`.
6. Başarıda `✓ …` satırları, hatada `✗ …` + `exit 1`. `jq` kullan (var).

## 5. Kapılar
```bash
jq empty infra/keycloak/realm-kirala.json
python3 -c "import yaml;yaml.safe_load(open('deploy/compose/compose.yaml'))"
# Desktop'ta Keycloak çalışıyor (docker sandbox'ta yok):
KC_URL=http://10.200.0.2:8081 KC_ADMIN_PASSWORD=change_me ./scripts/keycloak-smoke.sh
```
Üçü de geçmeden teslim yok. Smoke çıktısını rapora yapıştır.
Not: komut `kirala` realm'ini **desktop Keycloak'ında** oluşturur — bu beklenen davranış, izin verildi.

## 6. Durma koşulları (Kural 0)
Compose'da keycloak dışına dokunma ihtiyacı, sır saklama zorunluluğu, realm şartları arasında çelişki → dur, en fazla 3 soru.

## 7. Rapor
```
Değişen dosyalar:
Realm: roller / istemciler / kullanıcılar
Smoke çıktısı:
Açık sorular/riskler:
```
