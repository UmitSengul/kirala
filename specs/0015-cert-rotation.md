# 0015 — Sertifika rotasyonu: durum + otomatik yenileme (P10, borç #40)

> Durum: **KAPANDI** (2026-11-06 12:15; merge `165f1c2`, tag `p10`). Plan: `specs/plans/0015-plan.md` (D-P10-*).
> Borç #40: "dev sertifika rotasyonu elle; süre dolunca sessiz 503 riski".

## Intent
P8-A/P8-B ile iki servis TLS kullanıyor (`availability`, `payment`), ancak sertifikalar 397 gün sonra
**sessizce** süresi dolar: Availability/Payment healthy görünür, çağrılar TLS hatasıyla 503 olur ve
kimse nedenini bilmez. Bugün tek çözüm `gen-dev-certs.sh --force` + elle restart; `--force` CA'yı da
yenilediği için gereksiz yere tüm zincir değişir ve iki PFX parolası/`.env` uyumu risklidir.

P10 rotasyonu **görünür ve kademeli** yapar: kalan günü raporlar, yalnız süresi yaklaşan sunucu
sertifikalarını yeniler (CA korunur), yenileme sonrası restart gerektiğini söyler.

## Requirements (davranış)
1. `gen-dev-certs.sh --status`:
   - CA + her sunucu seti (`availability`, `payment`) için CN, `notAfter`, **kalan gün** yazar;
     eksik dosya → `yok`; çıkış kodu **0** (bilgilendirici).
2. `gen-dev-certs.sh --renew-before <DAYS>` (varsayılan **30**):
   - Yalnız kalan günü `DAYS`'tan az/eşit **sunucu** sertifikalarını yeniler; SAN'lar korunur;
     anahtar+CRT+PFX birlikte yenilenir (atomik set).
   - **CA'ya dokunmaz.** CA'nın kalan günü de `DAYS`'tan azsa **uyarı** verir ve `--force` önerir
     (CA yenileme bilinçli bir işlemdir; kendiliğinden yapılmaz).
   - Yenileme gerekmiyorsa hiçbir dosyaya dokunmaz (idempotent), "yenileme gerekmiyor" der, çıkış 0.
   - Yenileme olduysa son satırda **restart hatırlatması**: `docker compose ... up -d --force-recreate
     availability payment` (Kestrel sertifikayı açılışta yükler).
3. `--force`, mevcut davranışı korur (CA + iki set yeniden üretilir).
4. Test/otomasyon için iki **dev-only** env: `CERTS_DIR` (varsayılan `deploy/certs`) ve
   `CERT_DAYS` (varsayılan 397; yalnız üretim/yenileme gün sayısı). İkisi de yardım metninde "dev/test" olarak işaretlenir.
5. Secret/anahtar içeriği yazdırılmaz; yalnız dosya adları, CN, tarih, gün sayısı.

## Constraints
- Yeni bağımlılık yok (`openssl x509 -checkend/-enddate`, `date`).
- Mevcut `--force`/idempotency/parola zorunluluğu korunur; `.env`/`GRPC_CERT_PASSWORD` sözleşmesi değişmez.
- 297 .NET testi ve smoke'lar etkilenmez (yalnız script).

## Context (ölçülen)
- `scripts/gen-dev-certs.sh:66-72` "hepsi varsa çık" mantığı; süre kontrolü **yok**.
- Sertifikalar 397 gün (`openssl x509 -req -days 397`); CA 3650 gün.
- `--force` CA'yı yeniden üretir (`generate_ca=1`) → iki sunucu seti de yeniden imzalanır.
- Kestrel PFX'i açılışta yükler; yenilenen PFX için `--force-recreate` gerekir (P8-A/B runbook).

## Acceptance Criteria
- **AC-1** `--status` üç set + CA için kalan gün yazar; eksik dosyada `yok`; çıkış kodu 0.
- **AC-2** Süreleri yeterliyken `--renew-before 30` hiçbir dosyayı değiştirmez (sha256 sabit),
  "yenileme gerekmiyor" der, çıkış 0.
- **AC-3** `CERT_DAYS=2` ile üretilmiş setlerde `--renew-before 30` **yeniler**: CRT seri numarası değişir,
  SAN'lar korunur (`DNS:availability` / `DNS:payment, DNS:localhost, IP:10.200.0.2`), PFX parolası env ile açılır,
  CA dosyaları **değişmez** (sha256 sabit).
- **AC-4** CA kalan günü eşiğin altındaysa `--renew-before` **uyarı** verir, CA'yı yenilemez, `--force` önerir.
- **AC-5** Yenileme sonrası çıktıda restart hatırlatması vardır; runbook'ta adım yazılıdır.
- **AC-6** `dotnet test Kirala.slnx` → **297/297**; `bash -n scripts/gen-dev-certs.sh` temiz; çıktıda
  anahtar/parola yok.

