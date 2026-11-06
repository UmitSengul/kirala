# 0014 — Küçük borçlar: doküman gerçeği, sync uyarısı, secret senkronu (P9)

> Durum: **UYGULANDI** (2026-11-06; merge `100ace2`, tag `p9`). Plan: `specs/plans/0014-plan.md` (D-P9-*).
> Üç küçük, bağımsız borç tek pakette: **#8**, **#9**, **#37**. Kod davranışı yalnız operasyonel
> script'lerde ve dokümanda değişir; iş sözleşmeleri değişmez.

## Intent
Projede "doküman gerçeği yansıtsın" ilkesi var ama üç küçük yer bunu ihlal ediyor:
1. `docs/testing.md` birim testlerde **FluentAssertions** kullanıldığını söylüyor; kodda **hiç yok**
   (tüm testler `Assert.*`). Yeni gelen biri olmayan bağımlılığı arar.
2. `sync-desktop.sh` `SSH_OPTS` verilmezse sessizce `ssh` config'ine düşüyor; bağlantı 255 ile bitince
   hata mesajı yönlendirici değil (INC-02).
3. `keycloak-smoke` servis secret'larını yalnız **shell env**'inden okuyor; compose `.env`'inde farklı
   değer varsa Booking 503 `payment.unavailable` alıyor ve kimse nedenini görmüyor (borç #37).

P9 bunları kapatır: doküman düzeltilir, script uyarır, secret tek kaynaktan okunur + uyuşmazlık uyarısı.

## Requirements (davranış)
1. `docs/testing.md` gerçeği yazar: **xUnit + yerleşik `Assert`**; FluentAssertions **yok**. Başka
   dokümanda da yanlış referans kalmaz.
2. `sync-desktop.sh`:
   - `SSH_OPTS` boşsa **açık uyarı** basar ("ssh config kullanılıyor; bağlantı başarısızsa
     `SSH_OPTS='-F /dev/null'`") ve kullandığı modu raporlar.
   - rsync/ssh 255 ile biterse son satırda **yönlendirici hata** yazar (uzak makine kapalı/VPN olabilir).
   - `--dry-run` davranışı ve `deploy/certs`/`.env` istisnaları korunur.
3. `keycloak-smoke.sh` secret çözümü:
   - `KEYCLOAK_BOOKING_PAYMENT_SECRET` / `KEYCLOAK_BOOKING_AVAILABILITY_SECRET` shell env'inde **yoksa**
     ve `deploy/compose/.env` varsa oradan okunur (`COMPOSE_ENV_FILE` ile yol değiştirilebilir).
   - Env **varsa** env kazanır; compose `.env`'deki değer farklıysa **uyarı** basar (sessiz kalmaz;
     #37'nin asıl arıza modu).
   - Secret değerleri **hiçbir** çıktıya yazılmaz (yalnız ad + "kaynak: env/compose.env" bilgisi).
4. İş sözleşmeleri değişmez: Payment/Booking/Availability davranışı, hata kodları, smoke akışları aynı.

## Constraints
- Yeni bağımlılık yok (bash + grep/sed).
- `scripts/*-smoke.sh` dışında diğer smoke'lar değişmez; `keycloak-smoke` akışı (rol/istemci doğrulama)
  korunur — yalnız secret **kaynağı** ve uyarı eklenir.
- `docs/` düzenlemesi lead'de; ajan yalnız `docs/testing.md` düzeltmesini **önerir** (paket: lead uygular).

## Context (ölçülen)
- `docs/testing.md:5` → "Birim | xUnit + FluentAssertions"; `grep -rn FluentAssertions` **0 eşleşme**
  (obj/bin hariç); testler `Assert.*`.
- `scripts/sync-desktop.sh:12` → `SSH_OPTS="${SSH_OPTS:-}"`; 255 hatasında özel mesaj yok.
- `scripts/keycloak-smoke.sh:280` → `ensure_service_client ... KEYCLOAK_BOOKING_PAYMENT_SECRET` (yalnız env).
- `deploy/compose/.env` desktop'ta var; laptop'ta yok ve sync `.env`'i kopyalamıyor.

## Acceptance Criteria
- **AC-1** `docs/testing.md` "xUnit + yerleşik Assert" der; kod/proje dosyalarında FluentAssertions **0**;
  dokümanlarda yalnızca "yok" diyen **açıklayıcı** göndermeler kalabilir (yanlış iddia yok).
- **AC-2 (a)** `SSH_OPTS` boşken `./scripts/sync-desktop.sh --dry-run` çıktısında uyarı satırı vardır ve
  dry-run çalışır. **(b)** `SSH_OPTS="-F /dev/null"` ile uyarı **yok**. **(c)** Erişilemeyen `REMOTE`
  (`REMOTE=umit@127.0.0.1:1` benzeri) → çıkış kodu ≠0 ve son satırda yönlendirici ipucu.
- **AC-3** `deploy/compose/.env` dolu, env boş → script `booking-payment` secret'ını .env'den okur ve
  "kaynak: compose.env" satırı basar; env verilmiş ve .env'den farklı → **uyarı**; aynı → uyarı yok.
  Her iki durumda secret çıktıda **görünmez**.
- **AC-4** `keycloak-smoke` canlıda **PASS** (secret kaynağı değişse de rol/istemci/token doğrulamaları aynı).
- **AC-5** `dotnet test Kirala.slnx` → **297/297**; `bash -n scripts/sync-desktop.sh scripts/keycloak-smoke.sh`
  temiz.

### Sınır değerleri (kanıtta ayrıca)
- `COMPOSE_ENV_FILE` var olmayan yol → net hata (sessiz geçiş yok) ama env verilmişse env ile devam.
- `.env` içinde değişken yok → "env yok, .env'de de yok" uyarısı; script mevcut secret'ı korur (eski davranış).
- `.env` yorum satırı/boşluk içeren satırlar → ayrıştırma bozulmaz (yalnız `KEY=value`).
- `SSH_OPTS` boş + `REMOTE` erişilebilir → uyarıya rağmen senkron başarılı.

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.

## Definition of Done
- [x] AC-1…AC-5 kanıtlı; 297 test korunur (RabbitMQ bağlantı flake'i tekrar koşuda PASS)
- [x] Secret değerleri hiçbir çıktıda yok (yalnız ad/kaynak satırları)
- [x] `docs/testing.md` düzeltildi; yanlış referans yok (kodda FluentAssertions 0)
- [x] Canlı: `keycloak-smoke` PASS (compose.env ve env kaynaklarıyla) + uyuşmazlık uyarısı kanıtı
- [x] `docs/runbook.md` kısa not: secret kaynağı ve uyarı anlamı

## Verification Evidence
- AC-1: `docs/testing.md:5` → "xUnit + yerleşik `Assert` (FluentAssertions **yok**)"; `grep -rn FluentAssertions --include=*.cs --include=*.csproj .` → **0**.
- AC-2a: `env -u SSH_OPTS ./scripts/sync-desktop.sh --dry-run` → `uyarı: SSH_OPTS boş ...` + `ssh modu: ssh config`.
- AC-2b: `SSH_OPTS="-F /dev/null" ... --dry-run` → `ssh modu: custom (SSH_OPTS)`, uyarı yok.
- AC-2c: erişilemez hedef → `exit=255`, son satır `✗ ssh bağlantısı kurulamadı (rsync çıkış kodu: 255)` + ipucu.
- AC-3: canlıda env doğru + geçici `COMPOSE_ENV_FILE` yanlış → `uyarı: KEYCLOAK_BOOKING_PAYMENT_SECRET env ile compose.env'de farklı; env kullanılıyor`; değer çıktıda yok.
- AC-4: canlı `keycloak-smoke` desktop'ta iki kaynakla **PASS**:
  `(kaynak: compose.env)` ve `(kaynak: env)`; rol/istemci/token doğrulamaları aynı.
- AC-5: `bash -n` temiz; `dotnet test Kirala.slnx` → `Kirala.Messaging.Tests.AC_4_exchange_ve_kuyruk_bildirimi` ve
  `Booking.Tests.AC_9_mesaj_kuyuga_ulasir` RabbitMQ bağlantı zaman aşımıyla kırmızı; ikisi de tek başına
  **PASS** (uzak broker flake'i; kod değişikliği yok, P9 yalnız script).

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 2 (AC-1 grep ifadesi netleşti) |
| Düzeltme turu sayısı | 0 |
| Bulgu gerçek/gürültü | 0 gerçek / 1 flake (RabbitMQ) |
| Regresyon | 0 |
| Kaçan hata | 0 |
