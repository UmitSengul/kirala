# Paket P10 — Sertifika rotasyonu (#40)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0015-cert-rotation.md` (AC-1…AC-6).
> Plan: `specs/plans/0015-plan.md` (D-P10-1…D-P10-6). **P9 merge edilmiş olmalı** (main `p9`).
> Yeni bağımlılık **yok**.

## 1. Rol ve kapsam
- **Görev:** `scripts/gen-dev-certs.sh`'a `--status` ve `--renew-before DAYS` + `CERTS_DIR`/`CERT_DAYS`
  seam'leri; restart hatırlatması. Başka dosya değişmez.
- **Yazma izni:** `scripts/gen-dev-certs.sh`.
- **Yazma YASAK:** `docs/`, `specs/`, diğer script'ler, `src/`, `tests/`, `deploy/`.
- **Okuma:** `AGENTS.md`, spec/plan 0015, mevcut `scripts/gen-dev-certs.sh`, `docs/runbook.md` (P8-A/P8-B TLS bölümleri).

## 2. Deliverable
### 2.1 `scripts/gen-dev-certs.sh`
- `--help` güncelle: `--status`, `--renew-before DAYS` (varsayılan 30), `CERTS_DIR`, `CERT_DAYS` (dev/test),
  `--force`, `GRPC_CERT_PASSWORD` zorunluluğu.
- `CERTS_DIR="${CERTS_DIR:-deploy/certs}"`, `CERT_DAYS="${CERT_DAYS:-397}"` (üretim `-days "$CERT_DAYS"`).
- `--status`: CA + iki set için CN, `notAfter`, kalan gün; eksik/bozuk dosya → `yok`/`bozuk`; çıkış 0.
  Kalan gün `openssl x509 -checkend <saniye>` ile hesaplanır (BSD/macOS uyumlu; `date -d` yok).
- `--renew-before DAYS`:
  - doğrulama: `DAYS` boş/negatif/sayı değil → kullanım hatası, çıkış **2**;
  - her sunucu seti için kalan gün `<= DAYS` ise yenile (SAN korunur, atomik key+crt+pfx);
  - CA'ya dokunma; CA kalan gün `<= DAYS` ise **uyarı** + `--force` önerisi;
  - yenileme yoksa "yenileme gerekmiyor" + çıkış 0;
  - yenileme varsa son satır: `docker compose -f deploy/compose/compose.yaml --profile single up -d --force-recreate availability payment`.
- Mevcut `--force`, hepsi-var-ise-çık mantığı ve parola zorunluluğu korunur.
- Hiçbir çıktıda anahtar/parola/PFX içeriği yok.

### 2.2 Yardımcı fonksiyonlar
`days_left <crt>` (yoksa boş), `cert_status <name>` (CN/notAfter/gün), `set_expiring <days> <name>`.

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | `--status` → 3 set + CA satırı, kalan gün; eksik dosyada `yok`; exit 0 |
| AC-2 | süre yeterli + `--renew-before 30` → sha256 sabit, "yenileme gerekmiyor", exit 0 |
| AC-3 | geçici `CERTS_DIR` + `CERT_DAYS=2` → `--renew-before 30` → CRT serial değişir, SAN korunur, CA sha256 sabit, PFX env parolasıyla açılır |
| AC-4 | geçici CA `CERT_DAYS=1` (CA süresi eşiğin altında) → uyarı + `--force` önerisi, CA değişmez |
| AC-5 | yenileme çıktısında restart hatırlatması (grep) |
| AC-6 | `bash -n`; `dotnet test Kirala.slnx` 297/297; çıktıda secret yok |

## 4. Kapılar
```bash
bash -n scripts/gen-dev-certs.sh
# geçici dizinle (gerçek deploy/certs'e dokunma):
TMP=$(mktemp -d)
CERTS_DIR=$TMP CERT_DAYS=2 GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh
CERTS_DIR=$TMP GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh --status
CERTS_DIR=$TMP GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh --renew-before 30   # yeniler
CERTS_DIR=$TMP GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh --renew-before 30   # no-op
CERTS_DIR=$TMP GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh --renew-before abc; echo "rc=$?"  # 2
rm -rf "$TMP"
```
Beklenen: sözdizimi temiz; yukarıdaki akış beklendiği gibi.

## 5. Durma koşulları (Kural 0)
- Kalan gün hesabı için `date -d` dışında bir şey gerekiyorsa (ör. `openssl` sürüm farkı) **dur, sor**.
- CA yenilemesinin `--renew-before` içinde yapılması gerekiyorsa **dur, sor** (plan: otomatik değil).
- `--force` davranışının değişmesi gerekiyorsa **dur, sor**.
- Geçici `CERTS_DIR` testi gerçek `deploy/certs`'i etkiliyorsa **dur, raporla**.

## 6. Rapor
`git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0015/P10]`), AC↔kanıt tablosu,
komut çıktıları (status/renew/no-op/eşik), sapmalar/riskler. Secret/anahtar yazma.
