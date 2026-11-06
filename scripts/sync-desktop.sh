#!/usr/bin/env bash
# Kod burada (laptop), çalıştırma desktop'ta.
# Kullanım:
#   ./scripts/sync-desktop.sh            # senkron
#   ./scripts/sync-desktop.sh --dry-run  # ne değişeceğini göster
# Ortam değişkenleri:
#   REMOTE=umit@10.200.0.2  REMOTE_DIR=~/kirala  SSH_OPTS="-F /dev/null"
set -euo pipefail

REMOTE="${REMOTE:-umit@10.200.0.2}"
REMOTE_DIR="${REMOTE_DIR:-~/kirala}"
SSH_OPTS="${SSH_OPTS:-}"
DRY=""
if [ "${1:-}" = "--dry-run" ]; then DRY="--dry-run"; fi

cd "$(dirname "$0")/.."

# P9 (#9/INC-02): SSH_OPTS verilmezse sessizce ssh config'e düşme; modu açıkça raporla.
if [ -z "$SSH_OPTS" ]; then
  echo "uyarı: SSH_OPTS boş — ssh config kullanılıyor; bağlantı başarısızsa SSH_OPTS='-F /dev/null' deneyin"
  echo "ssh modu: ssh config"
else
  echo "ssh modu: custom (SSH_OPTS)"
fi

EXCLUDES=(
  --exclude '.git'
  --exclude 'node_modules'
  --exclude '.next'
  --exclude 'bin'
  --exclude 'obj'
  --exclude '.nuget-packages'
  --exclude '.dotnet-home'
  --exclude '.npm-cache'
  --exclude 'volumes'
  --exclude 'deploy/certs'
  --exclude '.env'
  --exclude '*.log'
)

echo "→ $REMOTE:$REMOTE_DIR"
sync_rc=0
# shellcheck disable=SC2086
rsync -az --delete $DRY -e "ssh $SSH_OPTS" "${EXCLUDES[@]}" ./ "$REMOTE:$REMOTE_DIR/" || sync_rc=$?

# P9 (#9/INC-02): 255 dahil her rsync/ssh hatasında yönlendirici son satır; çıkış kodu korunur.
if [ "$sync_rc" -ne 0 ]; then
  if [ "$sync_rc" -eq 255 ]; then
    echo "✗ ssh bağlantısı kurulamadı (rsync çıkış kodu: 255)" >&2
  else
    echo "✗ senkron başarısız (rsync çıkış kodu: $sync_rc)" >&2
  fi
  echo "  ipucu: uzak makine kapalı olabilir; VPN'i ve SSH_OPTS'i kontrol edin (örn. SSH_OPTS='-F /dev/null')" >&2
  exit "$sync_rc"
fi

echo "✓ senkron tamam"
echo
echo "Desktop'ta çalıştırma:"
echo "  ssh $SSH_OPTS $REMOTE"
echo "  cd $REMOTE_DIR/deploy/compose"
echo "  cp -n .env.example .env   # yalnız ilk sefer"
echo "  docker compose -f compose.yaml --profile single up -d"
