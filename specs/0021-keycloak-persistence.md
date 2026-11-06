# 0021 — Keycloak kalıcılığı: Postgres deposu + sabit dev kullanıcı ID'leri (P15)

> Durum: **KAPANDI (2026-11-06 21:00)** — merge `39b862c`, tag `p15`. Plan: `specs/plans/0021-plan.md` (D-P15-*).
> Borç: #53. İlgili olay: INC-54 (kimlik deposu sıfırlanınca giriş + sahiplik kaybı).

## Intent
Keycloak `start-dev --import-realm` ile çalışıyor ve `/opt/keycloak/data` için kalıcı bir volume yok.
Konteyner **yeniden oluşturulunca** gömülü H2 deposu sıfırlanıyor, realm `realm-kirala.json`'dan yeniden
içe aktarılıyor; o dosyada parola ve sabit ID olmadığı için demo girişi kırılıyor ve eski rezervasyonlar
`sub` eşleşmediğinden **sahipsiz** kalıyor (INC-54). Bu iş kimlik deposunu kalıcı ve tekrarlanabilir yapar:
Keycloak verisi **Postgres'e** taşınır, realm tanımına **sabit kullanıcı ID'leri + dev parolaları** eklenir.
Böylece "container'ı yeniden oluştur" olağan bir işlem olur; sıfırdan import edilse bile aynı `sub`'lar üretilir.

## Requirements (davranış)
1. **Kalıcı depo:** Keycloak, compose'daki `postgres` servisini kullanır (`KC_DB=postgres`,
   `KC_DB_URL=jdbc:postgresql://postgres:5432/keycloak`). `--import-realm` ve `start-dev` korunur
   (dev kolaylığı: HTTP 8081 iç backchannel + 8443 HTTPS aynı kalır).
   - Veritabanı/rol `init-single.sql`'de **zaten** var (`keycloak` / `keycloak_dev`) ve şu an boş.
   - keycloak servisi `postgres` sağlıklı olmadan başlamaz (`depends_on: postgres: service_healthy`).
2. **Realm tanımı tekrar üretilebilir:** `infra/keycloak/realm-kirala.json` üç dev kullanıcıyı **sabit `id`**
   ile tanımlar ve dev parolasını (`kirala_dev`) içerir. Sabit ID'ler **bugünkü canlı değerlerdir**:
   `demo@kirala.test` = `e7d94632-f280-4d44-aaa0-3dc9513a70a4`,
   `support@kirala.test` = `b426c399-691e-4dbb-8bce-a56e85e847a7`,
   `admin@kirala.test` = `2ae8bdbf-fb4f-4e2a-abfe-30d0e0d0de12`.
   Böylece bu ID'lere bağlı mevcut rezervasyonlar (demo: 7 satır) veritabanı sıfırlansa bile sahipli kalır.
3. **İstemci secret'ları repoda yok:** `kirala-smoke` / `booking-payment` / `booking-availability` secret'ları
   JSON'a yazılmaz; `keycloak-smoke.sh` bunları `.env`'den okur/senkronlar (P9/#37 kuralı korunur).
4. **Dokümantasyon:** runbook "Ayağa kaldırma" ve "Sık sorunlar" bu depoya göre güncellenir; `down -v`
   (pg volume silinir) sonrası `init-single.sql` yine `keycloak` DB'sini kurar; **DB sıfırlanırsa** realm
   JSON'dan import edilir ve giriş yine çalışır (smoke koşmak yalnız istemci secret'ları için gerekir).
