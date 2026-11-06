# Paket P15 — Keycloak kalıcılığı: Postgres deposu + sabit dev ID'ler

> Şablon: `docs/agent-brief.md`. Spec: `specs/0021-keycloak-persistence.md` (AC-1…AC-6).
> Plan: `specs/plans/0021-plan.md` (D-P15-*). **P14 merge edilmiş olmalı** (main `p14` + docs `3dc7739`).
> Yeni bağımlılık **yok**, .NET kodu **değişmez**. Canlı docker adımlarını lead koşar (laptop'ta docker yok).

## 1. Rol ve kapsam
- **Görev:** Keycloak'ı Postgres deposuna geçir (`KC_DB*` + `depends_on`), realm JSON'a sabit kullanıcı
  ID'leri ve dev parolası ekle, `.env.example`'ı güncelle, yeniden kullanılabilir bir kalıcılık doğrulama
  script'i yaz. Docs/spec **yazma**.
- **Yazma izni (yalnız bunlar):**
  - `deploy/compose/compose.yaml` (yalnız `keycloak` servisi: `environment` + `depends_on` + healthcheck `start_period`)
  - `deploy/compose/.env.example` (yalnız `KEYCLOAK_DB_PASSWORD` satırı + kısa yorum)
  - `infra/keycloak/realm-kirala.json` (yalnız `_comment` + üç kullanıcının `id`/`credentials` alanları)
  - `scripts/keycloak-persistence-check.sh` (**yeni**)
- **Yazma YASAK:** `docs/`, `specs/`, `src/`, `tests/`, `frontend/`, `infra/nginx/`, `deploy/certs/`,
  diğer script'ler, `deploy/compose/.env` (sır dosyası).
- **Okuma:** `AGENTS.md`, spec/plan 0021, `deploy/compose/compose.yaml`, `.env.example`,
  `infra/keycloak/realm-kirala.json`, `infra/postgres/init-single.sql`, `scripts/keycloak-smoke.sh`,
  `scripts/auth-smoke.sh`, `docs/runbook.md` (P12-A/P14 bölümleri), `docs/projectstatus.md` INC-54.

## 2. Deliverable

### 2.1 `deploy/compose/compose.yaml` — keycloak servisi
```yaml
    command: ["start-dev", "--http-port=8081", "--import-realm"]
    environment:
      # P15/#53: kalıcı depo Postgres (init-single.sql'de keycloak DB/rolü var). Dev-file H2 kullanılmaz:
      # container yeniden oluşturulunca realm sıfırlanmıyor (INC-54).
      KC_DB: postgres
      KC_DB_URL: jdbc:postgresql://postgres:5432/keycloak
      KC_DB_USERNAME: keycloak
      KC_DB_PASSWORD: ${KEYCLOAK_DB_PASSWORD:-keycloak_dev}
      ... (mevcut KC_* satırları aynen kalır) ...
```
- `depends_on: { postgres: { condition: service_healthy } }` eklenir (mevcut keycloak depends_on yoksa).
- healthcheck `start_period: 30s` → **60s** (ilk Liquibase migration + import).
- `ports`, volume'lar, `KC_HOSTNAME`, `KC_HTTPS_*`, `KC_LEGACY_OBSERVABILITY_INTERFACE` **değişmez**.

### 2.2 `infra/keycloak/realm-kirala.json`
- Üst düzey `_comment`: "DEV ONLY — sabit kullanıcı ID'leri ve `kirala_dev` parolası içerir; üretim realm'i
  bu dosyadan gelmez." (JSON'da yorum yok, bu alan anahtar olarak durur.)
- Üç kullanıcıya **sabit `id`** (canlı değerler; tahmin etme):
  - `demo@kirala.test` → `e7d94632-f280-4d44-aaa0-3dc9513a70a4`
  - `support@kirala.test` → `b426c399-691e-4dbb-8bce-a56e85e847a7`
  - `admin@kirala.test` → `2ae8bdbf-fb4f-4e2a-abfe-30d0e0d0de12`
- Her kullanıcıya `credentials: [{"type":"password","value":"kirala_dev","temporary":false}]`.
- `realmRoles`, `emailVerified`, `enabled`, `firstName/lastName/email` **aynı kalır**.
- İstemci (`clients`) bloklarına **dokunma** (secret'lar repoda yok — D-P15-3).

### 2.3 `deploy/compose/.env.example`
- `KEYCLOAK_DB_PASSWORD=keycloak_dev` + "P15: Keycloak deposu Postgres; init-single.sql'deki rol parolası" yorumu.

### 2.4 `scripts/keycloak-persistence-check.sh` (yeni, lead desktop'ta koşar)
Amaç: kalıcılık doğrulamasını tekrarlanabilir kılmak. Gereksinimler:
- `CA_FILE`, `KC_ADMIN_PASSWORD` (varsayılan `change_me`), `KC_URL` (varsayılan `https://10.200.0.2:8443`),
  `BOOKING_URL` (varsayılan `http://10.200.0.2:5082`), opsiyonel `EXPECTED_BOOKINGS` (demo satır sayısı).
- Admin API'den `kirala` realm'inin üç kullanıcısını çeker, **beklenen sabit ID'lerle** karşılaştırır
  (uyuşmazlıkta çıkış 1 + hangi kullanıcı olduğu; token/secret **yazdırılmaz**).
- `kirala-smoke` istemcisinin secret'ını okur, `demo@kirala.test` ile direct grant yapar,
  `GET /api/bookings` çağırır ve satır sayısını yazdırır (`EXPECTED_BOOKINGS` verilmişse eşitlik arar).
- Çıktı tek satır `PASS`/`FAIL` özetleriyle; `set -euo pipefail`; `curl` + `python3` yeterli olsun
  (jq zorunlu olmasın). Token'lar ekrana basılmaz (smoke'larla aynı sır politikası).

### 2.5 Kapılar (ajanın koşabildikleri)
```bash
python3 -c "import json;json.load(open('infra/keycloak/realm-kirala.json'))"   # JSON geçerli
bash -n scripts/keycloak-persistence-check.sh                                  # sözdizimi
# docker yok (laptop) → compose doğrulaması lead'de: desktop'ta `docker compose config` + canlı matrix
```
**Canlı doğrulama lead'de:** force-recreate ×2, down/up, keycloak DB sıfırla + import, `user_entity` sayımı,
`keycloak-smoke`/`auth-smoke`/`booking-smoke`, `/en/bookings` sayfa kontrolü, `301/301` (.NET kodu değişmedi).

## 3. AC ↔ kanıt
| AC | Kanıt | Kim |
|---|---|---|
| AC-1 force-recreate | `persistence-check` PASS + sayfa kontrolü; ID'ler sabit | lead |
| AC-2 down/up | aynı komut, aynı satır sayısı | lead |
| AC-3 sıfırdan import | DB DROP/CREATE → import; `persistence-check` PASS; smoke koşmadan giriş | lead |
| AC-4 Postgres | `select count(*) from keycloak.user_entity` ≥ 3 (recreate öncesi/sonrası) | lead |
| AC-5 regresyon | `301/301`, üç smoke PASS, sayfa + healthz | lead |
| AC-6 doküman | runbook + projectstatus (lead yazar) | lead |

## 4. Notlar
- **`down -v` uyarısı:** pg volume silinirse `init-single.sql` yeniden çalışır (`keycloak` DB'si oluşur), ama
  istemci secret'ları yeniden üretilir → `keycloak-smoke` gerekir. Bunu runbook'a lead yazacak.
- Worktree: `frontend/node_modules` gerekmez. Commit mesajı: `feat(P15): keycloak kalıcılığı — postgres deposu + sabit dev id'ler`.
- Kanıt raporunda: değişen dosyaların `git diff` özeti, JSON doğrulama çıktısı, script `bash -n` çıktısı,
  ve **canlı doğrulanmayan** maddelerin listesi (lead'de koşulacak).
