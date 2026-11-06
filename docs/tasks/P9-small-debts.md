# Paket P9 — Küçük borçlar (#8 doküman, #9 sync uyarısı, #37 secret senkronu)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0014-small-debts.md` (AC-1…AC-5).
> Plan: `specs/plans/0014-plan.md` (D-P9-1…D-P9-4). **P8-B merge edilmiş olmalı** (main `p8b`).
> Yeni bağımlılık **yok**. İş sözleşmeleri değişmez.

## 1. Rol ve kapsam
- **Görev:** `sync-desktop.sh` uyarı/hata yönlendirmesi, `keycloak-smoke.sh` secret kaynağı (env →
  compose `.env`) + uyuşmazlık uyarısı; `docs/testing.md` düzeltmesi lead'de (ajana yazma yok).
- **Yazma izni:** `scripts/sync-desktop.sh`, `scripts/keycloak-smoke.sh`.
- **Yazma YASAK:** `docs/`, `specs/`, diğer script'ler, `src/`, `tests/`, `deploy/`, frontend.
- **Okuma:** `AGENTS.md`, `docs/conventions.md`, spec/plan 0014, `scripts/sync-desktop.sh`,
  `scripts/keycloak-smoke.sh`, `scripts/payment-smoke.sh` (secret okuma deseni), `deploy/compose/.env.example`.

## 2. Deliverable

### 2.1 `scripts/sync-desktop.sh`
- `SSH_OPTS` boşsa **tek satır uyarı** (stdout veya stderr; net):
  `uyarı: SSH_OPTS boş — ssh config kullanılıyor; bağlantı başarısızsa SSH_OPTS='-F /dev/null' deneyin`.
- Kullanılan modu raporla: `ssh modu: custom (SSH_OPTS)` / `ssh modu: ssh config`.
- rsync 255/ssh hatasında `trap`/`||` ile **yönlendirici** mesaj: uzak makine kapalı olabilir, VPN,
  `SSH_OPTS`. **Exit kodu korunur** (rsync'in kodu; `set -e` davranışı bozulmaz).
- `--dry-run`, `deploy/certs`/`.env` istisnaları, `REMOTE`/`REMOTE_DIR` aynen.

### 2.2 `scripts/keycloak-smoke.sh`
- `COMPOSE_ENV_FILE="${COMPOSE_ENV_FILE:-$ROOT/deploy/compose/.env}"`.
- Yardımcı: `read_env_file_value <KEY>` (yalnız `KEY=value`; yorum/boş satır atla; `export ` öneki;
  tek/çift tırnak soy; değer **yazdırılmaz**).
- `resolve_secret <NAME>`:
  1. shell env doluysa → onu kullan, kaynak `env`;
  2. env boş + `.env` varsa ve değer varsa → onu kullan, kaynak `compose.env`, `ok "secret kaynağı: compose.env (<NAME>)"`;
  3. env **ve** `.env` ikisi de dolu ve **farklı** → `ok "uyarı: <NAME> env ile compose.env'de farklı; env kullanılıyor"` (değer yazılmaz);
  4. ikisi de yok → mevcut davranış + uyarı (mevcut secret korunur).
- `ensure_service_client` çağrıları bu çözücüyle beslenir; rol/istemci/token doğrulamaları **aynı**.
- Secret'lar hiçbir echo/log'a yazılmaz.

### 2.3 `docs/testing.md` (yalnız lead)
Ajan dokunmaz; lead "xUnit + FluentAssertions" → "xUnit + yerleşik Assert" olarak düzeltir.

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | `grep -rn FluentAssertions docs/ src/ tests/ deploy/` → 0; `docs/testing.md` satırı güncel (lead) |
| AC-2a | `./scripts/sync-desktop.sh --dry-run` (SSH_OPTS boş) → uyarı satırı + dry-run çalışır |
| AC-2b | `SSH_OPTS="-F /dev/null" ./scripts/sync-desktop.sh --dry-run` → uyarı **yok** |
| AC-2c | `REMOTE=umit@127.0.0.1 REMOTE_DIR=/ ~/. SSH_OPTS='-F /dev/null' ./scripts/sync-desktop.sh --dry-run` benzeri erişilemez hedef → ≠0 + ipucu satırı |
| AC-3 | `.env`'e test değeri; env boş → "kaynak: compose.env"; env farklı → uyarı; aynı → sessiz; çıktıda değer yok |
| AC-4 | canlı `keycloak-smoke` PASS (env ile ve compose.env ile) |
| AC-5 | `dotnet test Kirala.slnx` → 297/297; `bash -n` temiz |

## 4. Kapılar
```bash
bash -n scripts/sync-desktop.sh scripts/keycloak-smoke.sh
# uyarı testleri (ağ gerekmez; --dry-run)
env -u SSH_OPTS ./scripts/sync-desktop.sh --dry-run 2>&1 | grep -i "SSH_OPTS boş"
SSH_OPTS="-F /dev/null" ./scripts/sync-desktop.sh --dry-run 2>&1 | grep -ci "SSH_OPTS boş"   # 0
# secret kaynağı (keycloak erişimi gerekir; lead canlıda koşar)
```
Beklenen: sözdizimi temiz; uyarı davranışı doğru.

## 5. Durma koşulları (Kural 0)
- Exit kodu davranışını değiştirmek gerekiyorsa **dur, sor** (otomasyon bozulabilir).
- `.env` ayrıştırması için `source`/`eval` gerekiyorsa **dur** (yasak).
- Secret uyuşmazlığında **hata** (exit≠0) isteniyorsa **dur, sor** (varsayılan: uyarı).
- `keycloak-smoke` akışı (rol/istemci doğrulama) değişmek zorunda kalırsa **dur, sor**.

## 6. Rapor
`git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0014/P9]`), AC↔kanıt tablosu,
komut çıktıları (uyarı/dry-run), sapmalar/riskler. Secret değeri yazma.