5. **Kapsam dışı:** gerçek alan adı/LE, HSTS, Keycloak mTLS (#51), üretim realm yönetimi, `KC_HOSTNAME`
   değişikliği, Keycloak sürüm yükseltmesi.

## Constraints
- `docs/` + `specs/` insan/lead sahipli; ajan düzenlemez. Ajan `deploy/`, `infra/`, `scripts/` içinde
  yalnız pakette yazılı dosyalara dokunur.
- Yeni bağımlılık/paket yok. .NET kodu değişmez → test sayısı **301/301** korunur (zayıflatma yok).
- Dev parolası repoya girer (bilinçli, dev-only); üretimde bu dosya kullanılmaz — `docs/security.md`
  ve realm JSON başlığı bunu açıkça söyler.
- Sertifikalar (`deploy/certs`) ve secret'lar repoya **girmez**.

## Context (ölçülen, 2026-11-06 20:30)
- `deploy/compose/compose.yaml` keycloak servisi: `start-dev --http-port=8081 --import-realm`,
  `KC_HOSTNAME=https://10.200.0.2:8443`, `KC_HTTPS_*`, health `bash /dev/tcp` ile `/health/ready`,
  volume'lar yalnız `infra/keycloak → /opt/keycloak/data/import` ve `deploy/certs → /certs`.
- Postgres'te `keycloak` veritabanı ve `keycloak` rolü **var**, DB **boş** (0 tablo).
- Canlı realm: 3 kullanıcı (yukarıdaki ID'ler), `registrationAllowed=false`, access 300 sn, refresh rotasyonu.
- INC-54 kanıtı: `--force-recreate` sonrası `Realm 'kirala' imported … OVERWRITE_EXISTING`; `restart` sonrası
  `already exists. Import skipped` ve ID'ler korunuyor. Yani sorun **her** yeniden oluşturmada tetikleniyor.

## Acceptance Criteria
- **AC-1 (yeniden oluşturma zararsız):** `docker compose … up -d --force-recreate keycloak` sonrası
  demo girişi **çalışır**; üç kullanıcının ID'leri **değişmez**; `GET /api/bookings` (demo token)
  aynı satırları döndürür (kimlik deposu sıfırlanmadı).
- **AC-2 (down/up zararsız):** `down` (volume silinmeden) + `up -d` sonrası aynı sonuç: giriş çalışır,
  ID'ler ve rezervasyonlar korunur.
- **AC-3 (sıfırdan import aynı ID'leri üretir):** `keycloak` veritabanı boşaltılıp (DROP/CREATE DATABASE)
  keycloak konteyneri yeniden oluşturulduğunda realm JSON'dan import edilir; üç kullanıcı **JSON'daki sabit
  ID'lerle** oluşur ve `demo@kirala.test` / `kirala_dev` girişi **`keycloak-smoke` koşmadan** çalışır;
  demo'nun mevcut rezervasyonları listede görünür (sahiplik korunur).
- **AC-4 (veri Postgres'te):** Keycloak tabloları `keycloak` veritabanında; `user_entity` sayısı ≥ 3 ve
  yeniden oluşturmadan sonra da aynı sayı. H2 dev-file artık kullanılmıyor (`/opt/keycloak/data` kalıcı değil).
- **AC-5 (regresyon):** `dotnet test Kirala.slnx` → **301/301**; `keycloak-smoke`, `auth-smoke`,
  `booking-smoke` **PASS**; `https://10.200.0.2/en/bookings` oturumlu 200 + satırlar, oturumsuz 200 + giriş;
  `:8080/healthz` 200, `:8080/` 301.
- **AC-6 (doküman):** `docs/runbook.md` bu depoyu ve sıfırlama adımlarını anlatır; INC-54 "kalıcı çözüm
  uygulandı" olarak işaretlenir; borç #53 kapanır.

### Sınır değerleri (kanıtta ayrıca)
- `--force-recreate` **iki kez** üst üste (idempotent olmalı).
- `down` + `up` (volume korunur) ve `down -v` + `up` (pg volume yeniden kurulur; `init-single.sql` çalışır).
- Boş `keycloak` DB ile ilk açılış (Liquibase migration + import) sağlık kontrolünden geçmeli.

## Verification Evidence (canlı, 2026-11-06 20:38–21:00)
- **AC-1:** `up -d --force-recreate keycloak` ×2 → log `Realm 'kirala' already exists. Import skipped`; üç kullanıcı
  ID'si değişmedi; demo `GET /api/bookings` **7 satır** (aynı liste). İkinci recreate sonrası aynı sonuç.
- **AC-2:** `down` (volume silinmeden) + `up -d` → tüm konteynerler healthy; `keycloak-persistence-check.sh`
  **PASS** (`kullanıcı 3/3 sabit, bookings=7`).
- **AC-3:** `stop keycloak` → `DROP DATABASE keycloak` → `CREATE DATABASE keycloak OWNER keycloak` → `up -d keycloak`
  → log `Realm 'kirala' imported`; `user_entity` 6 satır (3 dev kullanıcı + 2 service account + master admin),
  üç dev kullanıcı **JSON'daki sabit ID'lerle**; `demo@kirala.test` / `kirala_dev` girişi **keycloak-smoke
  koşmadan** çalıştı. İlk `GET /api/bookings` **401** (INC-57), aynı token ile sonraki istek **200**.
- **AC-4:** `keycloak` DB'sinde **87 tablo**; `select count(*) from user_entity` = **6** (recreate öncesi/sonrası aynı).
  H2 dev-file kullanılmıyor; `--import-realm` yalnız boş DB'de çalışıyor.
- **AC-5:** `dotnet test Kirala.slnx` → **301/301** (Booking 107, Availability 66, Payment 44, Catalog 64, Search 16,
  Messaging 4); `keycloak-smoke` **PASS**, `auth-smoke` **PASS**, `booking-smoke` **PASS**;
  `https://10.200.0.2/en/bookings` oturumlu **200** (13 satır), oturumsuz 200 + giriş bağlantısı;
  `:8080/healthz` **200**, `:8080/` **301**.
- **AC-6:** `docs/runbook.md` `### P15` bölümü + iki "Sık sorunlar" satırı; `docs/security.md` dev istisnası;
  `docs/projectstatus.md` INC-56/INC-57 + borç #53 kapandı + kapanış 22.

### DoD
- [x] Keycloak deposu Postgres; recreate/down-up zararsız (AC-1, AC-2)
- [x] Sabit kullanıcı ID'leri + dev parolası realm JSON'da; sıfırdan import aynı `sub`'ları üretiyor (AC-3)
- [x] Veri Postgres'te doğrulandı; H2 dev-file kullanılmıyor (AC-4)
- [x] Regresyon: 301/301 + üç smoke + sayfa/edge (AC-5)
- [x] Doküman + olay kaydı (AC-6); istemci secret'ları repoda değil (D-P15-3)

### Sapmalar / bilinçli sınırlar
- `_comment` alanı Keycloak tarafından reddedildi (INC-56) → kaldırıldı, uyarı runbook/security'ye taşındı.
- Realm yeniden import edilince ilk istek 401 (INC-57, JWKS önbelleği) → kod değişikliği yok; runbook notu.
- `down -v` **koşulmadı** (demo rezervasyonlarını silerdi); `init-single.sql`'in `keycloak` DB'sini kurduğu okunarak
  doğrulandı ve runbook'ta adım olarak yazıldı.
- `compose.db-split.yaml` split topolojisi hâlâ bakımsız: keycloak ana dosyada `postgres` (single) servisine bağlı;
  split için `KEYCLOAK_DB_URL`/`KEYCLOAK_DB_USERNAME` override + `depends_on` düzeltmesi gerekir (dosyada not).
- İstemci secret'ları JSON'a yazılmadı → yalnız DB tamamen sıfırlanırsa `keycloak-smoke` bir kez gerekir.
