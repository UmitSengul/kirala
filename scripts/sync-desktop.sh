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
# shellcheck disable=SC2086
rsync -az --delete $DRY -e "ssh $SSH_OPTS" "${EXCLUDES[@]}" ./ "$REMOTE:$REMOTE_DIR/"

echo "✓ senkron tamam"
echo
echo "Desktop'ta çalıştırma:"
echo "  ssh $SSH_OPTS $REMOTE"
echo "  cd $REMOTE_DIR/deploy/compose"
echo "  cp -n .env.example .env   # yalnız ilk sefer"
echo "  docker compose -f compose.yaml --profile single up -d"
