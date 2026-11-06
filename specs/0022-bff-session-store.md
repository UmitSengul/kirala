# 0022 — BFF oturum deposu: Redis + opak oturum çerezi (P16)

> Durum: **KAPANDI (2026-11-06 21:55)** — merge `8cab7af`, tag `p16`. Plan: `specs/plans/0022-plan.md` (D-P16-*).
> Borç: #55 (kök), #46 (process-içi tek uçuş), kısmen #45. İlgili olay: INC-55 (callback başlığı ~4 KB).

## Intent
BFF, üç JWT'yi (`kirala.at/id/rt`) doğrudan tarayıcı çerezinde taşıyor. Callback yanıtı bu yüzden ~4 KB
başlık üretiyor ve nginx tamponuna dayanıyordu (INC-55); token'lar tarayıcıda durduğu için logout sonrası
da geçerli kalıyor (#45) ve refresh tek uçuşu yalnız tek process içinde çalışıyor (#46). P16 oturumu
**sunucu tarafına** taşır: çerez yalnız opak bir oturum kimliği taşır, token'lar Redis'te tutulur.

## Requirements (davranış)
1. **Çerez:** login sonrası yalnız `kirala.sid` yazılır; değer 32 baytlık rastgele (base64url, 43 karakter).
   `HttpOnly; SameSite=Lax; Path=/; Secure` (şemadan). `Max-Age` = oturum ömrü (Keycloak
   `refresh_expires_in`, varsayılan 1800 sn). Token'lar hiçbir çereze yazılmaz.
2. **Depo:** Redis (`REDIS_URL`). Anahtar `bff:session:{sid}` → JSON
   `{at, rt, id, atExp, createdAt}` (at/rt/id = JWT'ler, `atExp` = epoch ms). TTL = oturum ömrü; her
   başarılı okuma/yenilemede **kayan** tazelenir (kalan TTL < yarısında `EXPIRE` + çerez `Max-Age` yenilenir).
3. **Login:** callback kod→token değişiminden sonra **yeni** `sid` üretilir (fixation yok), oturum yazılır,
   `kirala.sid` set edilir, geçici OIDC çerezleri silinir.
4. **Proxy:** `kirala.sid` yoksa **401 `auth.unauthenticated`**; varsa oturumdan `at` alınır. Access token
   süresi dolmuş / Booking 401 döndüyse `rt` ile **tek uçuşlu** refresh yapılır:
   kilit `SET bff:refresh-lock:{sid} <n> NX PX 5000`; kazanan grant'i yapar ve oturumu günceller
   (rotasyon: yeni `at`/`rt`; `id_token` yanıtta varsa `id`), kaybedenler 100 ms aralıklarla ≤3 sn
   yeni `at`'i bekler. Yenileme başarısızsa oturum silinir + 401.
5. **Sunucu bileşenleri:** `getSession()` çerezden `sid` okur, oturumdan `id` claim'lerini çözer
   (görünen ad/e-posta); sayfa Bearer'ı oturumdan alır. Çerezdeki JWT'ye **hiç** bakılmaz.
6. **Logout:** oturum anahtarı silinir, `kirala.sid` temizlenir, `end_session` çağrılır (id_token_hint
   varsa). Silinmiş `sid` ile gelen istek 401 (oturum anında geçersiz).
7. **Eski çerezler:** `kirala.at/rt/id` görülürse silinir ve oturum **yok** sayılır (sessiz downgrade yok,
   kullanıcı yeniden giriş yapar).
8. **Fail-closed:** Redis erişilemezse auth gerektiren BFF yolları **503 `auth.unavailable`** döner
   (500/token'sız istek yok); sayfa hata paneli gösterir. Redis sıfırlanırsa tüm BFF oturumları düşer.

## Constraints
- **Yeni bağımlılık:** `redis` (node-redis) npm paketi — onaylandı (D-P16-1). Başka paket yok.
- `.NET` kodu değişmez → **301/301** korunur. Frontend'de test çerçevesi yok (borç #3); kabul kanıtı
  `scripts/auth-smoke.sh` + canlı akış + `tsc`/`next build`.
- Yetki kararı değişmez: Booking'de JWT doğrulaması; BFF yalnız taşıyıcıdır.
- `docs/`, `specs/` ajan tarafından düzenlenmez.
- Cookie `Secure` davranışı `AUTH_URL` şemasından türetilmeye devam eder (P12-B).

## Context (ölçülen)
- `frontend/src/lib/auth/{cookies,proxy,session}.ts`: 3 JWT çerezi, Map tabanlı tek uçuş, `getSession`
  ID token'ı base64url çözer.
- Callback yanıt başlığı **4038 bayt** (INC-55 ölçümü); nginx tamponu 16k'ya çıkarıldı ama sınır tavana bağlı.
- `redis` servisi compose'da var (AOF, `redis_data`), web servisine henüz bağlı değil.
- Keycloak: access 300 sn, refresh rotasyonu tek kullanımlık (`maxReuse=0`) → tek uçuş zorunlu.
- `scripts/auth-smoke.sh` bugün `kirala.at/rt/id` varlığını ve `Secure` bayraklarını doğruluyor (güncellenecek).

## Acceptance Criteria
- **AC-1 (çerez yalnız sid):** callback yanıtı tek auth çerezi `kirala.sid` yazar; değeri **≤ 100 bayt** ve
  JWT biçiminde değil (`*.` üç parçalı değil). Hiçbir `Set-Cookie` değerinde token parçası yok.
- **AC-2 (başlık boyutu):** callback yanıt başlığı **≤ 1024 bayt** (INC-55 sınıfı ortadan kalkar; ölçüm kanıtta).
- **AC-3 (oturum çalışıyor):** `sid` çerezi ile `/api/bookings` 200 (liste dolu), `sid` olmadan 401
  `auth.unauthenticated`; token'lar yanıt gövdesinde/başlıklarında görünmez.
- **AC-4 (tek uçuşlu refresh):** access token süresi dolmuşken (veya Booking 401 verdiğinde) `rt` ile yenilenir,
  oturum güncellenir; **iki paralel** istek → ikisi de başarılı ve **`invalid_grant`/401 üretilmez**
  (rotasyon çakışması yok). Refresh başarısızsa oturum silinir + 401 + çerez temizlenir.
- **AC-5 (logout anında):** logout sonrası aynı `sid` ile `/api/bookings` → 401; Redis'te anahtar yok;
  `end_session` çağrıldı. (Access token'ın kendisi ≤300 sn geçerli kalır — bilinen sınır, #45.)
- **AC-6 (fail-closed):** Redis erişilemezken `/api/bookings` → **503 `auth.unavailable`** (500 yok);
  Redis geri gelince yeni girişle çalışır.
- **AC-7 (eski çerezler):** yalnız `kirala.at/rt/id` taşıyan tarayıcı oturumsuz sayılır; bu çerezler silinir;
  sayfa giriş çağrısı gösterir.
- **AC-8 (regresyon):** `dotnet test Kirala.slnx` **301/301**; `tsc --noEmit` 0; `next build` başarılı;
  `auth-smoke` (güncel sürüm) **PASS**; `booking-smoke` PASS; `/[locale]/bookings` oturumlu 200 + oturumsuz
  giriş bağlantısı; `:8080/healthz` 200, `:8080/` 301.

### Sınır değerleri (kanıtta ayrıca)
- `sid` çerezi yok / boş / uydurma (Redis'te anahtar yok) → 401.
- Süresi dolmuş `at` + geçerli `rt` → 200 (refresh); geçersiz `rt` → 401 + çerez silme.
- İki paralel istekte **tek** refresh grant'i (Keycloak `maxReuse=0` ikinci grant'i öldürürdü → bunu görmemek kanıt).
- Oturum TTL'i dolduktan sonra (Redis `EXPIRE` geçmiş) → 401.

## Kapsam dışı
- Keycloak tarafında değişiklik, token ömrü değişikliği, jti denylist (#45'in tam çözümü).
- Sunucu tarafı oturum listeleme/cihaz yönetimi UI'ı.
- .NET servislerinde değişiklik.

## Verification Evidence (canlı, 2026-11-06 21:20–21:55)
- **AC-1:** callback yanıtı tek `kirala.sid` (43 B base64url, JWT biçimli değil); bayraklar
  `Secure; HttpOnly; SameSite=Lax; Max-Age=1800`; gövde/başlıklarda token yok (auth-smoke taraması).
- **AC-2:** callback yanıt başlığı **750 bayt** (öncesi 4038 B; INC-55 kökü ortadan kalktı).
- **AC-3:** oturumlu `/api/bookings` 201/200; sid yok/uydurma → 401 `auth.unauthenticated` + çerez silme;
  `/en/bookings` oturumlu 200 (liste), oturumsuz 200 + giriş bağlantısı.
- **AC-4:** Redis'te `atExp` geçmişe alınıp (300 sn beklenmeden) istek atıldı → 201 + yeni access yazıldı;
  **iki paralel istek 201/201, `invalid_grant` yok, tek oturum**; geçersiz rt → 401 + oturum ve sid silindi.
- **AC-5:** logout 302 `end_session` (id_token_hint oturumdan) + `bff:session:{sid}` **yok**; aynı sid ile
  `/api/bookings` → 401.
- **AC-6:** `docker stop kirala-redis-1` + `REDIS_DOWN=1` → **503 `auth.unavailable`**; `/en/bookings`
  (sahte sid) 200 + hata paneli + "Try again"; Redis başlatılınca tam `auth-smoke` **PASS**.
- **AC-7:** yalnız `kirala.at/rt/id` taşıyan istek → 401 + üç çerez Max-Age=0; sayfa middleware ile temizliyor.
- **AC-8:** `dotnet test Kirala.slnx` **301/301**; `tsc --noEmit` 0; `next build` 0; `booking-smoke` **PASS**;
  `:8080/healthz` 200, `:8080/` 301; sayfa kontrolü (28 satır) PASS.

### DoD
- [x] Çerez yalnız opak sid; token'lar tarayıcıya inmiyor (AC-1, AC-3)
- [x] Callback başlığı ≤1024 B (AC-2) — INC-55 sınıfı kapandı
- [x] Tek uçuşlu refresh + rotasyon güvenli (AC-4); logout anında etkin (AC-5)
- [x] Fail-closed 503 + sayfa paneli (AC-6); eski çerez temizliği (AC-7)
- [x] Regresyon: 301/301 + smoke'lar + tsc/build (AC-8); doküman/olay kaydı

### Sapmalar / bilinçli sınırlar
- `getSession()` iki modlu: `throwOnUnavailable` yalnız bookings sayfasında; header/layout güvenli mod
  (`unavailable: true`) kullanır. Gerekçe: Redis kesintisinde tüm site 500 olmasın (paket metni tek moddu).
- Kayan TTL hedefi `1800` sabiti; callback TTL'i `refresh_expires_in`. Bugün aynı (Keycloak 1800); farklı
  bir değer gelirse taşıma.
- Callback'te legacy çerez temizliği 3 ek `Set-Cookie` (~250 B) ekliyor; ölçüm 750 B < 1024 modeli koruyor.
- `auth-smoke` AC-4/AC-5 için Redis erişimi ister (`REDIS_CLI` / `redis-cli`). Docker 29'da `docker exec -T`
  yok; smoke desktop'ta `REDIS_CLI="docker -c default exec kirala-redis-1 redis-cli"` ile koşuldu.
- Redis üretim sertleştirmesi (TLS/parola/ACL) kapsam dışı; dev'de iç ağda.