### Sınır değerleri (kanıtta ayrıca)
- Kalan gün **tam eşik** (`DAYS`) → yenilenir (`<=`).
- Kalan gün eşik+1 → yenilenmez.
- `--renew-before 0` → yalnız süresi geçmiş sertifikalar yenilenir.
- `--renew-before abc` → kullanım hatası, çıkış 2.
- `CERTS_DIR` boş dizin → normal üretim (CA + iki set).
- `--status` + eksik PFX (key/crt var) → set "eksik" sayılır; sessiz geçilmez.

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.
- rev 2 (2026-11-06): uygulama sapmaları kayda geçti — `--status` PFX doğrulaması için
  `GRPC_CERT_PASSWORD` ister; `CERT_DAYS` **açıkça** verilirse CA da o günle üretilir (varsayılan
  CA 3650 / sunucu 397 değişmedi); `--renew-before` eksik/bozuk seti de onarır; `--force` ile
  `--status`/`--renew-before` birlikte kullanılamaz (çıkış 2); CA uyarısı `<=` sınırında tetiklenir.

- rev 3 (2026-11-06): `--status`/`--renew-before` artık dördüncü bir seti (`keycloak` PEM, PFX yok) de
  kapsar (P12-A / spec 0017); AC-1'deki "üç satır" ifadesi genişledi.

## Definition of Done
- [x] AC-1…AC-6 kanıtlı; 297 test korunur
- [x] `--status`/`--renew-before`/`CERTS_DIR`/`CERT_DAYS` yardım metninde
- [x] Canlı: `--status` çıktısı, no-op yenileme, gerçek yenileme + CA sabitliği + restart sonrası smoke'lar
- [x] `docs/runbook.md` rotasyon bölümü (eşik, restart, CA uyarısı); `docs/projectstatus.md` borç #40 kapanışı

## Verification Evidence
**Ajan kanıtı** (`feature/0015-cert-rotation`, commit `9145a07`): konsolide harness **23 PASS / 0 FAIL**;
`bash -n` temiz; `dotnet test Kirala.slnx` **297/297** (3. koşu; INC-50 flake'i).

**Lead bağımsız kanıtı** (worktree dışından, geçici `CERTS_DIR`):
- AC-1: boş dizin → `CA yok / availability yok / payment yok`, rc 0; dolu dizin → 3 satır CN/notAfter/gün, rc 0;
  eksik PFX → `eksik`; bozuk CRT/PFX → `bozuk`; yanlış PFX parolası → `bozuk`; hepsi rc 0.
- AC-2: 8 dosya sha256 sabit, `yenileme gerekmiyor (eşik: 30 gün)`, rc 0.
- AC-3: `CERT_DAYS=2` setlerde iki CRT serial'i değişti; SAN'lar `DNS:availability, DNS:localhost` ve
  `DNS:payment, DNS:localhost, IP:10.200.0.2`; iki PFX env parolasıyla açıldı; CA key+crt sha256 sabit.
- AC-4: 1 günlük CA + 397 günlük sunucular → `UYARI ... --force`, CA/serial sabit, rc 0.
- AC-5: yenileme çıktısının **son satırı** `docker compose -f deploy/compose/compose.yaml --profile single
  up -d --force-recreate availability payment` (birebir).
- AC-6: `bash -n` temiz; bağımsız tam koşu **297/297**, exit 0; script çıktılarında anahtar/parola izi yok.
- Sınırlar: tam eşik (`2`→yenilendi), eşik+1 (`1`→yenilenmedi), `0` (yalnız süresi geçmiş `availability`;
  `payment` serial sabit), `abc`/`-1`/boş/eksik değer/`--force --status`/bilinmeyen arg → rc 2,
  `--status` salt-okunur (8 dosya sha256 sabit), boş `CERTS_DIR` → varsayılan CA 3650 + sunucu 397.

**Canlı (desktop, gerçek `deploy/certs`)**:
- `--status`: CA kalan 3650, availability/payment 397 (iki ayrı üretim zamanı).
- `--renew-before 30`: no-op; CA + iki CRT + iki PFX sha256 **sabit**.
- `--renew-before 400`: iki sunucu seti yenilendi (serial değişti), CA `ca.crt` sha256 **sabit**,
  `ca.key` mtime değişmedi; son satır restart komutu.
- `docker compose ... up -d --force-recreate availability payment` → iki konteyner healthy;
  `payment` 5083'te ve `availability` ağ içinde **yenilenmiş serial'i** sundu (dosyayla aynı) → Kestrel yeni PFX'i yükledi.
- `booking-smoke` **PASS**, `payment-smoke` (HTTPS + `CA_FILE`) **PASS** → Booking→Payment ve
  Booking→Availability çağrıları yenilenen sertifikalarla çalışıyor.
- `deploy/certs` repoya/senkrona girmedi (yalnız `.gitkeep`); geçici dizinler temizlendi.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 2 (rev 2: sapmalar) |
| Düzeltme turu sayısı | 0 (ajan teslimi doğrudan; lead bulguları yalnız doküman/borç) |
| Bulgu gerçek/gürültü | 2 gerçek (CA uyarısı `<=` sınırı, INC-50 flake'i), 1 yeni borç (#44 help) |
| Regresyon | 0 (297/297) |
| Kaçan hata | 0 (canlı yenileme + restart + iki smoke ile kapatıldı) |
