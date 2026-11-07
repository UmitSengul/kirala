# Proje Durumu — Kirala

> **Amaç:** Projenin tek parça durum kaydı. Ne bitti, ne kırıldı, nasıl düzeltildi, ne öğrenildi.
> **Kural:** Bu dosya **ekleme** ile büyür; geçmiş silinmez. Her olay `INC-<no>` alır, tarih + belirti + kök neden + çözüm + ders + kanıt (commit) içerir.
> **Güncelleme:** Yeni bir olay yaşandığında ya da bir faz kapandığında ajan değil **insan/lead** yazar (`docs/` ajan sahipliğinde değil).

---

## 1. Şu an neredeyiz

| Faz | Kapsam | Durum |
|---|---|---|
| P0 | Repo, AGENTS, ADR 0001–0005, sözleşmeler, compose, CI, nginx, frontend kabuğu (4 dil) | ✅ |
| P1 | Catalog + `/items` sayfası + sayfalama + edge alt alan adları + servisler compose'da | ✅ 46 test |
| P2 | Availability çekirdeği (hold, yarış, TTL, DST takvimi) | ✅ 40 test |
| P2 | Keycloak realm + roller + istemciler + smoke | ✅ |
| P2 | gRPC yüzeyi (AC-10) | ✅ 46 test |
| P2 | `GetCalendar` (takvim ucu) | ⏸️ `Unimplemented` — Catalog `time_zone` yok (D-P2-3) |
| P2 | Redis ile süre dolması | ⏸️ P2c (ADR-0006) |
| P3 | Catalog `vendor_id` (P3-C) | ✅ 61 test (46 → 61) |
| P3 | Availability `CancelReservation` (P3-D) | ✅ 57 test (46 → 57) |
| P3 | Booking çekirdeği (saga, idempotency, outbox) | ✅ 33 test (A1) |
| P3 | Booking yüzeyi + gerçek istemciler (A2) | ✅ 57 test (33 A1 + 24 A2) |
| P3b | Outbox yayıncısı (RabbitMQ) + metrikler | ✅ 66 test (57 → 66) |
| P3b | `PendingPayment` reaper | ✅ 75 test (66 → 75) |
| P5 | Payment servisi: authorize/capture/void/refund, simüle sağlayıcı, kendi outbox'ı (P5-A) | ✅ 33 test (193 → 226) |
| P5 | Booking → Payment entegrasyonu: capture, iptalde iade, deterministik anahtarlar (P5-B) | ✅ 83 test (226 → 234) |
| P4 | Catalog `item.upserted` olayı + paylaşılan yayıncı (P4-A) | ✅ 64 Catalog testi (241/241) |
| P4 | Search tüketicisi: Mongo read model, inbox, DLQ + replay (P4-B) | ✅ 11 test (252/252) |
| P4 | Arama API'si + compose smoke (P4-C) | ✅ 16 test (257/257) |
| P6 | Booking JWT kimliği: `sub`, roller, sahiplik, token'lı smoke (P6-A) | ✅ 93 Booking testi (267/267) |
| P6 | BFF oturumu + minimal rezervasyon UI'ı (P6-B) | ✅ merge `dbcf745`+`553c3ae`, tag `p6b`; `auth-smoke` PASS (dev + compose), 3 mutasyon kırmızı |
| P6 | Servis kimliği: Booking → Payment client-credentials + audience/rol (P6-C1) | ✅ merge `3e66520`, tag `p6c1`; 285/285 + canlı 3 smoke PASS |
| P6 | Servis kimliği: Booking → Availability gRPC (aud=availability-api, rol service) (P6-C2) | ✅ merge `62763b0`, tag `p6c2`; 297/297 + canlı 401/403 kanıtı |
| P7 | Arama arayüzü: `/search` sayfası, gerçek form, sayfalama, 4 dil (P7) | ✅ merge `632ddf0`, tag `p7`; canlı 8/8 AC (arama, sayfalama, boş/hata/uzun) |
| P8 | İç TLS: Booking → Availability gRPC (borç #39) (P8-A) | ✅ merge `e277b63`, tag `p8a`; 297/297, TLS + yanlış-CA/cleartext negatif kanıtları |
| P8 | İç TLS: Booking → Payment HTTP (borç #41) (P8-B) | ✅ merge `0296916`, tag `p8b`; payment-smoke HTTPS/CA PASS, yanlış-CA 503, cleartext reddi |
| P9 | Küçük borçlar: test dokümanı (#8), sync uyarısı (#9), secret senkronu (#37) | ✅ merge `100ace2`, tag `p9`; canlı iki secret kaynağı PASS + fark uyarısı |
| P10 | Sertifika rotasyonu: `--status` + `--renew-before` (borç #40) | ✅ merge `165f1c2`, tag `p10`; 297/297; canlı `--status` + no-op + gerçek yenileme + restart sonrası iki smoke PASS |
| P11 | Token ömrü + refresh rotasyonu + logout iptali (borç #38) | ✅ merge `cb9f2e2`, tag `p11`; canlı realm/rotasyon/reuse/logout + paralel tek-uçuş kanıtı; 297/297 |
| P12-A | Keycloak HTTPS 8443 + iç JWKS dev CA güveni (#42/1) | ✅ merge `e1943f2`, tag `p12a`; canlı https discovery/token, 8081 kapalı, 4 smoke PASS, 297/297 |
| P12-B | nginx :443 edge TLS + https oturum + redirect URI'lar (#42/2) | ✅ merge `1b1eb98`, tag `p12b`; https/301/healthz, Secure çerez, 4 smoke PASS, 297/297 |
| P13 | İç hatlarda mTLS: Booking→Availability/Payment istemci sertifikası (#43) | ✅ merge `2aa6f54`, tag `p13`; sertifikasız red, client cert 200, 4 smoke PASS, 297/297 |
| P14 | Rezervasyonlarım sayfası: `GET /api/bookings` + `/[locale]/bookings` (#20) | ✅ merge `87a6015`, tag `p14`; 301/301; canlı liste, iptal, 401/boş/4 dil |
| P6 | A2 fix: KC_HOSTNAME kaldırıldı, çift issuer (D-P6-6 rev 3) | ✅ merge `8cae8b8`, tag `p6a2`; 268/268 + canlı smoke PASS |
| P20-A | Satıcı ürün yönetimi: `vendor` rolü, `/api/vendor/items` (create/update/soft-delete), `item.deleted` + Search tüketicisi, `/[locale]/seller` (#16) | ✅ merge `aeb197d`, tag `p20a`; **403/403**; canlı `seller-smoke` + BFF CRUD + arama tutarlılığı |
| P20-B | Settlement servisi: `booking.confirmed` → satış defteri (%15 pazar bazlı komisyon), `payment.refunded` → ters kayıt, admin sorguları (#16) | ✅ merge `9f6c625`, tag `p20b`; **465/465**; canlı `settlement-smoke` + binding/DB bütünlüğü |
| P20-C | Hakediş özeti + payout simülasyonu: satıcı `/me/*` uçları, `payout_requests`, satıcı paneli hakediş bölümü (#16) | ⏸️ **kod hazır, merge/doğrulama ertelendi** — dal `p20c-payouts` (`1b4991e`); ajan raporu 514/514, bağımsız süit + canlı smoke + kapanış yapılmadı (format nedeniyle) |
| P7–P8 | Arama UI'ı, Notification, Gateway, TLS | ⬜ |

**Kapılar:** `dotnet test Kirala.slnx` → **465/465** (P20-B bağımsız koşu; Failed 0, Skipped 0) (Payment 52, Booking 121, Availability 66, Catalog 138, Search 22, Settlement 58, Messaging 8) (flakeler: tam süitte ara sıra 1-2 kırmızı, izole tekrarda PASS — borç #19, INC-50/53/61); Booking smoke (token'lı, gerçek Payment ile) **PASS**; `auth-smoke` **PASS** (laptop dev + compose `10.200.0.2:8080`, gerçek Keycloak formu) (401 → 201 → 200 replay → 409 → 404 yabancı → 200 iptal); Payment smoke **PASS** (`:5083`); Search smoke **PASS** (`:5086`); canlı olay→indeks→arama zinciri doğrulandı; canlı outbox: Payment'ta 3 olayın tamamı, Booking'te tüm satırlar `published_at` dolu; canlı reaper: 21 dk eski `pending_payment` → `cancelled|pending_timeout`, olay yayınlandı. Mutasyon: Availability `ex_holds_period` (P2), Booking unique index → AC-4, Booking transaction → AC-11, Payment idempotency index → AC-12, Payment outbox transaction'ı → AC-4, Payment kısmi-iade guard'ı → AC-8, Payment capture-after-void → AC-6, Booking `.RequireAuthorization()` → AC-1, sahiplik `CustomerId` filtresi → AC-6 (P6-A) — hepsi kırmızı verdi. Canlı kimlik: `iss=http://keycloak:8081/realms/kirala` (KC_HOSTNAME), DB `customer_id` = token `sub`; `X-Customer-Id` kodda yok. P10 canlı: gerçek `deploy/certs` ile `--status` (CA 3650 / sunucu 397) ve no-op `--renew-before 30` (5 dosya sha256 sabit); `--renew-before 400` → iki set yenilendi (CA sha256 sabit), `--force-recreate` sonrası `booking-smoke` PASS + `payment-smoke` PASS; servislerin sunduğu sertifika serial'i dosyayla aynı (Kestrel yeni PFX'i yükledi). P11 canlı: realm GET `access=300 / code=60 / revoke=true / maxReuse=0 / idle=1800 / max=36000`; direct-grant `exp-iat=300`, refresh → yeni rt, eski rt replay → `invalid_grant`, reuse sonrası yeni rt → `invalid_grant`; Keycloak logout (204) sonrası rt → `invalid_grant`; BFF logout 302 + 3 çerez silme + aynı oturumun güncel rt'si → `invalid_grant`; iki paralel proxy isteği 201/201 + tek yeni rt çerezi; **mutasyon:** `proxy.ts` tek uçuş kaldırıldığında AC-5 **401** ile kırmızı, geri alınınca yeşil; auth-smoke/keycloak-smoke/booking-smoke/payment-smoke PASS; 297/297; tsc 0 + next build OK. P12-A canlı: Keycloak `https://10.200.0.2:8443` discovery `200` + CA doğrulaması (`verify=0`), `http://10.200.0.2:8081` **kapalı** (yalnız 8443 yayınlı); token `iss=https://10.200.0.2:8443/realms/kirala`, `exp-iat=300`; keycloak-smoke/auth-smoke/booking-smoke/payment-smoke CA ile PASS; `--status` dört satır (CA+3 set) ve no-op `--renew-before 30` 10 dosya sha256 sabit; yanlış CA ile keycloak-smoke **TLS hatası** (rc 60, `-k` yok); .NET yanlış `Auth__CaPath` → 401 kanıtı ajanda; 297/297. P12-B canlı: `https://10.200.0.2/` → 307 `/en` → **200** (CA, verify=0); `http://10.200.0.2:8080/` → **301** `https://10.200.0.2/`; `/healthz` **200**; `auth-smoke` https origin PASS (üç oturum çerezi `Secure; HttpOnly; SameSite=Lax`), CSRF 403; realm `kirala-web` https redirect + `post.logout.redirect.uris`; logout zinciri 302 `https://10.200.0.2/`; keycloak-smoke kirala-web senkronu stale→restore (INC-52); 4 smoke PASS; 297/297. P13 canlı: `https://10.200.0.2:5083/health` sertifikasız **000/exit 56**, `booking-client.crt/key` ile **200**; `serverAuth` EKU'lu sertifika ve başka CA'lı sertifika da **red** (exit 56); `booking-smoke` + `payment-smoke` (client cert) PASS; JWT 401 adımları korundu; 297/297. P14 canlı: `GET /api/bookings` tokensız **401 `auth.unauthenticated`**, demo token **200**, `limit=0/101/abc` **400 `request.invalid`**, `limit=1/100` 200; oturumlu `/[locale]/bookings` 200 — Kamera / "Nov 12, 2026" / Confirmed / **€45.00** satırı + iptal düğmesi, oturumsuz 200 + giriş bağlantısı (`returnTo=%2Fen%2Fbookings`), `tr/bookings` 200 "Rezervasyonlarım"; header'da oturum açıkken "Bookings"; `booking-smoke` **PASS**, `auth-smoke` **PASS**; **301/301**; `tsc` 0 + `next build` 0 (`/[locale]/bookings` route). #36 ekran görüntüleri alındı (`docs/screenshots.md`: oturumlu liste — Confirmed + Cancelled, boş liste, Türkçe, oturumsuz); bu sırada **INC-55** bulundu: nginx varsayılan `proxy_buffer_size` 4k, BFF callback'i üç büyük çerezle ~4 KB başlık döndürüyor → bazı kullanıcılarda **giriş 502**; `infra/nginx/nginx.conf` 16k'ya çıkarıldı, `nginx -t` OK, `auth-smoke` **PASS**, sayfa kontrolü 2 satır. P15 canlı: Keycloak deposu Postgres — `--force-recreate keycloak` ×2 sonrası log `Realm 'kirala' already exists. Import skipped`, üç kullanıcı ID'si sabit, demo 7 rezervasyon korundu; `down`+`up` aynı; `keycloak` DB DROP/CREATE → `Realm 'kirala' imported`, kullanıcılar JSON'daki sabit ID'lerle (`user_entity` 6 satır), `keycloak-persistence-check` **PASS**; `keycloak-smoke` + `auth-smoke` + `booking-smoke` **PASS**; `/en/bookings` 200 (13 satır), `:8080/healthz` 200 + `/` 301; **301/301**. P16 canlı: login sonrası **tek** `kirala.sid` çerezi (43 B, JWT değil; Secure/HttpOnly/SameSite=Lax/Max-Age=1800), callback yanıt başlığı **750 B** (INC-55 kökü: 4038 → 750); oturumlu/oturumsuz sayfa, uydurma sid 401, eski `kirala.at/rt/id` → 401 + silme; süresi dolmuş `at` ile refresh 201; **iki paralel istek 201/201, `invalid_grant` yok, tek oturum**; logout 302 + oturum anahtarı silindi + aynı sid 401; `REDIS_DOWN=1` → **503 `auth.unavailable`**, sayfa 200 + hata paneli; Redis dönünce `auth-smoke` **PASS**; `booking-smoke` PASS; **301/301**. P17 canlı: `payment-smoke` kısmi iade 10.00 → 200 `PartiallyRefunded` (`refundedAmount=10`), kalan iade (tutsuz) → 200 `Refunded` (`refundedAmount=45`), replay 200 aynı refundId, aşan iade 0.01 → **409 `refund.exceeds_amount`**; DB `refunds` 10.00+35.00, outbox `payment.refunded` payload'ı `amount`/`refundedAmount`/`remainingAmount` doğru ve **hepsi yayınlanmış** (0 unpublished); `booking-smoke` tam-iade regresyonu PASS; migration canlı DB'ye uygulandı; **309/309**. P18 canlı: payment durdurulup iptal edildi → **502 `payment.refund_failed`**, booking `cancelled`, `refund_requests` **pending** (`last_error=unavailable`); payment başlatılınca ≤60 sn'de reaper tamamladı (`refund.completed … via=refund`, `refund.reaper.round count=1`), satır **done**, Payment'ta `refunded` 45.00; booking başına **tek** kuyruk satırı ve **tek** iade; `booking-smoke` PASS; **323/323**. P20-A canlı: Catalog `vendor` rolüyle korunuyor — tokensız **401**, customer **403 `auth.forbidden`**, vendor create **201** (public + satıcı listesinde), update **200**, delete **204**, public detay **404**; arama: yeni ürün **3 sn** içinde indekste, silme sonrası doküman **6 sn** içinde düştü (`search.event.deleted applied=True`); BFF (gerçek PKCE oturumu) create **201** / update **200** / delete **204**, sayfa tazelendi, `Origin`'siz POST **403 `auth.csrf`**; `keycloak-persistence-check` **4/4 sabit ID** + demo 32 rezervasyon korundu; `booking-smoke`/`search-smoke`/`auth-smoke` PASS; **403/403**. P20-B canlı: `settlement.events` kuyruğu yalnız `booking.confirmed` + `payment.refunded` binding'li (`payment.captured` yok); booking 45.00 EUR → satış satırı (komisyon **6.75**, net 38.25) → iptal → ters kayıt (−45/−6.75/−38.25) → `netEarnings` tabana döndü; admin summary/ledger/booking uçları 200, tokensız 401, customer 403; `SUM(gross−commission−vendor_amount)=**0.00**`; `booking-smoke`/`search-smoke`/`seller-smoke`/`auth-smoke` PASS; **465/465** (Settlement 58).

**Çalışan ortam:** Kod laptop'ta (`~/Belgeler/.../kirala`), çalıştırma desktop'ta (`umit@10.200.0.2:~/kirala`).
- Desktop: 6 Postgres DB (`catalog`, `availability`, `booking`, `payment`, `settlement`, `keycloak`), Redis 8, RabbitMQ 4, Keycloak 26 (healthy, `kirala` realm yüklü), nginx 1.29; 13 konteyner (Settlement dahil).
- Laptop: Next.js `:3000` (`CATALOG_API_URL=http://10.200.0.2:5080`), Catalog API desktop `:5080`, Availability API yerel doğrulama `:5081`.

**Git:** `main` üzerinde çalışılır; dilim başına `feature/<spec>-<ad>` branch + worktree, insan incelemesi sonrası `--no-ff` merge.

---

## 2. Nasıl çalışıyoruz

- **Spec-first:** `specs/<no>-*.md` (AC'ler) → `specs/plans/<no>-plan.md` (kararlar D-*) → görev paketi `docs/tasks/` → ajan.
- **Ajan akışı:** Developer paketi alır, Kural 0 ile durur (max 3 soru), kendi branch'inde commit atar, kanıt paketi verir. QA/lead inceler, bulgu varsa **aynı branch'te düzeltme turu** ister.
- **İzolasyon:** Aynı anda N ajan → N git worktree (`../kirala-a1`), paylaşılan NuGet cache. Ana ağaç her zaman temiz kalır.
- **Sandbox gerçeği:** Ajan sandbox'ında **docker yok**. DB testleri `KIRALA_TEST_DB` ile desktop Postgres'e bağlanır (`availability_test_<12hex>` geçici DB, sonra `DROP ... WITH (FORCE)`). Docker gerektiren doğrulama (compose, Keycloak container) **desktop'ta** yapılır.

---

## 3. Olay günlüğü

### INC-01 — SSH her komutta hata verdi (P0)
- **Belirti:** `ssh umit@10.200.0.2` → `Bad owner or permissions on /etc/ssh/ssh_config.d/20-systemd-ssh-proxy.conf`.
- **Kök neden:** Sistem geneli ssh config dosya izinleri bu makinede geçersiz.
- **Çözüm:** Tüm ssh/rsync çağrıları `-F /dev/null` ile (config yok sayılır). `scripts/sync-desktop.sh` `SSH_OPTS` env'i ile bunu geçirir.
- **Ders:** Ortam kusurunu düzeltmeye çalışmak yerine etrafından dolan; komutları tek yerde (script) topla.

### INC-02 — Desktop senkronizasyonu code 255 (P0)
- **Belirti:** `./scripts/sync-desktop.sh` → rsync exit 255.
- **Kök neden:** `SSH_OPTS` verilmeden çağrıldı; INC-01 devreye girdi.
- **Çözüm:** `SSH_OPTS="-F /dev/null" ./scripts/sync-desktop.sh`.
- **Ders:** Varsayılanı doğru yap: script `SSH_OPTS` yoksa uyarı versin (yapılacaklar listesinde).

### INC-03 — Workspace dışına yazma reddedildi (P0)
- **Belirti:** Plan dosyası `~/Masaüstü/mikroservice.md` yazılamadı: `sandbox: file access denied`.
- **Kök neden:** Dosya politikası `workspace-write`; masaüstü kapsam dışı.
- **Çözüm:** Tek seferlik `danger-full-access` onayı ile yazıldı; bundan sonra tüm üretim workspace içinde.
- **Ders:** Teslimatlar çalışma alanında; dışarı yazma onay gerektirir.

### INC-04 — `/tmp` yedekleri kayboldu (P1)
- **Belirti:** Aynı turda `/tmp`'ye yazılan yedek dosyalar sonraki komutta yok.
- **Kök neden:** Sandbox'ta `/tmp` çağrı başına geçici.
- **Çözüm:** Geçici dosyalar workspace içinde (`.tmp/` veya repo dışı bir worktree).
- **Ders:** Sandbox'ta kalıcılık varsayımı yalnız workspace için geçerli.

### INC-05 — Testcontainers API'si değişmiş (P1, `5e7cbde`)
- **Belirti:** `new PostgreSqlBuilder().WithImage("postgres:17")` obsolete; `container.Database` derlenmiyor.
- **Kök neden:** Testcontainers 4.16 imajı constructor'dan alıyor, `WithDatabase` ayrı.
- **Çözüm:** `new PostgreSqlBuilder("postgres:17").WithDatabase("kirala_test")`.
- **Ders:** Kütüphane sürümü paket dosyasında sabit; API'yi sürümle birlikte oku.

### INC-06 — EF tool 10.0.3 ↔ runtime 10.0.4 uyarısı (P1)
- **Belirti:** `dotnet ef` her çağrıda sürüm uyuşmazlığı uyarısı; migration üretimi güvenilmez.
- **Kök neden:** `Microsoft.EntityFrameworkCore.Design` 10.0.4'e çıkarken `dotnet-tools.json` 10.0.3'te kalmıştı.
- **Çözüm:** Tool 10.0.4'e sabitlendi, migration yeniden üretildi.
- **Ders:** Tool sürümü = runtime sürümü; `dotnet tool restore` sonrası doğrula.

### INC-07 — Testler desktop Postgres'e bağlanamadı (P1)
- **Belirti:** Bağlantı reddi / kimlik doğrulama hatası.
- **Kök neden:** Varsayılan şifre `kirala_dev`, desktop `.env`'de `change_me`.
- **Çözüm:** `KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'`.
- **Ders:** Sırlar repoda değil `.env`'de; test bağlantısı env ile enjekte edilir.

### INC-08 — Seed testi yanlış varsayım (P1)
- **Belirti:** `P_1` 9 satır bekliyordu, ara sıra 10+ görüyordu.
- **Kök neden:** Aynı veritabanında başka testler satır ekliyor; toplam sayı kararsız.
- **Çözüm:** Toplam sayı yerine **seed GUID'lerinin varlığı** ve pazar öneki doğrulandı.
- **Ders:** Paylaşılan DB'de test, "toplam" değil "kimlik" üzerinden assert eder.

### INC-09 — `git checkout` iş lenmiş değişikliği sildi (P1)
- **Belirti:** `git checkout -- ItemsEndpoints.cs` sonrası EF değişiklikleri gitti.
- **Kök neden:** Dosya commit edilmemiş değişiklik içeriyordu; restore hepsini attı.
- **Çözüm:** Değişiklikler yeniden yazıldı. Kural: kirli dosyada `checkout`/`restore` yok.
- **Ders:** Geri alma gerekiyorsa worktree kopyası üzerinde çalış (bkz. INC-20).

### INC-10 — `pkill -f Catalog.Api` kendi kabuğumu öldürdü (P1)
- **Belirti:** ssh oturumu düştü, komut yarıda kaldı.
- **Kök neden:** `-f` desen kendi komut satırıyla eşleşti.
- **Çözüm:** Port bazlı: `fuser -k 5080/tcp`.
- **Ders:** Süreç öldürmede desen değil port/kimlik kullan.

### INC-11 — Detay sayfası hata verdi: bayat API + yanlış doğrulama (P1, `4e9d36d`)
- **Belirti:** `/[locale]/items/[id]` "Something went wrong" gösterdi.
- **Kök neden (iki katmanlı):** (1) desktop'taki Catalog API eski derleme, `/api/items/{id}` yok → 404. (2) İlk kontrolümde HTML'de "Item not found" metnini görüp "çalışıyor" sandım; oysa metin her sayfada giden çeviri paketinde var.
- **Çözüm:** API yeniden derlenip başlatıldı; doğrulama DOM işaretleriyle yapıldı (`<h1…>Kamera</h1>`, `45,00 €`).
- **Ders:** Çalışan süreç ≠ güncel süreç. Doğrulama **ayırt edici** işaretle yapılır, çeviri metniyle değil.

### INC-12 — 404'ler 200 dönüyordu (P1, `4e9d36d`)
- **Belirti:** Yanlış pazar / geçersiz id → HTTP 200 + "bulunamadı" ekranı.
- **Kök neden:** `app/[locale]/loading.tsx` tüm locale segmentine Suspense sınırı koyuyordu; yanıt başlığı `notFound()`'dan önce gönderiliyordu.
- **Çözüm:** `page.tsx` + `loading.tsx` `(home)` route group'una taşındı. Artık `/de/items/<de-id>` 200, yanlış pazar ve bozuk id **gerçek 404**.
- **Bedel:** Detay sayfasında iskelet yok (fetch ~10 ms). SEO için doğru durum kodu tercih edildi.
- **Ders:** Streaming/Suspense HTTP durum kodunu kilitleyebilir; sınırı sayfa bazında kur.

### INC-13 — Görsel sağlayıcıları scraper'ı engelledi (P1, `fecb2a2`)
- **Belirti:** Unsplash 401, StockSnap Cloudflare challenge.
- **Kök neden:** Doğrudan bağlantı (hotlink) ve tarayıcı UA'sı olmayan istekler engelli.
- **Çözüm:** StockSnap CC0 görselleri indirildi (9 adet, 800×600, toplam ~628 KB), `frontend/public/items/`, lisanslar `CREDITS.md`.
- **Ders:** Dış kaynağa runtime bağımlılık kurma; lisansı kanıtla birlikte sakla.

### INC-14 — Doküman ile gerçek uyuşmuyor: FluentAssertions (P1, açık)
- **Belirti:** `docs/testing.md` "xUnit + FluentAssertions" diyor; repoda paket yok, testler `Assert` kullanıyor.
- **Kök neden:** Doküman ideal durumu yazıyor, uygulama sade kaldı.
- **Çözüm (geçici):** Testler `Assert` ile yazılıyor; paket eklenmedi (Kural 7).
- **Durum:** Açık — ya doküman düzeltilecek ya paket onaylanacak.
- **Ders:** Yeşil testin önkoşulu paket değil; dokümanı gerçeğe hizala.

### INC-15 — Sandbox'ta docker yok (P2)
- **Belirti:** Testcontainers ve `docker compose` sandbox'ta çalışmıyor.
- **Kök neden:** Ajan sandbox'ı konteyner çalıştırmıyor.
- **Çözüm:** DB testleri `KIRALA_TEST_DB` ile desktop Postgres'e; docker gerektiren doğrulama desktop'ta ssh ile.
- **Ders:** "Test geçti" ifadesi ortama bağlıdır; hangi ortamda geçtiğini yaz.

### INC-16 — Keycloak admin şifresi bilinmiyordu (P2)
- **Belirti:** `admin/admin` → `invalid_grant`.
- **Kök neden:** Şifre desktop `.env`'de (`change_me`), varsayılan değil.
- **Çözüm:** Değer desktop `.env`'den okundu ve ajana **yalnız komut satırı env'i** olarak verildi; hiçbir dosyaya/commit'e yazılmadı.
- **Ders:** Sır taşıma kanalı = env; doküman/paket/commit sır içermez.

### INC-17 — Keycloak healthcheck hiç geçmiyordu (P2, `e3fa044`)
- **Belirti:** Container `starting`'de takılı; compose uyarısı `The "line" variable is not set`.
- **Kök neden:** Healthcheck komutunda `"$line"` yazılmış; Compose değişken interpolasyonu yapıp **boşaltıyor** → `[[ "" == *" 200 "* ]]` hep false.
- **Çözüm:** `"$$line"` (Compose kaçışı). Taze container + `--import-realm` → `healthy`, realm 200, smoke yeşil.
- **Neden ajan yakalayamadı:** Sandbox'ta docker yok; healthcheck'i yerel stub'la test edip "geçti" dedi.
- **Ders:** Altyapı değişikliği stub'la doğrulanmaz; `docs/testing.md`'ye kapı olarak eklendi.

### INC-18 — İdempotency ölü hold'u diriltiyordu (P2, `c437e54`)
- **Belirti:** Süresi dolmuş hold, aynı `idempotency_key` ile gelen yeni istekte "başarılı" dönüyordu (yeni kilit yok, ölü kilit var).
- **Kök neden:** Idempotency sorgusu durum filtresi içermiyordu; plan D-P2-7 literal uygulandı.
- **Çözüm:** Replay yalnız `held`/`confirmed` için; terminal kayıt yeni hold üretir. Unique index **kısmi** oldu (`WHERE status IN ('held','confirmed')`), `23505` kolu da aktif hold okuyor. 3 test eklendi.
- **Nasıl bulundu:** Ajan bunu "literal sonuç" diye risk listesine yazdı, **soru sormadı**; insan incelemesi gerçek hata olduğunu belirledi.
- **Ders:** Spec literal ama ürün açısından yanlışsa **sorulur** (Kural 0 yaması: `docs/agent-brief.md`).

### INC-19 — DB'de period koruması yoktu (P2, `c437e54`)
- **Belirti:** `end_at <= start_at` yalnız uygulama katmanında engelleniyordu; DB'de karşılığı yoktu.
- **Kök neden:** Generated `tstzrange` ters aralıkta boş aralık üretir; `EXCLUDE` sessizce devre dışı kalır.
- **Çözüm:** `ck_holds_period CHECK (end_at > start_at)` + test. Nuance: `end_at == start_at` → **23514** (check), `end_at < start_at` → **22000** (generated column `tstzrange` daha erken hata verir). İkisi de reddedilir.
- **Ders:** "DB korur" iddiası testle kanıtlanır; SQLSTATE farkı dokümanda yazılmalı.

### INC-20 — `git worktree add ... main` reddedildi (P2)
- **Belirti:** `fatal: 'main' is already used by worktree`.
- **Kök neden:** `main` zaten ana ağaçta checkout; worktree aynı branch'i ikinci kez açamaz.
- **Çözüm:** Mutasyon testleri için `git worktree add --detach ../kirala-mut HEAD`.
- **Ders:** Mutasyon deneyi ana ağaca dokunmadan, ayrı detached worktree'de yapılır.

### INC-21 — Mutasyon düzenlemesi C# literal'ini bozdu (P2)
- **Belirti:** `error CS1010: Newline in constant`.
- **Kök neden:** Python ile aralık keserken çok satırlı string sabitinin ortasından kesildi.
- **Çözüm:** Artık `");` satırı kaldırılarak düzeltildi; mutasyon beklendiği gibi kırmızı verdi (1 yerine 50 kazanan).
- **Ders:** Otomatik metin kesme yerine `edit` aracıyla hedefli değişiklik.

### INC-22 — Ajan soru sormadı, risk yazdı (P2)
- **Belirti:** İki ajan da (A1, B) 0 soru sordu; belirsizlikleri kendi risk listelerinde raporladı.
- **Kök neden:** Kural 0 yalnız "kod yazmayı durduran" durumlar için yazılmış; "literal ama yanlış" kategorisi yoktu.
- **Çözüm:** `docs/agent-brief.md` §4'e eklendi: literal-ama-yanlış görünen durum **soru olarak** sorulur.
- **Ders:** Soru sayısı 0 olması her zaman iyi değil; **doğru soruyu sormak** kalibrasyon metriği.

### INC-23 — P0.5 pilotunda QA ajanı üç kez takıldı (P0.5)
- **Belirti:** QA ajanı görev ortasında 3 kez durdu/boşa döndü.
- **Kök neden:** Salt-okunur QA rolüne rağmen uygulama yapmaya çalıştı; görev paketi genişti.
- **Çözüm:** Paket daraltıldı (dosya listesi + kapılar), QA'ya yazma izni açıkça yasaklandı.
- **Ders:** Paket sınırı = kalite. Geniş paket, ajanı mimar olmaya iter.

### INC-27 — Docker Desktop köprü ağında dış DNS yok (P1)
- **Belirti:** `docker compose build` → `NU1301: Unable to load the service index for api.nuget.org`; `wget: bad address`.
- **Kök neden:** Build konteyneri köprü ağında dışarıyı çözemiyor (host ağında sorun yok; `--dns 1.1.1.1` de çözmedi). Aynı ağda `npm ci` de aynı duvara çarpar.
- **Çözüm:** İmajlar host ağıyla derlendi: `docker build --network=host -f <Dockerfile> -t kirala-<servis> .`. `compose build.network: host` **yetmez** — BuildKit `--allow=network.host` istiyor, compose build bunu geçiremiyor (INC-28).
- **Ders:** Çalışma zamanı ağıyla derleme ağı ayrı sorunlardır; "imaj derlendi" ≠ "konteyner çalışır".

### INC-28 — `docker compose build` + `network: host` entitlement hatası (P1)
- **Belirti:** `additional privileges requested: pass "--allow=network.host"`; compose v5.6.1 `build` bu bayrağı kabul etmiyor.
- **Kök neden:** Compose, `buildx bake` üzerinden derliyor; entitlement bayrağı bake'ta var, compose CLI'da yok.
- **Çözüm:** Derleme klasik `docker build --network=host` ile yapılıp imajlar `kirala-<servis>` olarak etiketlendi; `docker compose up -d` hazır imajları kullandı. Runbook'a yazıldı.
- **Ders:** Araç zinciri bir adımı desteklemiyorsa **etrafından dolanan belgelenmiş bir yol** bırak; sessizce "elle yaptım" deme.

### INC-26 — Seed sayısı testlere gömülüydü (P1, `MoreSeedItems`)
- **Belirti:** Liste sayfası için pazarda 9 ürün gerekti (6 + 3). Seed büyütülünce **5 test** kırıldı (`totalCount` 3, P_1 "9 ürün", P_4 "36 farklı görsel").
- **Kök neden:** Testler davranış yerine **veri sayısına** bağlanmıştı; P_4 ayrıca her ürünün ayrı görseli olmasını varsayıyordu (9 CC0 dosyası 36 ürüne yetmez).
- **Çözüm:** Sayılar `specs/0002` rev 3 ile güncellendi (9/pazar); P_4 "her tohum ürününün görseli var + 9 farklı dosya" olarak yeniden yazıldı; test-eklenen satırlar `created_at` sabit damgasıyla ayrıştırıldı (paylaşılan DB'de `Assert.All` null'a düşüyordu).
- **Ders:** Paylaşılan seed'e bağlı assert'ler kırılgandır; sayı yerine **değişmez** (id, sabit damga) üzerinden assert et.

### INC-24 — GetCalendar: UTC varsayımı mı, `Unimplemented` mı? (P2, `89760bf`)
- **Belirti:** Sözleşmede 5 RPC var; `GetCalendar` için ekipman saat dilimi kaynağı yok (D-P2-3). Ajan uydurma bir tz ile implemente etmeyi reddetti ve **sordu**.
- **Kök neden:** Takvim gün sınırı ekipmanın saat diliminde olmalı; Catalog'da `time_zone` alanı yok.
- **Çözüm:** `Unimplemented` + açık mesaj ("item time zone kaynağı yok") + bunu doğrulayan test. UTC varsayımı **yapılmadı**: yanlış gün sınırı sessiz hata üretirdi.
- **Ders:** Eksik veriyle "çalışıyor görünen yanlış" üretmektense yüzeyi dürüstçe kapalı bırak. Ajanın sorusu bu kararı insana taşıdı (Kural 0 yaması işe yaradı).

### INC-25 — Contracts projesi `Grpc.AspNetCore` referans ediyor (P2, açık)
- **Belirti:** `Kirala.Contracts.Availability` (yalnız mesaj/istemci kodu üretmeli) sunucu paketini referans ediyor.
- **Kök neden:** Üretilen kod `Grpc.Core.Api`'ye ihtiyaç duyuyor; onaylı paket listesinde `Grpc.Core.Api` yoktu, ajan onaylı dört paketle sınırlı kaldı.
- **Çözüm (geçici):** `Grpc.AspNetCore` üzerinden `Grpc.Core.Api` getirildi; çift kod üretimi yok.
- **Durum:** Açık — sözleşme projesine `Grpc.Core.Api` + `Google.Protobuf` yeterli olur; paket onayı ile sadeleştirilmeli.

### INC-29 — Python heredoc spec dosyasını sıfırladı (P3, 2026-11-05)
- **Belirti:** Toplu doc düzenlemesi sırasında `python3 - <<'EOF'` betiği `TypeError: write() argument must be str, not tuple` verdi; dönüşte `specs/0005-booking.md` **0 bayt** kalmıştı. Ayrıca değişiklik olmadığı halde boş bir commit (`229f206`) oluştu.
- **Kök neden:** `s = s.replace(...),` satırındaki sondaki virgül `str` yerine **tuple** üretti; `open(p,'w')` dosyayı **önce truncate** etti, `write()` sonra hata verdi. Boş commit ise `git add -A && git commit` çıktısı kontrol edilmeden atıldı.
- **Çözüm:** `git checkout HEAD -- specs/0005-booking.md` ile dosya geri yüklendi; boş commit `git reset --soft HEAD~1` ile alındı; betik "önce tüm replace'leri assert et, sonra tek seferde yaz" desenine çevrildi ve aynı düzenlemeler yeniden uygulandı (`9b6030b`).
- **Ders:** Dosya yazımı iki aşamalı olsun: **hazırla + doğrula → yaz**. `'w'` modu, hata durumunda içeriği kurtarmaz. Commit sonrası `git show --stat` ile boş commit kontrol edilmeli.

### INC-30 — gRPC gerçek konteynerde çalışmıyordu: `HTTP_1_1_REQUIRED` (P3, `8ee514b`)
- **Belirti:** `scripts/booking-smoke.sh` ilk gerçek koşuda `503 availability.unavailable`; booking logunda `HTTP/2 error code 'HTTP_1_1_REQUIRED'`.
- **Kök neden:** Availability Kestrel yalnız cleartext **HTTP/1.1** dinliyordu. gRPC h2c ister; TLS'siz bağlantıda ALPN olmadığı için HTTP/1.1 + HTTP/2 aynı portta çalışmaz. P2'de gRPC yalnız **in-process TestServer** (`WebApplicationFactory` + `CreateHandler`) ile test edildiği için gerçek taşıma hiç sınanmamıştı.
- **Çözüm:** `Kestrel__Endpoints__*` ile iki uç: 8080/Http1 (health) + 8081/Http2 (h2c); booking `Availability__GrpcAddress=http://availability:8081`; Dockerfile `EXPOSE 8080 8081`. Smoke **PASS**; DB: `bookings=1 cancelled`, `outbox=booking.confirmed+booking.cancelled`, `holds=1 cancelled`.
- **Ders:** In-process kanal gerçek ağ taşımasını kanıtlamaz. `docs/testing.md`'deki "altyapı değişikliği stub'la doğrulanmaz" kapısı tam bu sınıf hatayı yakalar; P2'de bu kapı uygulanmadığı için hata P3'e taşındı.

### INC-31 — Canlı reaper testinde durum değeri yanlıştı; DB kabul etti (P3-B, 2026-11-05)
- **Belirti:** Reaper'ı canlı doğrulamak için `bookings` tablosuna elle `status='PendingPayment'` satırı yazdım; reaper 2 tur boyunca kaydı görmedi (log yok, hata yok).
- **Kök neden:** Kod durumu **snake_case** saklıyor (`pending_payment`); EF dönüşümü bilinmeyen değeri eşleştirmedi. `status` kolonunda **CHECK constraint olmadığı** için yanlış değer sessizce kabul edildi — ne DB ne uygulama uyardı. Ayrıca `docker logs` boş olduğu için "reaper çalışmıyor" sanıldı; aslında aday sorgusu 0 satır dönüyordu.
- **Çözüm:** Satır `pending_payment` yapıldı; sonraki turda `reaper.cancelled` + `cancelled|pending_timeout` + yayınlanmış `booking.cancelled` (reason `pending_timeout`) görüldü. Borç #21: `status` için CHECK constraint eklenmeli.
- **Ders:** Enum'u metin olarak saklıyorsan **DB'de de** kısıtla; aksi halde kod dışı yazımlar sessizce geçersiz veri üretir. Canlı doğrulama verisi, kodun biçimini bilmeli (snake_case).

### INC-32 — Kısmi iade, ödemeyi tamamen `Refunded` işaretliyordu (P5-A, lead incelemesi)
- **Belirti:** P5-A ajanı AC-8'i "tutar ödemeyi aşmasın" diye okudu; `0,01` iadede ödeme `Refunded` oluyor, iade kaydı 0,01 kalıyordu. Ajan bunu açık soru olarak bildirdi (#1).
- **Kök neden:** AC-8 yalnız **üst sınırı** yazıyordu; plan D-P5-3 ise "tam iade" diyordu. Aradaki boşlukta ajan API sözleşmesini (OpenAPI'deki `amount` alanı) literal uyguladı — bu, para durumunun **yalan söylemesi** demek: 45,00 EUR'luk ödemenin 0,01'i dönerken `Refunded` yazmak.
- **Çözüm:** Spec rev 2: yalnız tam iade; `amount` boş veya ödeme tutarına eşit. Kısmi tutar → `400 refund.partial_not_allowed`; ret yolu durumu/refund kaydını/olayı **değiştirmez**. Kısmi iade (`refunded_amount` + kalan bakiye) P6'ya borç #25.
- **Ders:** Bir AC "şu sınırı aşamaz" diyorsa, sınırın **altındaki** davranışın ne olduğu da yazılmalı; yoksa ajan boşluğu en literal okumayla doldurur. Para servisinde "kısmi kabul" ile "tam işaretleme" bir arada olamaz.

### INC-33 — Void retry'ı 409 üretiyordu; telafi akışını "başarısız" gösterirdi (P5-A, ajan raporu #2)
- **Belirti:** Zaten `Voided` ödemeye ikinci void `409 payment.invalid_transition` dönüyordu (AC-6 literal).
- **Kök neden:** Capture **durumla** idempotent (D-P5-5) ama void değil; aynı API'de iki farklı idempotency felsefesi.
- **Çözüm:** Spec rev 2 / D-P5-5: zaten `Voided` → `200` aynı `Payment`, sağlayıcı çağrısı tekrar edilmez, yeni olay yok. `Captured`/`Refunded`/`Declined` → `409` (değişmez). Böylece P5-B telafi retry'ı gerçek hatayı "zaten yapıldı"dan ayırabilir.
- **Ders:** Telafi eden tarafın (compensator) tekrar denemesi **gündelik** bir olaydır; idempotent olmayan "iptal" uçları sahte hata üretir. Durum makinesinde aynı hedef duruma ikinci geçiş 200 olmalı.

### INC-34 — Docker komutları sessizce **boş** bir motoru hedefledi (ortam, 2026-11-05)
- **Belirti:** Desktop'ta `docker ps -a` boş döndü, `docker images`'da `kirala-*` imajları yoktu, `docker compose up` "port 5432 kullanımda" dedi. Önce "stack silinmiş, veriler gitmiş" sanıldı; 4 imaj yanlışlıkla yeniden derlendi.
- **Kök neden:** Desktop'ta **iki** Docker motoru var: yerel Engine (`unix:///var/run/docker.sock`, `default` context) ve Docker Desktop VM (`desktop-linux`). Aktif context `desktop-linux`'a dönmüştü; tüm komutlar boş VM'e gitti. Port çakışması ise yerel Engine'deki `kirala-postgres-1` (kesintisiz 21 saattir çalışıyor) ile VM'in aynı portu istemesiydi.
- **Çözüm:** `docker context use default`; stack 10 konteyner sağlıklı, hiçbir veri kaybı yok. Ders: desktop komutları `docker -c default` ile sabitlenmeli; `docker ps` boşsa **önce context** kontrol edilmeli.
- **Ders:** "Hiç konteyner yok" sonucu, "hepsi silinmiş" demek değildir; ortam katmanını (context/socket) doğrulamadan yıkıcı çıkarım yapılmamalı.

### INC-35 — Void edilmiş ödeme tahsil edilebiliyordu (`200`) — lead incelemesi (P5-A)
- **Belirti:** Rev 2 turunda ajan, void idempotency'sini eklerken aynı `if (payment.Status == PaymentStatus.Voided) return Success;` bloğunu **`CaptureAsync`'e de** kopyaladı (yorumu bile void'e ait). Sonuç: void edilmiş bir ödeme capture edildiğinde `200 Voided` dönüyordu; çağıran taraf "para çekildi" sanabilirdi.
- **Kök neden:** Kopyala-yapıştır + hiçbir AC'nin "void edilmiş ödemeyi tahsil etmek" durumunu kapsamaması. Testler yalnız AC'lerde yazan geçişleri sınıyordu; durum makinesinin **tüm** (durum × işlem) matrisi test edilmiyordu.
- **Çözüm:** Blok kaldırıldı, AC-6'ya "void edilmiş ödemede capture → `409`" eklendi ve testi yazıldı (`AC_6_void_kurallari`); mutation ile kanıtlandı (blok geri konunca test kırmızı). Lead commit'i `f281ec4`; merge `b1d7f82`.
- **Ders:** Bir metoda eklenen "başarı" yolu, komşu metoda kopyalanmamalı; kural durum makinesinin tamamı için yazılmalı. Lead incelemesi bu sınıf hatayı ajan testleri yeşilken yakaladı — "testler geçiyor" kapsamın tam olduğunu göstermez.

### INC-36 — Availability iç çağrı bütçesi (2 sn) Booking testini flake yaptı (P5-B, 2026-11-05)
- **Belirti:** `AC_14_tahsilat_hatasi_telafi` beklenen `payment.unavailable` yerine `availability.unavailable` ile düştü; 6 koşunun 2'sinde, rastgele. Ajan "paralel yük, geçici" diye not düşmüştü.
- **Kök neden:** `AvailabilityGrpcGateway.DeadlineSeconds = 2`. Hold onayı/iptali gerçek bir DB yazımı yapıyor ve testlerde DB uzak (10.200.0.2); yük altında 2 sn bütçesi aşılıyor. Test host'larının uygulama logları toplanmadığı için gRPC durum kodu (`DeadlineExceeded` mi `Unavailable` mı) yakalanamadı; ama deney bütçenin sebep olduğunu gösterdi: **2 sn → 6 koşuda 2 kırmızı; 5 sn → 6/6; 30 sn → 4/4 yeşil**.
- **Çözüm:** `DeadlineSeconds = 5` (Payment iç çağrısının 5 sn bütçesiyle hizalı, D-P5-4). Lead commit'i `c0216bf`. Borç #24 kapandı.
- **Ders:** İç çağrı bütçesi, DB yazan bir çağrı için komşu servisin bütçesinden küçük olmamalı; "geçici flake" demeden önce **ölçüm** yapılmalı (bütçe değiştirip tekrar koşmak ucuz bir deney). Teşhisi zorlaştıran şey test loglarının toplanmaması (borç #27).

### INC-37 — Zombi test: davranış değişti, test "yeşil" kaldı (P5-B, lead bulgusu)
- **Belirti:** `PaymentsModeTests.D_P3_3_real_modu_startup_hatasi` P5-B'den sonra da geçiyordu; oysa `real` modu artık **uygulandı** — testin iddiası ("real henüz yok, startup hatası") yanlıştı.
- **Kök neden:** Test `Assert.Contains("real", exception.ToString())` gibi **gevşek** bir assert kullanıyordu. `real` modunda artık eksik `Payment:BaseUrl` yüzünden hata veriliyor ve mesaj "Payments:Mode=real için..." olduğu için assert tesadüfen tuttu. Davranış değişince test iddiası güncellenmedi; ajan kapıları yeşil gördü.
- **Çözüm:** İki teste bölündü: (1) `real` + BaseUrl yok → startup hatası ve mesajda **`Payment:BaseUrl`** aranır; (2) `real` + BaseUrl var → host kurulur, gateway `PaymentHttpClient`. Commit `c0216bf`.
- **Ders:** Gevşek assert (alt dize araması) yanlış sebeple yeşil kalır. Davranış değiştiren dilimde **eski testin iddiası** da gözden geçirilmeli; "süite yeşil" bunu garanti etmez.

### INC-38 — Build önbellekleri depoda; `/tmp` yedeği kayboldu (2026-11-05)
- **Belirti:** `git status` `.dotnet-home/...` gösterdi. Depoda `.dotnet-home` 104 + `.nuget-packages` 1203 dosya **izleniyordu** (~627 MB). Ayrıca mutasyon kanıtı için `/tmp`'ye aldığım yedek bir sonraki komutta yoktu; M2 geri yüklenemedi ve o sırada koşan M3 ölçümü kirli sayılıp iptal edildi.
- **Kök neden:** `.gitignore` kuralları **izlenen** dosyaları kapsamaz; bu dizinler `.gitignore` eklenmeden önce bir `git add -A` ile eklenmişti. Sandbox'ta `/tmp` komutlar arasında kalıcı değil.
- **Çözüm:** `git rm -r --cached .dotnet-home .nuget-packages` (çalışma dosyaları yerinde kaldı), izlenen dosya sayısı 1649 → **342**. Mutasyon yedekleri artık `git checkout -- <dosya>` ile alınıyor. Borç #28: `.git` geçmişinde hâlâ ~66 MB önbellek blob'u var (tarih yeniden yazılmadı).
- **Ders:** Geri alma mekanizması **depo içinde** olmalı (git), geçici dizinde değil. `git add -A` sonrası `git status --short` ile ne eklendiğine bakılmalı.

### INC-39 — Seed olaylarının `occurredAt`'i geçmişteydi (P4-A, lead bulgusu)
- **Belirti:** Kod incelemesinde görüldü (ağ kesintisi sırasında, testler koşulmadan önce): `CatalogOutboxMessage.OccurredAt` ve zarfın `occurredAt`'i `item.UpdatedAt`'ten geliyordu; seed'de bu değer `SeededAt = 2026-01-01`. Yani her yeni olay "10 ay önce oluşmuş" görünüyordu.
- **Etki:** `outbox.pending_age_seconds` gauge'ı ~10 ay raporlardı (alarm paneli anlamsız), zarfın zaman çizelgesi yanıltıcı olurdu. Veri bozulması yok: tüketici LWW'yi `payload.updatedAt` ile yapıyor.
- **Kök neden:** "Olayın oluştuğu an" ile "kaynağın değiştiği an" tek alana sıkıştırılmıştı; seed'in deterministik `updatedAt`'i olay zamanı sanıldı.
- **Çözüm:** `SeedAsync` `TimeProvider` alıyor; `outbox.occurred_at` ve zarf `occurredAt` = `now`. `payload.updatedAt` = `item.UpdatedAt` (kaynak gerçeği) — LWW bu alanı kullanır. Testler ikisini ayrı doğruluyor (`OccurredAt == TestNow`, `payload.updatedAt == SeededAt`). Commit `4bbac54`.
- **Ders:** Zarf `occurredAt` **üretim anıdır**, iş nesnesinin zaman damgası değil. İkisini aynı alana koymak olay sağlığı metriklerini sessizce bozar.

### INC-40 — VPN kesintisi testleri ~40 dk durdurdu; "flake" sanılan kırmızı kesintinin belirtisiydi (ortam, 2026-11-05)
- **Belirti:** Ajan 20:56'da baseline aldı: 233/234, tek kırmızı `BookingCatalogTests.AC_14_katalog_dusuk_503`. Ardından `10.200.0.2` (Postgres/Rabbit/Mongo/ssh) tümü timeout; testler toplu düşmeye başladı. Lead kontrolü: internet var, `wg0` up, ama peer yok → desktop uyumuş/tünel düşmüş.
- **Kök neden:** Ortam katmanı (VPN + uyku). Kod/DB/RabbitMQ etkilenmedi: 11 konteyner kesintisiz ayaktaydı (`postgres` 24 saattir up). `AC_14`, Catalog'a erişemeyince beklenen 503 yerine başka kod gördüğü için düştü — kesintinin ilk belirtisiydi.
- **Çözüm:** Ajan kapıları koşmadan "bitti" demeyecek şekilde yönlendirildi (kod yazımına devam etti, commit'i hazır bekledi); hat 21:21'de dönünce sıralama: `AC_14` tek başına → Catalog → tam süite → mutasyonlar. Hepsi yeşil; `AC_14` hem tek başına hem süit içinde geçti.
- **Ders:** Toplu test düşüşünde **önce ortam** kontrol edilir (ssh/port/VPN), sonra kod. "Muhtemelen flake" demek için ölçüm gerekir. Uzun kesintide ajanı durdurmak yerine **kod yazımına devam ettirmek** doğruydu: 40 dk boşa gitmedi, süite hazır bir commit vardı.

### INC-41 — Mongo'da tarihler alt belge olarak saklanıyordu (P4-B, lead bulgusu)
- **Belirti:** Canlı doğrulamada `items` dokümanına baktım: `updatedAt`/`indexedAt` `{DateTime, Ticks, Offset}` **alt belgesi** olarak yazılmıştı (ISO string + ticks + offset). Sıralama "çalışıyordu" çünkü ISO-8601 UTC string'leri sözlüksel olarak da sıralı.
- **Etki:** Tarih aralığı sorguları, farklı ofsetli değerler, dış araçlar (mongosh/BI) ve indeks verimliliği sessizce bozuk. P4-C'de `updatedAt` sıralaması bir gün "yanlış ama fark edilmeyen" sonuç üretecekti.
- **Kök neden:** `MongoDB.Driver`'ın `DateTimeOffset` varsayılan serializer'ı alt belge üretiyor; kod bunu hiç kontrol etmemişti (testte yalnız `Assert.NotEqual(default, IndexedAt)` vardı).
- **Çözüm:** `MongoDbContext` statik kurucusunda `DateTimeOffsetSerializer(BsonType.DateTime)` kaydı; `AC_5` testi artık **BSON tipini** de doğruluyor (`BsonType.DateTime` + UTC değer). Mutasyonla kanıtlandı (serializer kaldırılınca test kırmızı). Read model boşaltılıp backfill yeniden koştu; canlıda tarihler `ISODate`. Commit `e349f3d`.
- **Ders:** "Sıralama doğru görünüyor" depolama biçiminin doğru olduğunu göstermez. Read model'de tarih/para gibi alanların **BSON tipini** test et; alt belge, string ve Decimal128 birbirine benzemez.

### INC-42 — Test trafiği canlı tüketicinin kuyruğunu kirletti (P4-B, lead bulgusu)
- **Belirti:** Canlı DLQ'da 3 mesaj buldum; biri benim zehirli mesajım, ikisi **test** kaynaklıydı (`{"warmup":true}` ve `producer` uyuşmazlığı olan bir zarf). Sebep: `RabbitMqOutboxTransportTests` gerçek `kirala.events` exchange'ine **`item.upserted`** routing key'iyle yayın yapıyordu; canlı tüketici de tam o anahtara bağlı.
- **Kök neden:** Testler kuyruk izolasyonu için son ek kullanıyordu ama **routing key** paylaşılıyordu; yayıncı testi (P4-A'da yazıldı) tüketici canlıya çıkınca (P4-B) çakıştı. Kimse fark etmezdi: testler yeşil, canlı DLQ sessizce kirleniyor.
- **Çözüm:** Transport testi test kapsamlı anahtarlar kullanıyor (`test.warmup`, `test.item.upserted`; bağlama `test.item.*`). Exchange adı yine `kirala.events` (sözleşme kanıtı korunur). Commit `e349f3d`.
- **Ders:** Paylaşılan broker'da **hem kuyruk hem routing key** test kapsamlı olmalı. Ayrıca canlı ortamda test koşarken üretim kuyruğunu izlemek, bu sınıf sızıntıyı görünür kılar (bu turda tam olarak öyle yakalandı).

### INC-43 — Konteynerler host'a yayınlanan portlara erişemiyor; BFF issuer tasarımı değişti (P6 planı, lead bulgusu)
- **Belirti:** Compose içinden Keycloak'a erişim planlanırken `catalog` konteynerinden host'a (`10.200.0.2`) yapılan `/dev/tcp` denemeleri 5432/5080/8081 için **timeout** verdi; `host.docker.internal` çözülmüyor, `172.17.0.1:8081` de kapalı. Host→konteyner yönü (yayın portları) çalışıyor.
- **Kök neden:** Desktop Docker köprüsünde konteyner→host INPUT trafiği kapalı (yerel politika). Bu, "BFF Keycloak'a host IP'sinden gider" varsayımını geçersiz kılar; aynı token farklı bileşenlerde farklı `iss` görürse JWT doğrulaması kaçınılmaz 401 verir.
- **Çözüm:** D-P6-6 revize: Keycloak `KC_HOSTNAME=http://keycloak:8081` (token'lar hangi adresten istenirse istensin `iss` sabit; Host başlığı deneyiyle doğrulandı). Booking/BFF discovery/JWKS'i **iç** adresten, tarayıcı authorize'u **dış** adresten (`10.200.0.2:8081`) kullanır. Plan + P6-A/B paketleri güncellendi (commit `2487cbf`).
- **Ders:** Yerel ağ varsayımlarını ölçmeden mimari karara yazma; issuer tekliği, taşıma adresinden bağımsız kurulmalı.

### INC-44 — `KC_HOSTNAME` login formunu iç adrese sabitledi; tarayıcı akışı kırıldı (P6-B öncesi, lead bulgusu)
- **Belirti:** `KC_HOSTNAME=http://keycloak:8081` ile alınan token'ın `iss`'i doğruydu (P6-A smoke PASS), ancak authorize sayfasındaki form `action` URL'si `http://keycloak:8081/login-actions/...` oldu. Laptop tarayıcısı `keycloak` adını çözemediği için BFF login akışı tamamlanamaz.
- **Kök neden:** Keycloak `KC_HOSTNAME` yalnız `iss`'i değil, ürettiği **tüm URL'leri** (form action, redirect) sabitler. P6-A'da yalnız `iss` doğrulandığı için hata görünmedi; BFF login formu canlı denenince ortaya çıktı.
- **Çözüm:** `KC_HOSTNAME` kaldırıldı; Keycloak isteğin host'undan `iss` üretir. Booking **iki issuer** kabul eder (`Auth:Issuers`: iç `keycloak:8081` JWKS için, dış `10.200.0.2:8081` tarayıcı/smoke için; aynı realm, ortak anahtarlar). BFF'te authorize/end_session dış, token/JWKS ortama göre. Compose `AUTH_END_SESSION_URL` de dış adres. Plan D-P6-6 rev 3, spec rev 3.
- **Ders:** Kimlik yapılandırmasını yalnız `iss` ile değil, **tarayıcının gördüğü tüm URL'lerle** (form action, redirect, logout) doğrula; "smoke PASS" tek başına yeterli değil.

### INC-45 — VPN yine koptu: 16 Booking testi 500 + psql asıldı; sebep ağdı (2026-11-06 00:20)
- **Belirti:** P6-A2 tam süit koşusunda 16 Booking testi `InternalServerError` + `Test Collection Cleanup Failure (NpgsqlException)`; hemen ardından ssh `Connection timed out`, ping %100 kayıp, `wg0` up ama trafik yok. Ajan da 8081/5082/5080 timeout bildirdi.
- **Kök neden:** Desktop'a giden VPN tüneli koptu (INC-40 tekrarı). Testlerin kırmızısı kod değil, altyapıydı; kısa süre önce aynı süit yeşildi.
- **Çözüm:** Ağ dönene kadar bekle; testleri tekrar koş. Kod değişikliği yok. (Bu satır yazıldığında ağ hâlâ yok.)
- **Ders:** Çok sayıda test aynı anda 500/DB hatası veriyorsa önce altyapıyı (ping/ssh/DB) kontrol et; tek tek teste bakmak yanıltır.

### INC-46 — Compose BFF callback 401: ID token `iss` token endpoint'inden değil authorize host'undan (2026-11-06 06:35)
- **Belirti:** Laptop dev'te `auth-smoke` PASS; aynı imaj compose'da (`WEB_URL=http://10.200.0.2:8080`) callback'te `401 auth.login_failed`.
- **Kök neden:** Compose `AUTH_KEYCLOAK_ISSUER=http://keycloak:8081/...` (iç) idi; ama ID token **authorize isteği sırasında** üretildiği için `iss` tarayıcının gittiği dış adrestir (`10.200.0.2:8081`). Ölçüm: dış authorize → iç token exchange ile alınan ID token `iss=http://10.200.0.2:8081/realms/kirala`, `nonce` doğru.
- **Çözüm:** Compose `AUTH_KEYCLOAK_ISSUER` de dış adres (token/JWKS iç adreste kalır). Plan D-P6-6'daki "compose: iç" varsayımı yanlıştı, düzeltildi.
- **Ders:** `iss`, token'ı hangi endpoint'in döndürdüğüne değil, oturumun hangi host'ta başladığına bağlı; ID token'ı "token endpoint host'u" varsayarak doğrulamak yanıltır.

### INC-47 — Refresh `invalid_grant`: Keycloak refresh token `iss`'ini istek host'una göre doğruluyor (2026-11-06 06:40)
- **Belirti:** INC-46 düzeltmesinden sonra compose smoke `BFF refresh` adımında `401 auth.invalid_token`; elle ölçümde **iç** token endpoint'ine yapılan refresh `400 invalid_grant: Invalid token issuer. Expected 'http://keycloak:8081/realms/kirala'`, **dış** endpoint'e aynı token'la refresh `200`.
- **Kök neden:** Keycloak (26) refresh token'ın `iss`'ini isteğin host'undan türetilen issuer ile karşılaştırıyor. Dışarıda alınan refresh token içeride tüketilemiyor. Konteynerler host'a yayınlanan portlara erişemediği için (INC-43) iç adres tek yol.
- **Çözüm:** `KC_HOSTNAME=http://10.200.0.2:8081` (dış) + `KC_HOSTNAME_STRICT=false` + `KC_HOSTNAME_BACKCHANNEL_DYNAMIC=true`. Ölçülen sonuç: dış keşif `issuer`/`jwks` dış; **iç** keşif `issuer` dış **ama `jwks_uri` iç** (`http://keycloak:8081/...`). Böylece: tarayıcı formu/`iss` dış, iç exchange+refresh `200`, Booking keşfi iç JWKS'e gidiyor.
- **Yan bulgu:** Keycloak dev'de kalıcı DB'si yok (H2, volume yok) → her yeniden oluşturmada realm yeniden içe aktarılır: **kullanıcı parolaları ve imza anahtarları yenilenir**. Sonrasında `keycloak-smoke` (parolalar) + Booking'in yeniden başlatılması (JWKS/keşif önbelleği) gerekir. Runbook'a eklendi.
- **Ders:** `KC_HOSTNAME`'i "iss'i sabitle" aracı sanmak yetmez; refresh token doğrulaması ve iç `jwks_uri` ayrı ayrı ölçülmeli. `KC_HOSTNAME_BACKCHANNEL_DYNAMIC`, konteyner→host trafiği kapalıyken doğru araç.

### INC-48 — `PUT /clients/{id}/client-secret` Keycloak'ta yok: istemci secret'ı yazılamadı (P6-C1, canlı)
- **Belirti:** `keycloak-smoke` canlıda `✗ booking-payment secret ayarlanamadı (HTTP 404)`; istemci ve rol oluşturulmuş, yalnız secret adımı düşüyor.
- **Kök neden:** Keycloak 26'da `PUT /admin/realms/{realm}/clients/{id}/client-secret` diye bir uç **yok**: `GET` ve `POST` var (POST rastgele secret **üretir**), belirli bir değeri yazmak için istemci temsili `PUT /clients/{id}` gövdesinde `secret` alanı gönderilir. Testte/admin API'de sınanmadan yazılan yol canlıda 404 verdi.
- **Çözüm:** `keycloak-smoke` secret adımı `PUT /clients/{id}` + `{"secret": ...}` olarak düzeltildi (commit `4f884e8`); canlıda secret yazıldı, client_credentials token'ında `aud ⊇ payment-api` + `roles ⊇ service` doğrulandı. `payment-smoke` ve `booking-smoke` PASS.
- **Ders:** Keycloak admin API'sinin "yazma" uçları canlıda sınanmadan script'e konmamalı; `GET`/`POST`'un varlığı `PUT`'un varlığını kanıtlamaz.

### INC-49 — Desktop yine erişilemez: P7 canlı doğrulaması yapılamadı (2026-11-06 09:30)
- **Belirti:** `sync-desktop.sh` → `ssh: connect to host 10.200.0.2 port 22: Connection timed out`; ping `10.200.0.2` %100 kayıp, VPN gateway `10.200.0.1` sağlıklı.
- **Kök neden:** Desktop makine kapalı/uykuda (INC-45 tekrarı); istemci tarafı ve VPN sağlam.
- **Çözüm:** P7 kodu `feature/0011-search-ui` dalında duruyor; yerel kapılar yeşil (`tsc` 0, `next build` başarılı, 4 dil JSON, `grep 'İstanbul'` boş). Canlı doğrulama (imaj derleme + `10.200.0.2:8080` curl) ve merge, desktop dönünce yapılacak. Kod değişikliği yok; merge edilmedi.
- **Çözüm (tamamlandı 09:40):** Ağ ~10 dk sonra döndü; sync + web imajı derlendi, P7'nin 8 AC'si canlıda doğrulandı ve merge edildi (tag `p7`). Kod değişmedi.
- **Ders:** Merge kapısı canlı kanıt istiyorsa ağ durumu işi bloke eder; dalı hazır tutup beklemek, kanıtsız merge'den doğrudur.

### INC-50 — P10 doğrulamasında tek test flake'i + desktop Postgres kısa kesintisi (2026-11-06 11:55)
- **Belirti:** Ajanın 1. tam koşusunda `Booking.Tests` `AC_14...` tek test kırmızı, 2. tam koşuda `Payment.Tests` `AC_15...` kırmızı; her ikisi tek başına PASS. Ayrı bir Booking-only koşusunda 94 test hata verdi; aynı dakikalarda desktop'taki Postgres bağlantıları koptu (`10.200.0.2:5432`).
- **Kök neden:** Testler paylaşılan uzak altyapıya (desktop Postgres/RabbitMQ) bağlı; kısa ağ/DB kesintileri rastgele tek testleri düşürüyor. Script değişikliğiyle ilgisi yok (yalnız `gen-dev-certs.sh`).
- **Çözüm:** Tek test retry'ları ve 3. tam koşu **297/297 PASS**; lead'in bağımsız tam koşusu da **297/297** (exit 0). Kod değişikliği gerekmedi.
- **Ders:** Bu flake sınıfı bilinen borç #19; kırmızıyı merge kararına çevirmeden önce tek test + tam koşu tekrarı ve altyapı sağlığı kontrol edilmeli.

### INC-51 — P11 tam koşusunda tek Booking testi 503: canlı smoke'larla eşzamanlı yük (2026-11-06 12:46)
- **Belirti:** Lead'in P11 tam koşusunda `Booking.Tests.BookingPaymentTests.AC_13_gercek_payment_ile_create` tek test **503 ServiceUnavailable** ile kırmızı (beklenen 201). Aynı dakikalarda `auth-smoke`/`booking-smoke`/`payment-smoke`/`keycloak-smoke` ve web imaj derlemesi paralel koşuyordu.
- **Kök neden:** Test in-process Booking/Payment host'ları + paylaşılan desktop Postgres kullanıyor; eşzamanlı smoke trafiği ve imaj derlemesi altında tek istek 503'e düştü (taşıma/DB kaynak rekabeti). Test tek başına **PASS**, ardından yüksüz tam koşu **297/297 PASS**. Kod regresyonu yok (P11 frontend/realm/script değişiklikleri .NET'i etkilemiyor).
- **Çözüm:** Tam koşu yüksüz tekrarlanınca yeşil; kanıt için tek test + tam koşu çıktısı alındı. Merge engellenmedi.
- **Ders:** Canlı smoke'lar ile entegrasyon testlerini **paralel** koşmak flake üretiyor; süit koşusu sırasında desktop'a yük bindirmemeli (borç #19'un operasyonel ayağı).
- **Tekrar (P12-A, 13:29):** Yine aynı hatayı yaptım (süit koşarken `keycloak-smoke` çalıştı); `AC_14_tahsilat_hatasi_telafi` tek test `Assert.NotNull` ile kırmızı, tek başına PASS, yüksüz tam koşu **297/297**. Kural: süit sırasında hiçbir canlı smoke/desktop işi koşmayacak.
- **Tekrar (P18, 23:00):** P18 merge öncesi tam süitte Booking'ten **1** test kırmızı düştü (adı kaydedilmedi; çıktı filtrelenmişti), Booking süiti tek başına **107/107 PASS** iki kez; P18 merge sonrası tam süit **323/323**. Sınıf aynı: yük/paralellik flake'i — kırmızıyı merge kararına çevirmeden önce tek başına koşu.
### INC-52 — `keycloak-smoke` realm PUT'u mevcut istemci alt nesnelerini güncellemiyor (P12-B, canlı)
- **Belirti:** `realm-kirala.json`'a https redirect URI'ları + `post.logout.redirect.uris` eklendi; `keycloak-smoke` realm PUT **204** döndü ama canlı `kirala-web` GET'i eski http redirect'leri ve `postLogout="+"` gösterdi; tarayıcı login'i `invalid_redirect_uri` ile kırıldı.
- **Kök neden:** Keycloak'ta `PUT /admin/realms/{realm}` yalnız realm düzeyi ayarları günceller; istemciler ayrı varlıklardır. Taze import (`--import-realm`) JSON'daki istemciyi oluşturur, mevcut realm'de istemci alt nesnesi PUT ile senkronlanmaz. Bu, "realm JSON = uygulandı" varsayımının istemci alanlarında kırılmasıdır.
- **Çözüm:** `keycloak-smoke.sh`'a `sync_realm_client kirala-web` eklendi: JSON temsilini `PUT /clients/{uuid}` ile uygular (secret'lı istemciler ellenmez). Kanıt: canlı istemci bilinçli olarak bozuldu (`redirectUris=["http://localhost:3000/*"]`, `postLogout="+"`), smoke koşusu **204** ile JSON değerlerini geri yükledi; GET doğruladı.
- **Ders:** Smoke "PASS" dese de config'in **canlı GET** ile doğrulanması gerekir; realm PUT ≠ istemci senkronu. Benzer risk diğer alt nesnelerde (protocol mapper, rol) de var.

### INC-53 — Paralel P13 süitinde Availability 50-paralel testi tek koşuda kırmızı (2026-11-06 14:30)
- **Belirti:** P13 ajanının paralel `dotnet test` koşusunda `Availability.Tests.HoldConcurrencyTests.AC_4_50_paralel_istek_tek_kazanan` kırmızı (296/297); test tek başına PASS, `-m:1` ile ve aynı komut tekrarında **297/297**.
- **Kök neden:** 50 paralel istekli yarış testi, süit koleksiyonları paralel koşarken makine/DB yükü altında zamanlama hassasiyeti gösteriyor (kod regresyonu değil).
- **Çözüm:** Yüksüz koşu ve lead'in bağımsız tam koşusu **297/297** (exit 0). Test zayıflatılmadı.
- **Ders:** Bu test bilinçli bir yarış testi; CI'da paralel süit + yük altında flake üretebilir (borç #19). Kırmızıda önce tek başına + yüksüz tekrar.

### INC-54 — Keycloak container'ı yeniden oluşturulunca realm sıfırdan içe aktarıldı: giriş ve servis secret'ları bozuldu (2026-11-06 15:42, P14 canlı doğrulaması)
- **Belirti:** P14 canlı doğrulamasında (stack `~/kirala`'dan yeniden `up -d` edildikten sonra) tarayıcı girişi **"Invalid username or password"**; aynı anda `POST /api/bookings` **503 `availability.unavailable`** (Booking log: `auth.token_endpoint_status client=Availability status=401`). `/[locale]/bookings` boş; kullanıcının P14 öncesi oluşturduğu rezervasyonlar görünmüyor.
- **Kök neden:** Keycloak `start-dev --import-realm` ile çalışıyor ve **`/opt/keycloak/data` için kalıcı volume yok** (yalnız `import` ve `certs` bind-mount). Container **yeniden oluşturulunca** (imaj/konfig/`--force-recreate`/proje dizini değişimi — `docker restart` değil) dev-file H2 veritabanı sıfırlanıyor; realm `realm-kirala.json`'dan yeniden içe aktarılıyor. Bu dosyada kullanıcıların **`credentials` alanı yok** → parolalar yok (giriş imkânsız), kullanıcı ID'leri **yeni rastgele UUID** (eski `sub`'a bağlı rezervasyonlar sahipsiz kalıyor), istemci secret'ları da yeniden üretiliyor → compose `.env`'deki `KEYCLOAK_BOOKING_*_SECRET` ile uyuşmuyor.
- **Çözüm (geçici, uygulandı):** Desktop `.env`'deki iki servis secret'ı env olarak verilip `keycloak-smoke.sh` çalıştırıldı (parolaları `kirala_dev`'e sıfırlar, istemci secret'larını `.env` ile eşitler, `aud`/rol senkronu). Ardından giriş, `GET /api/bookings` ve `/[locale]/bookings` (Kamera/€45.00/Confirmed + iptal düğmesi) doğrulandı. **Kural: Keycloak container'ı yeniden oluşturulduysa elle giriş denemeden önce `keycloak-smoke.sh` koşulmalı** (`.env` varlığında `KEYCLOAK_BOOKING_*_SECRET` otomatik okunur; laptop'tan koşuluyorsa env ile geçin).
- **Ders:** Dev'de "Keycloak healthy" girişin çalıştığı anlamına gelmiyor; kimlik deposunun kalıcılığı ayrı bir altyapı kararı. Kalıcı çözüm borç #53 (KC_DB=postgres — `keycloak` DB/rolü zaten hazır — veya `/opt/keycloak/data` için named volume; ayrıca realm JSON'a sabit kullanıcı ID'leri). Rezervasyonlar kullanıcı `sub`'ına bağlı olduğundan, kimlik deposu sıfırlanınca **veri kaybı değil sahiplik kaybı** görülür; bu ancak sabit ID ile önlenir.


---

### INC-55 — Bazı kullanıcılarda BFF callback **502**: nginx varsayılan başlık tamponu (2026-11-06 20:19, #36 ekran görüntüsü hazırlığı)
- **Belirti:** #36 için "boş liste" görüntüsü almak üzere geçici bir müşteri (`empty@kirala.test`, `customer` rolü) açıldı; Keycloak login POST **302** dönüyor, ardından BFF callback `https://10.200.0.2/api/auth/callback?...` **502 Bad Gateway** (nginx). Demo kullanıcıda aynı akış **302** ile çalışıyordu. nginx error log: `upstream sent too big header while reading response header from upstream`.
- **Kök neden:** BFF callback yanıtı üç büyük çerez yazar (`kirala.at` + `kirala.id` + `kirala.rt`) ve üç geçici çerezi siler → 6 `Set-Cookie` başlığı. **Ölçüm:** demo oturumda callback yanıt başlığı **4038 bayt** (nginx varsayılan `proxy_buffer_size` 4k = 4096'ya kıl payı). `empty@kirala.test` token'ı daha büyük (access 1354 vs 1131 bayt) → başlık 4096'yı aşıyor, nginx upstream yanıtını **502**'ye çeviriyor. Yani hata kullanıcıya/oturuma göre **rastgele** görünür: aynı sayfa bir kullanıcıda açılır, diğerinde giriş 502 olur.
- **Çözüm (uygulandı):** `infra/nginx/nginx.conf` `http` bloğuna `proxy_buffer_size 16k`, `proxy_buffers 8 16k`, `large_client_header_buffers 4 16k` eklendi (üç çerezin toplamı için geniş pay). `docker compose ... restart nginx` (Keycloak'a dokunulmadı, INC-54 riski yok), `nginx -t` **OK**; ardından `empty@kirala.test` girişi **302** ve sayfa **200** (boş durum panosu). Kanıt: düzeltme sonrası 6 dakikalık log penceresinde **yeni** `too big header` satırı yok, `auth-smoke` **PASS** (BFF login/callback/çerez/refresh/logout adımları), `/[locale]/bookings` 2 satır (Cancelled + Confirmed). Geçici kullanıcı silindi (**204**).
- **Ders:** "Giriş bazı kullanıcılarda çalışmıyor" sınıfı hatalarda önce **yanıt başlığı boyutu** ölçülmeli: BFF üç JWT'yi çerezde taşıdığı için başlık 4 KB sınırına çok yakın (4038/4096). Kök tasarım sorunu duruyor → borç #55. Tamponu büyütmek semptomu kapatır; sınır yine de tavana bağlıdır.

### INC-56 — `_comment` alanı realm import'unu çökertti: Keycloak strict JSON (2026-11-06 20:38, P15 canlı)
- **Belirti:** P15 ilk uygulamasında Keycloak konteyneri başlamadı: `ERROR: Failed to run import` +
  `Unrecognized field "_comment" (class org.keycloak.representations.idm.RealmRepresentation)`; healthcheck
  hiç geçmedi (crash-loop), `docker compose ps` "starting".
- **Kök neden:** Paket/plan "realm JSON'a dev-only uyarısı ekle" dedi; JSON'da yorum olmadığı için `_comment`
  anahtarı yazıldı. Keycloak `RealmRepresentation` **bilinmeyen alanı reddeder** (strict, `FAIL_ON_UNKNOWN_PROPERTIES`).
  Yani JSON'a eklenen her yardımcı alan import'u kırar — ajanın statik doğrulaması (`json.load`) bunu yakalayamaz.
- **Çözüm:** `_comment` kaldırıldı; uyarı artık `docs/runbook.md` (P15 bölümü) ve `docs/security.md` (§Sırlar
  istisnası) içinde. `up -d --force-recreate keycloak` → `Realm 'kirala' imported`, `user_entity` sabit ID'lerle.
- **Ders:** Config dosyasının **şeması** da doğrulanmalı: "JSON geçerli" ≠ "bu ürün kabul ediyor". Import eden
  bileşenin tipini bilmiyorsak alan eklemeyelim; notu dosya yerine dokümanda tutalım. Canlı doğrulama olmadan
  bu sınıf hata merge'e giderdi.

### INC-57 — Realm yeniden import edilince ilk API isteği 401 (JWKS önbelleği) (2026-11-06 20:44, P15 canlı)
- **Belirti:** `keycloak` DB'si sıfırlanıp realm JSON'dan yeniden import edildikten hemen sonra
  `keycloak-persistence-check.sh` `GET /api/bookings` adımında **401** aldı (`direct grant` PASS, token geçerli).
  Aynı token ile yapılan sonraki istekler **200**; script ikinci koşuda baştan sona **PASS**.
- **Kök neden:** Fresh import yeni imza anahtarı üretir; Booking/Payment/Availability JwtBearer'ın JWKS önbelleği
  eski `kid`'i tutar. İlk istek doğrulamada düşer, arka plandaki metadata yenilemesinden sonra sonrakiler geçer.
  Yani hata kalıcı değil, **bir isteklik**; ancak "sıfırlama sonrası giriş çalışmıyor" gibi görünür.
- **Çözüm:** Kod değişikliği yok (davranış .NET varsayılanı); runbook'a "ilk isteği tekrarla veya
  `docker compose restart booking payment availability`" notu eklendi. `keycloak-persistence-check.sh`
  bilinçli olarak **retry içermiyor** (hatayı gizlemesin); ikinci koşu PASS.
- **Ders:** Operasyonel sıra önemli: realm sıfırlama sonrası servislerin anahtar önbelleğini tazelemek
  (restart) ya da ilk isteği ısınma kabul etmek gerekir. Smoke/check script'lerinde bu tek seferlik 401'i
  "FAIL" sayıp merge bloklamak yerine, önce restart/retry ile gerçek durumu ayırt etmeli.

### INC-58 — Keycloak token uç noktasında tek seferlik TLS EOF (2026-11-06 21:26/21:35, P16 canlı)
- **Belirti:** `auth-smoke` ve `booking-smoke` ilk koşularında `curl: (55) OpenSSL SSL_read: unexpected eof while reading` ile "token alınamadı"; aynı komut hemen tekrarlandığında **PASS**. Keycloak loglarında hata/exception yok (yalnız smoke'ların bilinçli negatif akışları: `invalid_code`, `invalid_token`, reuse exceeded).
- **Kök neden:** Kesinleşmedi (istemci tarafı TLS okuma EOF'u, sunucu tarafı log yok). En olası açıklama laptop ↔ desktop dev ağının tek paketlik kesintisi ya da Keycloak 8443 bağlantı kabulünün anlık gecikmesi.
- **Çözüm:** Komut tekrarlandı; iki smoke da PASS. Kod değişikliği yok.
- **Ders:** Dev ağında tek seferlik TLS/bağlantı hataları "kod bozuk" sanılabilir; smoke tekrarlanmadan kırmızı ilan edilmemeli. Tekrarlarsa desktop ağ/TLS tarafına bakılmalı.

### INC-59 — Catalog imajı restore katmanında düştü: Kirala.Auth csproj eksik (2026-11-07 19:47, P20-A canlı)
- **Belirti:** `docker build -f src/Services/Catalog/Catalog.Api/Dockerfile` → `error NETSDK1004: Assets file '/src/src/Shared/Kirala.Auth/obj/project.assets.json' not found`. Lokal `dotnet build`/`dotnet test` bu sırada **yeşildi** (403/403).
- **Kök neden:** P20-A'da Catalog, JWT doğrulaması için `Kirala.Auth` projesine referans verdi; Dockerfile'ın restore katmanı yalnız `Kirala.Messaging` + `Catalog.Api` csproj'larını kopyalıyordu. `--no-restore` publish'i eksik assets ile düştü.
- **Çözüm:** Dockerfile'a `COPY src/Shared/Kirala.Auth/Kirala.Auth.csproj src/Shared/Kirala.Auth/` satırı restore'tan **önce** eklendi; imaj derlendi, üç imaj (catalog/search/web) başarıyla build edildi.
- **Ders:** Yeni proje referansı eklemek **Dockerfile sözleşmesini** de değiştirir; birim/entegrasyon testleri restore katmanının eksikliğini yakalamaz. İmaj derlemesi canlı doğrulamanın ilk adımı olmalı, sonrası değil.

### INC-60 — Keycloak admin API sabit `id`'yi yok saydı; vendor kullanıcı rastgele ID aldı (2026-11-07 19:35, P20-A)
- **Belirti:** `keycloak-smoke.sh` `vendor@kirala.test` kullanıcısını realm JSON'dan oluşturdu, ancak `keycloak-persistence-check.sh` **FAIL**: beklenen `aaaaaaaa-0000-0000-0000-000000000001`, gelen `e4f41f88-…`. Demo/support/admin sabitti (onlar realm **import**'uyla gelmişti).
- **Kök neden:** Keycloak 26.0 `POST /admin/realms/{realm}/users` gövdedeki `id` alanını kullanmaz; kullanıcı kimliğini sunucu üretir. Sabit ID yalnız tam realm import'unda (`--import-realm` / `RealmRepresentation`) korunur.
- **Çözüm:** P15 runbook yoluna göre `keycloak` DB'si DROP/CREATE edilip Keycloak yeniden başlatıldı → `Realm 'kirala' imported`; dört kullanıcı da JSON'daki sabit ID'lerle geldi. Ardından `keycloak-smoke` (secret senkronu) + servis restart'ı (JWKS, INC-57) → `keycloak-persistence-check` **4/4 sabit** PASS, demo'nun **32 rezervasyonu** korundu.
- **Ders:** "Kullanıcıyı admin API ile oluştur" ile "kullanıcıyı JSON'dan import et" aynı şey değil; sabit kimlik gerekiyorsa **import** tek yol. Bu yüzden `keycloak-smoke` yalnız eksik kullanıcı/rol kurar, **ID garantisi vermez** — garantiyi `keycloak-persistence-check` ölçer.

### INC-61 — P20-B ilk tam süit koşusunda 2 flake (2026-11-07 21:47, lead doğrulaması)
- **Belirti:** Ajanın 465/465 raporundan sonra lead'in ilk tam koşusunda `Kirala.Messaging.Tests` 1 ve `Booking.Tests` 1 test kırmızı (süit: Failed 2). Hata adları yakalanmadı (çıktı `tail` ile kırpıldı; Messaging hatası RabbitMQ bağlantı yığını içeriyordu).
- **Kök neden:** Kesinleşmedi; paylaşımlı desktop Postgres/RabbitMQ üzerinde tam süit paralel koşarken kaynak yarışı (borç #19 ve INC-50/53 ailesi). İzole tekrar koşularda iki proje de yeşil.
- **Çözüm:** `Kirala.Messaging.Tests` tek başına **8/8**, `Booking.Tests` tek başına **121/121**, ardından tam süit **465/465** PASS. Kod değişikliği yok.
- **Ders:** Tam süit kırmızısında önce **hangi test** olduğunu yakala (`--logger "console;verbosity=normal"` veya log dosyası); `tail` ile isim kaybetmek teşhisi zorlaştırıyor. Flake şüphesinde izole tekrar + tam süit tekrarı zorunlu.

### INC-62 — `settlement-smoke.sh` yanlış kırmızı verdi: dosya adı uyuşmazlığı (2026-11-07 21:52, canlı)
- **Belirti:** Smoke satış/summary/ledger adımlarını geçti, iade sonrası `summary: 'commissionReversed' beklenen 6.75, gelen 0` ile düştü. Aynı anda API elle sorgulandığında `commissionReversed=6.75` dönüyordu; DB'de ters kayıt doğruydu.
- **Kök neden:** Betikte iade sonrası özet çağrısı `call summary ...` adıyla yazılıyor (`summary.json`), ama doğrulamalar `$TMP_DIR/summary-refund.json` dosyasını okuyordu. Dosya yok → `jq` boş → `summary_value` varsayılanı **0** → yanlış kırmızı. Önceki `netEarnings` kontrolü 0 beklediği için tesadüfen geçti.
- **Çözüm:** Çağrı `summary-refund` olarak düzeltildi (dosya adı hizalandı); `assert_amount_delta` hata mesajına yanıt gövdesi eklendi (gelecekte tek bakışta teşhis). Smoke **PASS**.
- **Ders:** Betik doğrulamaları "dosya var mı" varsayımına dayanmamalı; eksik dosya **FAIL** olmalı (burada varsayılan 0 sessizce yuttu). Lead canlı koşusu, ajanın çalıştırmadığı smoke'ların ilk gerçek testidir.

---

## 4. Açık borçlar ve riskler

| # | Konu | Etki | Plan |
|---|---|---|---|
| 1 | `image_url` web-göreli (`/items/...`) | CDN/MinIO'ya taşınınca kırılır | P4 MinIO |
| 2 | Backend hata metinleri yerelleşmiyor (yalnız `code`) | İstemci eşlemesi zorunlu | Kabul edilen tasarım |
| 3 | Frontend test çerçevesi yok | UI regresyonu görünmez | Paket onayı gerekir |
| 4 | Availability: item varlığı kontrol edilmiyor (D-P2-5) | Var olmayan item'a hold açılabilir | Catalog gRPC `GetItem` |
| 5 | Ekipman saat diliminin kaynağı yok (D-P2-3) | Takvim yalnız parametreyle çalışır | Catalog'a `time_zone` |
| 6 | Hold TTL Redis'e taşınmadı (D-P2-1) | Süre dolması istek anında fark edilir | P2c |
| 7 | Nginx pazar alt alanları servislere bağlı değil | `us/de/tr/ru.kirala.test` yönlenmiyor | P4 Gateway |
| 8 | `docs/testing.md` ↔ FluentAssertions uyuşmazlığı (INC-14) | **Kapandı (P9)**: doküman xUnit `Assert` diyor | — |
| 9 | `sync-desktop.sh` `SSH_OPTS` yoksa sessizce 255 (INC-02) | **Kapandı (P9)**: mod uyarısı + 255 ipucu, exit kodu korunur | — |
| 14 | İmaj derlemesi host ağı gerektiriyor (INC-27/28) | CI'da imaj build yok; yerelde elle build | Dockerfile'ı CI'a taşırken çöz |
| 13 | Liste sayfası iskeleti yok (`items/` altına `loading.tsx` konamaz, INC-12) | İlk yükleme boş | Route group gerekirse |
| 10 | TLS yok (HTTP-only) | P8'de mkcert/gerçek sertifika | P8 |
| 11 | `GetCalendar` `Unimplemented` (INC-24) | Takvim ucu kullanılamaz; P2 kapsamı eksik | Catalog `time_zone` + bağlama (P2c) |
| 12 | ✅ Contracts projesi sunucu paketi referans ediyor (INC-25) | — | `97d236f`: `Grpc.Core.Api` + `Google.Protobuf`/`Grpc.Tools` |
| 15 | Booking kimliği `X-Customer-Id` başlığından (D-P3-2) | Başlık sahtelenebilir; yetki kontrolü yok | **P6-A kapandı** (JWT `sub`, sahiplik); BFF P6-B |
| 16 | Satıcı = pazar başına tek demo GUID (D-P3-8) | **P20-A + P20-B ile büyük ölçüde kapandı**: satıcı ürün yönetimi + `vendor` rolü + **%15 pazar bazlı komisyon ve satıcı defteri**. Kalan: gerçek çoklu satıcı pazaryeri kuralları (başvuru/onay), hakediş özeti + payout (P20-C) | P20-C |
| 21 | `bookings.status` için DB CHECK constraint yok | Bilinmeyen durum değeri sessizce yazılabilir (INC-31) | Migration ile izinli değerler |
| 20 | Nginx `/api/bookings` yönlendirmiyor; smoke host portu 5082 | Edge'den booking yok | P4 Gateway |
| 19 | Tam çözüm koşusunda `AC_4_50_paralel_istek_tek_kazanan` bir kez kırmızı düştü (P3-D notu) | Uzak Postgres + paralel proje yükünde nadir flake; CI'da yanlış alarm | Test izolasyonu (ayrı DB/bağlantı havuzu) veya retry politikası |
| 18 | AC numaralandırma spec'ler arası çakışıyor (0002 rev4 AC-13/14 ↔ 0003 AC-13…18) | Test adları sınıf adıyla ayrışıyor ama ID tek anlamlı değil | AC-<spec>-<no> şeması veya 0003'ü yeniden numaralandırma |
| 17 | `PendingPayment` artığı: çökme sonrası kilit toplanmıyor (D-P3-5) | Sahipsiz hold TTL ile düşer ama booking satırı kalır | P3b reaper |
| 22 | ✅ Mesajlaşma yayıncısı kopyaları (D-P5-7) | — | `4bbac54`: `src/Shared/Kirala.Messaging` (P4-A) |
| 23 | Authorize/capture/refund sağlayıcı çağrısı boyunca DB transaction açık (P5-A raporu #3) | Simüle sağlayıcıda sorun yok; gerçek PSP'de uzun kilit + bağlantı tutma | P6 gerçek PSP: outbox deseniyle iki aşamalı yazım |
| 24 | ✅ Availability iç çağrı bütçesi 2 sn → flake (INC-36) | — | `c0216bf`: 5 sn (Payment bütçesiyle hizalı) |
| 25 | Kısmi iade yok; iade yalnız tam (rev 2) | **Kapandı (P17)**: `refunded_amount` + `PartiallyRefunded`; tutar opsiyonel (boş = kalan), 409 `refund.exceeds_amount`, yarış koruması, olay v1'e kümülatif alanlar | Kalan: gerçek PSP'de kısmi iade desteğinin doğrulanması |
| 26 | İptalde **önce** booking `Cancelled` yazılıyor, iade sonra çağrılıyor | **Kapandı (P18)**: iade niyeti iptal transaction'ında `refund_requests`'e yazılıyor; senkron iade başarısız/çökük kalırsa `RefundReaper` aynı idempotency anahtarıyla tamamlıyor (canlı: payment kapalı → 502 + pending → reaper done) | Kalan: `failed` iadeler için ops ucu/otomatik eskalasyon |
| 27 | Test host'larının uygulama logları toplanmıyor | Arıza teşhisi zor (INC-36'da gRPC durum kodu görülemedi) | Test factory'ye `ILoggerProvider` → dosya/xunit output |
| 28 | `.git` geçmişinde ~66 MB build önbelleği blob'u (INC-38) | Klon boyutu; geçmiş kirli | Tarih yeniden yazımı (gerekirse `git filter-repo`), ekip kararı |
| 29 | Mongo `$text` arama kalitesi düşük (Türkçe ek, yazım hatası, önek yok) | "kamer" → "kamera" bulunmaz; kullanıcı deneyimi zayıf | P7 UI ile Meilisearch değerlendirmesi (D-P4-4) |
| 30 | `outbox.pending_age_seconds` gauge'ı senkron `GetResult()` ile DB sorguluyor | Metrik toplama thread'inde kısa blok; çok yavaş DB'de scrape gecikir | P8 OTel: gauge'ı cache'lenmiş değerden besle |
| 31 | Backfill `updatedAt = DateTimeOffset.MinValue` (Catalog REST zaman damgası döndürmüyor) | Backfill edilen ürünler "en eski" görünür; sıralama/`updatedAt` filtresi anlamsız | Catalog `ItemDto`'ya `createdAt/updatedAt` eklenmesi (sözleşme revizyonu) |
| 32 | Search tüketicisi tek instance; DLQ replay elle | Ölçekte tek tüketici darboğaz; replay otomatik değil | P8: çoklu instance + operasyonel replay ucu (yetkili) |
| 33 | `ClockSkew = TimeSpan.Zero` (P6-A, 1 sn geçmiş token sınırı için) | Keycloak/Booking saat kayması >0 ise geçerli token 401 olabilir | NTP/ortam kontrolü; gerekirse 30 sn skew + AC revizyonu |
| 34 | İki issuer (iç `keycloak:8081` + dış `10.200.0.2:8081`) | Yapılandırma iki yerde; üretimde tek alan adı olmalı | P8: gerçek alan adı + TLS; `Auth:Issuers` tek elemana iner |
| 35 | Servisler arası kimlik | **Kapandı (P6-C1 + P6-C2)**: Payment ve Availability kimlik ister; Catalog/Search okuma bilinçli anonim | Kalan iş yok; yeni iç API'ler aynı deseni kullanmalı |
| 36 | UI ekran görüntüsü alınamadı (ortamda tarayıcı yok) | **Kapandı (P14, 2026-11-06)**: `docs/screenshots.md` — oturumlu liste (Confirmed + Cancelled), boş liste, Türkçe, oturumsuz; canlı sayfa headless Firefox ile alındı | — |
| 37 | Servis secret'ı senkronu | **Kapandı (P9)**: `keycloak-smoke` env → compose `.env`; farkta uyarı | Kalan: secret manager/otomatik rotasyon (üretim) |
| 38 | Servis token'ı iptal/revocation yok; token ömrü boyunca geçerli | **Kapandı (P11)**: access 300 sn explicit, refresh tek kullanımlık rotasyon, BFF tek uçuş, logout refresh'i anında iptal | Kalan: logout sonrası ≤300 sn access penceresi (borç #45) |
| 39 | gRPC h2c + `UnsafeUseInsecureChannelCallCredentials` (P6-C2) | **Kapandı (P8-A)**: Booking→Availability TLS, bayrak üretimden kalktı | Kalan: Payment HTTP TLS (P8-B) |
| 40 | Dev sertifika rotasyonu elle (`gen-dev-certs.sh --force` + restart) | **Kapandı (P10)**: `--status` + eşikli `--renew-before` (CA korunur), restart hatırlatması; canlı yenileme doğrulandı | Kalan: cert-manager/ACME otomasyonu (P8-C sonrası) |
| 41 | Booking → Payment HTTP cleartext | **Kapandı (P8-B)**: HTTPS + özel CA, cleartext ret | Kalan: Payment→Keycloak (edge) P8-C |
| 42 | Tarayıcı edge'i HTTP (nginx 8080) | **Kapandı (P12-A/B)**: Keycloak 8443 + JWKS CA; nginx 443 edge, http→https 301, `AUTH_URL` https, redirect URI'lar, `Secure` çerez | Kalan: gerçek alan adı/LE, HSTS (dev dışı) |
| 43 | mTLS yok (yalnız sunucu sertifikası) | **Kapandı (P13)**: Booking→Availability/Payment istemci sertifikası (clientAuth EKU) zorunlu; JWT korunur | Kalan: Keycloak mTLS (#51) |
| 44 | `gen-dev-certs.sh --help` başka dizinden **göreli yolla** çağrılınca çıkış 2 (P8-A'dan beri) | Yalnız yardım metni; `./scripts/...` çağrısı etkilenmez | Script `cd` sonrası `$0` göreli kalıyor; absolute yol saklanmalı (küçük düzeltme) |
| 45 | Access token anında iptal edilemiyor (jti denylist yok) | P16 bunu **BFF tarafında** kapattı (oturum silinir → BFF 401); token'ın kendisi ≤300 sn daha geçerli | Kalan: servis düzeyinde jti denylist (Redis) gerekirse ayrı paket |
| 46 | BFF tek uçuşu process-içi (in-memory Map) | **Kapandı (P16)**: tek uçuş Redis kilidi (`SET bff:refresh-lock:{sid} NX PX 5000`) ile; çok örnekli web'de de tek grant | — |
| 47 | `DevCaTrust` (Kirala.Auth) ile `CustomCaTrust` (Booking) politika kopyası | İki yerde bakım; biri değişirse tutarsızlık | Ortak yardımcıya çıkar (P12-B sonrası) |
| 48 | Keycloak 26.0 health: `KC_LEGACY_OBSERVABILITY_INTERFACE=true` + health 8081 | Legacy bayrak ileride kalkabilir; health kırılgan | Keycloak 26.6+ ile `KC_HTTP_MANAGEMENT_SCHEME=http`, bayrağı kaldır |
| 49 | Booking servis-token endpoint'i hâlâ `http://keycloak:8081` | İç ağda token cleartext | P12-B/sonrası: https + `Auth__ServiceClients__*__CaPath` |
| 50 | `auth-smoke` doğrudan rezervasyonu iptal etmiyor | Tekrar koşularda aynı gün/saat denk gelirse `409 availability.conflict` (P12-B'de yaşandı) | Script sonunda doğrudan booking'i iptal et veya deterministik benzersiz aralık |
| 51 | Keycloak için mTLS yok (yalnız HTTPS + JWKS CA) | Keycloak istemci kimliği hâlâ secret/JWT düzeyinde | Ayrı iş: Keycloak client-cert auth flow veya gateway mTLS |
| 52 | Booking→Availability istemci sertifikası yalnız env'den okunuyor (`Mtls__ClientCertPath`) | `appsettings`/JSON ile verilen sertifika bu çağrı yerinde okunmaz | Booking `Program.cs` kapsama alınınca IConfiguration'a geçir |
| 53 | Keycloak dev-file deposu kalıcı değil: container **yeniden oluşturulunca** H2 sıfırlanıyordu | **Kapandı (P15)**: `KC_DB=postgres` (keycloak DB/rolü) + realm JSON'da sabit kullanıcı ID'leri ve dev parolası; recreate/down-up/DB reset sonrası giriş ve rezervasyon sahipliği korunuyor | Kalan: üretim realm yönetimi ve istemci secret'larının otomatik rotasyonu (borç #37) |
| 56 | Silinen ürün için arama indeksinde **tombstone** yok | Çok gecikmiş eski bir `item.upserted`, `item.deleted`'ten sonra işlenirse doküman geri eklenebilir (outbox sırası pratikte engeller) | Gerekirse `deleted_at` alanlı tombstone dokümanı veya tüketici tarafında Catalog kontrolü |
| 57 | Frontend'de **lint kapısı yok** (`package.json`'da `lint` script'i/eslint config'i tanımlı değil) | P20-A'da `npm run lint` koşulamadı; yalnız `tsc`/`next build` var | ESLint + `next lint` paketi (ayrı onay) |
| 58 | Search kuyruk adı `search.item-upserted` artık `item.*` (upsert + deleted) taşıyor | Ad yanıltıcı; operasyon/log okurken karışabilir | Yeniden adlandırma (queue taşıma) veya dokümanda açık not — davranış doğru |
| 59 | Settlement DLQ'su için otomatik replay yok | `settlement.event_rejected` olayları elle incelenir/replay edilir (rabbitmqctl veya DLQ replay ucu yok) | Operasyonel replay ucu (P4-B'deki Search replay deseni) |
| 60 | Defterde manuel düzeltme/ters kayıt ucu yok | Yanlış olay ancak SQL ile düzeltilebilir; muhasebede düzeltme izlenebilir olmalı | Admin "düzeltme satırı" ucu + audit (P20-C sonrası) |
| 55 | BFF üç JWT'yi çerezde taşıyor; callback yanıt başlığı ~4 KB ve nginx tamponuna yakın | **Kapandı (P16)**: yalnız opak `kirala.sid` çerezi, token'lar Redis'te; callback başlığı 4038 B → **750 B**; logout oturumu anında siler | Kalan: Redis'in üretim sertleştirmesi (TLS + parola/ACL) |
| 54 | P14 paketindeki düz `docker build -t kirala-booking .` bu repoda çalışmıyor (Dockerfile servis dizininde) | **Kapandı (2026-11-06)**: `docs/agent-brief.md` §3.1 "İmaj derleme" — doğru `-f src/.../Dockerfile` biçimi, `--network=host` ve `frontend` bağlamı yazılı; paketler artık bu bölüme işaret eder | — |

---

## 5. Sıradaki işler

1. **P3a + P3b kapandı:** Booking (saga, idempotency, outbox, iptal), outbox yayıncısı (RabbitMQ), reaper. 193/193.
2. **P5-A kapandı (2026-11-05):** Payment servisi 33 test, 226/226, rev 2 (yalnız tam iade, idempotent void) + lead düzeltmesi (void'da capture 409). Canlı smoke PASS; outbox olayları broker tarafından onaylandı.
3. **P5-B sırada:** Booking → Payment (capture, iptalde iade, deterministik idempotency anahtarları), AC-13…16.
4. **P4 kapandı (2026-11-05):** Catalog olayı → paylaşılan yayıncı → Search tüketicisi/inbox/DLQ → arama API'si; **257/257**. Canlı: 36 olay broker'da, backfill 36 ürün, aynı olay 2 kez → tek kayıt, DLQ+replay, `search-smoke` PASS ve canlı olay→arama zinciri.
5. **P5 kapandı (2026-11-05):** Booking gerçek Payment'a bağlı (`Payments__Mode=real`), capture + iptalde tam iade; 234/234, iki canlı smoke PASS, tag `p5a`/`p5b`.
6. **P6-A kapandı (2026-11-06):** Booking JWT (`sub`, roller, sahiplik), `X-Customer-Id` kaldırıldı; **267/267**, token'lı `booking-smoke` PASS, tag `p6a`. Canlı: `KC_HOSTNAME` tek `iss`, DB `customer_id` = `sub`.
7. **P6-A2 kapandı (2026-11-06 06:35):** `KC_HOSTNAME` kaldırıldı, `Auth:Issuers` (iç+dış), `AC_2_ikinci_issuer_kabul`; tam süit **268/268**, merge `8cae8b8`, tag `p6a2`. Canlı: booking imajı main'den yeniden derlendi, `keycloak-smoke` PASS, `booking-smoke` PASS (401/201/replay/409/404/404/200/200). `iss` iki adresten de kabul.
8. **P6-B kapandı (2026-11-06 06:48):** BFF (Auth Code + PKCE S256, httpOnly çerezler, refresh-once, Origin CSRF), minimal rezervasyon UI'ı ve `auth-smoke.sh`; merge `dbcf745` + issuer düzeltmesi `553c3ae`, tag `p6b`. Kanıt: laptop dev `auth-smoke` PASS, compose `10.200.0.2:8080` üzerinden `auth-smoke` PASS (gerçek Keycloak login formu), 3 mutasyon (çerez/Origin/state) beklenen adımda kırmızı. INC-46 (iss authorize host'u) ve INC-47 (refresh iss + backchannel dynamic) kapandı.
9. **P6-C1 kapandı (2026-11-06 08:00):** Booking → Payment artık client-credentials (`booking-payment`, `aud=payment-api`, rol `service`); ortak `Kirala.Auth` kütüphanesi; token cache (exp-60 sn, tek uçuş). **285/285**, merge `3e66520`, tag `p6c1`. Canlı: `keycloak-smoke` + `payment-smoke` (tokensız 401 dahil) + `booking-smoke` PASS; kullanıcı token'ı Payment'ta 403. INC-48 (client secret ucu) kapandı.
10. **P6-C2 kapandı (2026-11-06 09:15):** Availability gRPC yüzeyi `aud=availability-api` + rol `service` ister; Booking kanalı `CallCredentials` ile `authorization: Bearer` gönderir; Keycloak `booking-availability` istemcisi. **297/297**, merge `62763b0`, tag `p6c2`. Canlı: `keycloak-smoke` (iki servis istemcisi), `booking-smoke` PASS; tokensız gRPC **401** + `www-authenticate`, kullanıcı token'ı **403**. Sapma: h2c için `UnsafeUseInsecureChannelCallCredentials` (borç #39).
11. **P7 kapandı (2026-11-06 09:40):** `/search` sayfası (RSC), `lib/search.ts` (ayrık sonuç tipi), gerçek ana sayfa formu, `q`-koruyan sayfalama, 4 dil metinleri, compose `SEARCH_API_URL`. **297 .NET testi korundu**; `tsc` 0 + `next build` başarılı; bağımlılık yok. Canlı: 8/8 AC — arama (DE 1 sonuç), boş sorgu (9), sonuçsuz, sayfa 2 (3 ürün), 101 karakter `too-long` (fetch yok), API kapalıyken 200 + hata paneli + retry, 4 dil, regresyon 200/302. Merge `632ddf0`, tag `p7`. INC-49 (desktop kesintisi) bu turda yaşandı, ağ dönünce doğrulama yapıldı.
12. **P8-A kapandı (2026-11-06 10:30):** Booking → Availability gRPC **TLS**; dev CA (`scripts/gen-dev-certs.sh`, SAN `availability`), Availability 8081 HTTPS/HTTP2, özel CA doğrulaması `SocketsHttpHandler.SslOptions` + `X509Chain CustomRootTrust`. Üretimde `UnsafeUseInsecureChannelCallCredentials` **yok** (yalnız `CreateInsecureForTests`). **297/297**, merge `e277b63`, tag `p8a`. Canlı: booking-smoke TLS ile PASS; yanlış CA → **503 availability.unavailable**; cleartext gRPC isteği **yanıtsız kapanıyor**; TLS'te kimliksiz **401**; keycloak/payment/auth smoke PASS. Bulgu: `GrpcChannel` `SslCredentials(ca)` desteklemiyor (D-P8-3 rev 2).
13. **P8-B kapandı (2026-11-06 11:10):** Booking → Payment **HTTPS**; aynı dev CA, `payment` sertifikası (SAN `payment/localhost/10.200.0.2`); Booking'de ortak `CustomCaTrust`; `payment-smoke` HTTPS + zorunlu `CA_FILE` (`-k` yok). **297/297**, merge `0296916`, tag `p8b`. Canlı: payment-smoke PASS, yanlış CA → **503 payment.unavailable** + `payment.tls.handshake_failed`, cleartext `http://:5083` → **HTTP 000/exit 52**; keycloak/auth/booking smoke PASS.
14. **P9 kapandı (2026-11-06 11:40):** küçük borçlar — `docs/testing.md` gerçeğe çekildi (#8), `sync-desktop.sh` `SSH_OPTS` uyarısı + 255 ipucu (#9), `keycloak-smoke` secret kaynağı env → `deploy/compose/.env` + uyuşmazlık uyarısı (#37). **297/297** (iki RabbitMQ flake'i tek başına PASS), merge `100ace2`, tag `p9`. Canlı: `(kaynak: compose.env)` ve `(kaynak: env)` ile keycloak-smoke PASS; fark uyarısı değer sızdırmadan çalıştı.
   **Sonra:** P8-C (edge TLS: nginx + Keycloak HTTPS, `KC_HOSTNAME` https, BFF `AUTH_URL` https, redirect URI'lar), P8-D (mTLS); #36, #38, #25/#26.
15. **P10 kapandı (2026-11-06 12:15):** dev sertifika rotasyonu görünür + kademeli. `--status` (CA + iki sunucu seti için CN/notAfter/kalan gün; `yok`/`eksik`/`bozuk`; çıkış 0), `--renew-before DAYS` (varsayılan 30, `<=` eşik, yalnız **sunucu** setleri; CA'ya dokunmaz, CA eşikteyse `UYARI` + `--force`; yenilemede son satır restart komutu), `CERTS_DIR`/`CERT_DAYS` dev seam'leri. **297/297** (bağımsız lead koşusu dahil; INC-50 flake), merge `165f1c2`, tag `p10`. Canlı: gerçek `deploy/certs` `--status` (CA 3650 / sunucular 397), no-op `--renew-before 30` (5 dosya sha256 sabit), `--renew-before 400` → iki set yenilendi + CA sha256 sabit, `--force-recreate availability payment` sonrası `booking-smoke` + `payment-smoke` PASS, iki servisin sunduğu serial dosyayla aynı (Kestrel yeni PFX'i yükledi). Bağımsız geçici dizin: boş/eksik/bozuk status, tam eşik/eşik+1/`0`/geçersiz arg (rc 2), `--force` CA değişimi, `--status` salt-okunur, çıktıda anahtar yok. Sapmalar: `--status` parola ister (PFX doğrulaması), `CERT_DAYS` açıkça verilirse CA'yı da kısaltır (varsayılan değişmedi), yenileme eksik/bozuk seti de onarır, `--force`+`--status`/`--renew-before` rc 2, CA uyarısı `<=` sınırında. Yeni borç #44 (göreli yol `--help`), INC-50 (altyapı flake'i).
   **Sonra:** #38 (token revocation), #42 (edge TLS), #43 (mTLS), #36, #25/#26.
16. **P11 kapandı (2026-11-06 12:45):** token ömrü/iptali dürüst sınırlarıyla. Realm'de explicit `access=300 sn`, `code=60 sn`, `revokeRefreshToken=true`, `maxReuse=0`, `idle=1800`, `max=36000`; `keycloak-smoke` PUT uygular. Refresh **tek kullanımlık**; eski rt replay → `invalid_grant` + oturum iptali. BFF `proxy.ts` **tek uçuş** (SHA-256 anahtarlı Map) — paralel 401'lerde tek grant. Logout `end_session`; o oturumun rt'si anında ölür. **297/297**, merge `cb9f2e2`, tag `p11`. Canlı: realm GET 6 alan; direct-grant `exp-iat=300`, rotasyon + replay + reuse iptali; Keycloak logout 204 sonrası rt `invalid_grant`; BFF logout sonrası güncel rt `invalid_grant`; iki paralel proxy isteği 201/201 + tek yeni rt; **mutasyon:** tek uçuş kaldırılınca AC-5 **401** kırmızı, geri alınınca yeşil; auth-smoke (3×), keycloak-smoke, booking-smoke, payment-smoke PASS; tsc 0 + next build OK. Sapmalar: AC-1 kontrolü `auth-smoke` içinde (keycloak-smoke'a dokunulmadı), AC-4 ile AC-15 aynı oturumda iki logout, worktree'de `node_modules` hardlink (commit dışı). Kalan: logout sonrası ≤300 sn access penceresi (#45), process-içi tek uçuş (#46).
17. **P12-A kapandı (2026-11-06 13:35):** Keycloak **HTTPS 8443** (dev CA ile imzalı PEM; SAN `keycloak/localhost/10.200.0.2`), 8081 yalnız konteyner içi (host'a kapalı); `iss=https://10.200.0.2:8443/realms/kirala`. Booking/Payment/Availability JWKS/discovery https + **yalnız dev CA** (`Auth__CaPath`, `DevCaTrust`); BFF iç token/JWKS https + `NODE_EXTRA_CA_CERTS`; smoke'lar `CA_FILE` ile (`-k` yok). `gen-dev-certs.sh` üçüncü set (keycloak, PFX yok), `--status` dört satır. **297/297**, merge `e1943f2`, tag `p12a`. Canlı: 8443 discovery 200 + CA doğrulaması, 8081 kapalı; token iss https, `exp-iat=300`; dört smoke PASS; yanlış CA → TLS hatası (rc 60); no-op yenileme 10 dosya sabit. Sapmalar: Keycloak 26.0 health legacy bayrağı (#48), servis-token iç HTTP (#49), `DevCaTrust`/`CustomCaTrust` kopyası (#47). 
18. **P12-B kapandı (2026-11-06 14:05):** tarayıcı edge'i **https**. nginx `:443` (web.crt/key, TLS1.2/1.3) → web:3000; `:8080` yalnız `/healthz` 200 + diğer yollar **301** https. `AUTH_URL=https://10.200.0.2`; BFF `Secure` çerez (şemadan), `Origin`/post-logout https. Realm `kirala-web`: https redirect URI'ları + `post.logout.redirect.uris`. `gen-dev-certs.sh` dördüncü set `web` (SAN web/localhost/10.200.0.2; `--status` beş satır). **297/297**, merge `1b1eb98`, tag `p12b`. Canlı: https `/` 307→`/en` 200 (CA, verify=0), http 8080 → 301, `/healthz` 200; auth-smoke PASS (üç çerez `Secure; HttpOnly; SameSite=Lax`, CSRF 403); logout zinciri 302 `https://10.200.0.2/`; keycloak-smoke client senkronu (INC-52) stale→restore; booking/payment smoke PASS. Sapmalar: `auth-smoke` doğrudan rezervasyonu iptal etmiyor (tekrar koşuda 409 riski — borç #50); TLS1.1 negatifi yerel openssl kısıtıyla koşulamadı. #42 kapandı; kalan: gerçek alan adı/LE, HSTS.
19. **P13 kapandı (2026-11-06 14:45):** iç hatlarda **mTLS**. `gen-dev-certs.sh` istemci seti `booking-client` (EKU clientAuth, CN booking, SAN yok, PFX); `--status` altı satır. Availability (gRPC 8081) ve Payment (HTTPS 8080) `Mtls:Enabled=true` iken `RequireCertificate` + dev CA zinciri + clientAuth EKU; CA yok/yanlışsa fail-closed, startup çökmez. Booking iki hatta aynı PFX'i `SslOptions.ClientCertificates` ile sunar; yüklenemezse mevcut `unavailable`, insecure yok. **297/297**, merge `2aa6f54`, tag `p13`. Canlı: 5083 sertifikasız **000/exit 56**, doğru client cert ile **200**; `serverAuth` EKU'lu ve başka CA'lı sertifika **red**; `booking-smoke` + `payment-smoke` (client cert) PASS; JWT 401 adımları korundu. Sapmalar: Availability istemci sertifikası env-only (borç #52), Keycloak mTLS kapsam dışı (borç #51), paralel süit flake'i (INC-53). #43 kapandı.
   **Sonra:** #36 (tarayıcı ekran görüntüleri), #25/#26 (kısmi iade / iade çökme penceresi).
20. **P14 kapandı (2026-11-06 15:47):** "Rezervasyonlarım" sayfası. Booking'e `GET /api/bookings` (`AuthPolicies.Customer`, `limit` yoksa 50, 1…100 dışı/parse hatası **400 `request.invalid`**; `AsNoTracking` + `CreatedAt desc, Id desc`), yanıt `BookingResponse[]` (iç alan sızmaz). Web'de `/[locale]/bookings` sunucu bileşeni: `kirala.at` Bearer ile Booking'i doğrudan çağırır (BFF GET ucu yok), oturumsuzda giriş bağlantısı (`returnTo`), 401'de "oturum süresi doldu", hata paneli; satırda ürün adı (Catalog, pazar+id önbelleği, yer tutucu), dönem, durum rozeti, toplam, ürün linki; `PendingPayment`/`Confirmed` için **iptal düğmesi** (BFF cancel + `router.refresh`). Header'da oturum açıkken "Bookings"; 4 dilde `bookings` namespace. **301/301** (Booking 107), merge `87a6015`, tag `p14`. Canlı: tokensız liste 401, demo token 200, `limit=0/101/abc` 400, `1/100` 200; oturumlu sayfa Kamera / "Nov 12, 2026" / Confirmed / €45.00 + iptal düğmesi, oturumsuz giriş bağlantısı, `tr` başlığı; `booking-smoke` + `auth-smoke` PASS; tsc 0 + `next build` 0. Sapmalar: paketteki düz `docker build` komutu geçersiz (borç #54); **INC-54** — stack yeniden oluşturulunca Keycloak realm'i sıfırlandı (parolalar+secret'lar), `keycloak-smoke` ile onarıldı; kalıcı çözüm borç #53. Kalan: #36 ekran görüntüleri (sayfa hazır), #25/#26.

21. **#36 kapandı + INC-55 düzeltmesi (2026-11-06 20:30):** önceki fazların "ekran görüntüsü alınamadı" borcu kapandı. Yöntem: canlı sayfa HTML'i yerel bir vekil (oturum çerezini ekleyen) üzerinden headless Firefox ile PNG'ye alındı; ürün kodu değişmedi (**301/301** aynı), yalnız `infra/nginx/nginx.conf` tamponları büyütüldü. Görüntüler `docs/screenshots.md` + `docs/images/p14-bookings-{en,tr,empty,anon}.png`: (a) oturumlu liste — **Confirmed** (iptal düğmeli) + **Cancelled** (düğmesiz) satır, `CreatedAt desc` sırası, (b) boş liste panosu, (c) Türkçe "Rezervasyonlarım" + "Onaylandı/İptal edildi" rozetleri, (d) oturumsuz giriş çağrısı. Bu sırada **INC-55** bulundu: nginx varsayılan `proxy_buffer_size` 4k ve BFF callback'i 6 `Set-Cookie` (~4 KB) döndürdüğü için bazı kullanıcılarda giriş **502** oluyordu (ölçüm: 4038 bayt); tampon 16k'ya çıkarıldı, `nginx -t` OK, geçici kullanıcıyla giriş 302 + sayfa 200, `auth-smoke` **PASS**, sayfa kontrolü 2 satır. Kalan risk borç #55 (token'ları çerezde taşıma tasarımı).
22. **P15 kapandı (2026-11-06 21:00):** Keycloak kalıcılığı (#53). Depo **Postgres** (`KC_DB=postgres`, `KC_DB_URL=jdbc:postgresql://postgres:5432/keycloak`, rol/DB `keycloak`/`keycloak_dev` — `init-single.sql`'de hazır; URL/rol env ile ezilebilir), `depends_on: postgres healthy`, healthcheck `start_period` 60s. `realm-kirala.json`'a üç dev kullanıcının **sabit ID**'leri (canlıdan: demo `e7d94632…`, support `b426c399…`, admin `2ae8bdbf…`) + `kirala_dev` parolası eklendi; istemci secret'ları repoda kalmadı (`keycloak-smoke` senkronlar). Yeni `scripts/keycloak-persistence-check.sh` (sabit ID + demo direct grant + `GET /api/bookings`, token/secret yazdırmaz). **301/301** (kod değişmedi). Merge `39b862c`, tag `p15`. Canlı: `--force-recreate` ×2 → `Realm 'kirala' already exists. Import skipped` + ID'ler/7 rezervasyon korundu; `down`+`up` aynı; `keycloak` DB DROP/CREATE → `Realm 'kirala' imported`, `user_entity` 87 tablo/6 kullanıcı, üçü sabit ID'li; `keycloak-smoke`/`auth-smoke`/`booking-smoke` PASS; `/en/bookings` 200 (13 satır), `:8080/healthz` 200 + `/` 301. Sapmalar: **INC-56** (paketin istediği `_comment` alanı Keycloak strict JSON'unda import'u çökertti → kaldırıldı, uyarı runbook/security'de), **INC-57** (realm yeniden import edilince ilk API isteği 401 — JWKS önbelleği; retry/restart), `down -v` **koşulmadı** (demo rezervasyonlarını silerdi; `init-single.sql`'in `keycloak` DB'sini kurduğu okunarak doğrulandı), split topoloji notu (`compose.db-split.yaml`) bakım gerektiriyor.
23. **P16 kapandı (2026-11-06 21:55):** BFF oturumu **Redis**'te (#55). Çerez yalnız opak `kirala.sid` (32 bayt base64url, HttpOnly/Secure/SameSite=Lax, Max-Age 1800); access/refresh/id token'ları `bff:session:{sid}` (TTL = `refresh_expires_in`, kalan yarıya inince kayan). Refresh tek uçuşu `SET bff:refresh-lock:{sid} NX PX 5000` (borç #46 kapandı); logout oturumu anında siler (BFF 401, borç #45 BFF tarafında kapandı); Redis yoksa **503 `auth.unavailable`** (fail-closed). `getSession` layout için güvenli sürüm (`signedIn:false, unavailable:true`), bookings sayfası fırlatan sürümü kullanıyor → Redis kesintisinde tüm site 500 olmuyor. Eski `kirala.at/rt/id` görülürse silinir (tek seferlik yeniden giriş). **301/301**, merge `8cab7af`, tag `p16`. Canlı: `auth-smoke` **PASS** (P16/AC-1…AC-7: tek sid 43 B, callback başlığı **750 B**, uydurma sid 401, eski çerez 401+silme, refresh 201, paralel 201/201 tek grant, logout anında silme); `REDIS_DOWN=1` → 503 + sayfa hata paneli; Redis dönünce smoke **PASS**; `booking-smoke` PASS; sayfa 200 (oturumlu/oturumsuz). Sapmalar: `getSession` iki modlu (paket metninden sapma, 500'ü önlemek için), kayan TTL hedefi 1800 sabit (Keycloak ile bugün aynı), callback'te legacy temizliği ~250 B ekliyor (yine <1024), `auth-smoke` AC-4/AC-5 için Redis erişimi ister (`REDIS_CLI`; Docker 29'da `exec -T` yok) — smoke desktop'ta koşuldu. **INC-58**: Keycloak token ucunda tek seferlik TLS EOF (retry PASS, sunucu logu temiz).
24. **P17 kapandı (2026-11-06 22:20):** kısmi iade (#25). `Payment.RefundedAmount` + `PaymentStatus.PartiallyRefunded` + migration; refund ucunda `amount` opsiyonel (boş = kalan bakiye), `<=0` **400 `amount.invalid`**, kalanı aşan **409 `refund.exceeds_amount`**, yanlış durum 409; koşullu `ExecuteUpdate` (`RefundedAmount=expected`) + en fazla 3 taze deneme ile yarış koruması; sağlayıcı hatasında değişmezlik. `payment.refunded` v1 payload'ı `amount` + `refundedAmount` + `remainingAmount` (Money) taşır; `payment.yaml` + olay şeması güncellendi. **Payment 52/52**, tam süit **309/309**, merge `ac129b7`, tag `p17`. Canlı: `payment-smoke` kısmi→kalan→replay→409 akışı PASS; DB'de 10+35 iade satırı ve `refunded_amount=45.00`; outbox refunded olayları yayınlanmış (0 unpublished); `booking-smoke` tam-iade regresyonu PASS. Sapmalar: olay alanları Money olarak modellendi; exceeds 400→409 (smoke güncellendi); yarışta kaybeden için 3 deneme; `partial_not_allowed` sabiti üretilmiyor.
25. **P18 kapandı (2026-11-06 23:20):** Booking'de dayanıklı iade kuyruğu (#26). Yeni `refund_requests` tablosu (`booking_id` unique, `status pending|done|failed`, `attempts`, `idempotency_key`, `next_attempt_at`, `(status,next_attempt_at)` indeksi) + migration; iade niyeti **iptal transaction'ında** yazılır (`Confirmed` + `payment_reference`; `PendingPayment` iptalinde satır yok). Senkron iade aynı deterministik anahtarla (`PaymentIdempotency.Refund(bookingId)`) korunur; 200/409 `invalid_transition` → `done`, diğer hata → `pending`. `RefundReaper` + servis döngüsü (P3b deseni): `pending` + `next_attempt_at<=now`, koşullu sahiplenme, tutarsız refund, `2^attempts` backoff (cap 3600s), `MaxAttempts` → `failed` + `refund.queue_exhausted` log; `Refunds__Reaper__*` env'leri. **Booking 121/121** (+14), tam süit **323/323**, merge `626f3c8`, tag `p18`. Canlı: payment durdurulup iptal → **502 `payment.refund_failed`** + `pending` (`last_error=unavailable`); payment dönünce ≤60 sn'de reaper tamamladı (satır `done`, Payment `refunded` 45.00, tek satır/tek iade); `booking-smoke` PASS. Sapmalar: idempotency anahtarı deterministik (paket metni 'taze' diyordu — mevcut AC-15 ile uyumlu olan bu); `RefundOutcome.AlreadyRefunded` eklendi (yalnız 409 invalid_transition done sayılır); canlı testte süreç kill'i yerine konteyner durdurma (aynı kod yolu) kullanıldı, gerçek kill varyantı birim testinde; `failed` satırlar için otomatik eskalasyon yok.
   **Sonra:** #45 servis düzeyi jti denylist değerlendirmesi, Redis üretim sertleştirmesi, split topoloji, `failed` iadeler için ops ucu, gerçek PSP kısmi iade doğrulaması.
26. **P20-A kapandı (2026-11-07 21:05):** satıcı ürün yönetimi (#16'nın bir kısmı). Catalog'a `vendor` rolüyle korunan `/api/vendor/items` uçları (create/update/**soft delete**, sahiplik ihlali **404**, `vendorId`=token `sub`, pazar=`X-Market`, para birimi pazarınki → `400 currency.mismatch`, title 3–120, amount 0.01–1.000.000,00/2 hane); `items.deleted_at` migration'ı; silme ayrı `item.deleted` v1 olayı, Search kuyruğu `item.*` binding'i + zarf `type` dağıtıcısı (`ItemDeletedHandler`, inbox idempotent, guard `updatedAt <= deletedAt`, bilinmeyen tip → DLQ). Web: `/[locale]/seller` paneli (oturum yok → giriş, rol yok → yetki paneli, vendor → kendi ürünleri + form), BFF `/api/seller/items[/{id}]` (Origin CSRF, 401 → oturum silme), `Session.roles` access token'dan (yalnız UX), header'da rol koşullu bağlantı, 4 dilde metinler. `keycloak-smoke` eksik realm rollerini kurar, `keycloak-persistence-check` vendor ID'sini de doğrular. **403/403** (+80: Catalog 138, Search 22), **0 warning**, `next build` 0; merge `aeb197d`, tag `p20a`. Canlı: `seller-smoke` PASS (401/403/201/200/204/404/BFF 401), BFF PKCE akışı 201/200/204 + CSRF 403, arama tutarlılığı 3 sn/6 sn, `auth-smoke`/`booking-smoke`/`search-smoke` PASS, 12 konteyner healthy; ekran görüntüleri `docs/screenshots.md` §P20-A (DE paneli EN+TR, yetkisiz, oturumsuz). Sapmalar: AC-11 (satıcı listesi) kapanışta eklendi; soft delete'te tombstone yok (#56); görsel dosya yükleme yok; `vendor` kullanıcı `customer` değil (rezervasyon 403). **INC-59** (Catalog Dockerfile restore katmanı `Kirala.Auth` eksikti — imaj derlemesi düştü) ve **INC-60** (Keycloak admin API sabit `id`'yi yok sayar; vendor rastgele ID aldı → realm DB reset + import) bu turda bulundu.
   **Sonra:** P20-B (Settlement servisi), P20-C (hakediş özeti + payout simülasyonu), P19 (OTel/Jaeger + `/metrics` + alarm eşikleri), #1 (docs tutarlılık kapanışı), #57 (frontend lint kapısı).
28. **P20-C yarım kaldı (2026-11-07 23:15):** makine formatı nedeniyle tur kesildi. Kod **`p20c-payouts` dalında commit'li** (`1b4991e`, worktree `../kirala-p20c`): satıcı `/me/summary`+`/me/ledger`+`POST /me/payouts`, `payout_requests` (kısmi unique açık talep + idempotency_key), admin `/payouts`/`paid`/`rejected`, panelde Hakediş bölümü + BFF, `payout-smoke.sh`, 49 yeni test. Ajan: tam süit **514/514**, frontend build 0 hata; lead: imajlar derlendi (settlement+web), **canlı smoke ve bağımsız süit koşulmadı**, docs kapanışı yapılmadı. Devam ederken: `git checkout p20c-payouts` → bağımsız süit → `compose up -d settlement web` → `payout-smoke.sh` + `settlement-smoke`/`seller-smoke`/`auth-smoke` → EN/TR ekran görüntüsü → `--no-ff` merge + tag `p20c` + kapanış.
27. **P20-B kapandı (2026-11-07 22:10):** yeni **Settlement** servisi (kendi `settlement` DB'si, port 5087). `booking.confirmed` → satış satırı: `commission = Round(gross×0.15,2)`, net = brüt−komisyon, oran `bookings.commission_rate`'e snapshot; `payment.refunded` → ters kayıt (`reversal = min(Round(r×oran,2), kalan komisyon)`), böylece tam iadede komisyon tamamen döner. Defter append-only, işaretli (`SUM(vendor_amount)` = bakiye); idempotency inbox + `source_event_id` unique; para birimi uyuşmazlığı/bilinmeyen booking → yeniden deneme → DLQ + `event_rejected`. Ortak tüketiciye `RoutingKeys` (tek `RoutingKey` geriye uyumlu), tek kuyruk iki binding, zarf `type` dağıtıcısı. Yalnız `admin` sorgu uçları: summary (para birimi başına), ledger (sayfalı, `currency` filtreli), booking detayı (404). `payment.captured` **bilinçli tüketilmez** (çifte sayım yok). **465/465** (+62: Settlement 58, Messaging 8), 0 warning; merge `9f6c625`, tag `p20b`. Canlı: `settlement-smoke` PASS (booking 45.00 → satış 6.75/38.25 → iptal → ters kayıt → netEarnings tabana döndü; 401/403), Rabbit binding'lerinde yalnız iki anahtar, `SUM(gross−commission−vendor)=0.00`, `booking-smoke`/`search-smoke`/`seller-smoke`/`auth-smoke` PASS, 13 konteyner healthy. Sapmalar: tahakkuk `booking.confirmed` üzerinden (D-P26-2), satıcıya açık uç yok (P20-C), `summary` yanıtı `{vendorId, currencies[]}`; **INC-61** (ilk tam süitte 2 flake, izole+tekrar yeşil), **INC-62** (smoke betiğinde dosya adı hatası → yanlış kırmızı; lead düzeltti).

---

## 6. Bu dosyayı güncelleme kuralı

Yeni olay → `### INC-<no> — <tek cümle>` başlığı + şu dört alan: **Belirti / Kök neden / Çözüm / Ders**. Kanıt varsa commit hash'i eklenir.
Faz kapandığında §1 tablosu güncellenir; borç kapanınca §4'ten silinir (geçmişi §3'te kalır).
