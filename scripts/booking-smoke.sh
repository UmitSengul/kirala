#!/usr/bin/env bash
# P3-A2 Booking smoke (paket §2.4). Compose "booking" servisi ayaktayken koşulur.
#
#   docker compose -f deploy/compose/compose.yaml --profile single up -d --build
#   docker compose -f deploy/compose/compose.yaml ps          # booking healthy olmalı
#   scripts/booking-smoke.sh
#
# Beklenen: create 201 → aynı anahtar 200 (aynı id) → çakışan aralık 409 →
#           cancel 200 → GET 200 "Cancelled".
#
# NOT: docker sandbox'ta yok; bu betik lead tarafından desktop'ta koşulacak.
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:5082}"

# DE pazarındaki sabit seed ürün (CatalogSeed: "Kamera", 45.00 EUR).
ITEM_ID="${ITEM_ID:-11111111-1111-1111-1111-111111111101}"

new_uuid() {
  if command -v uuidgen >/dev/null 2>&1; then
    uuidgen | tr 'A-Z' 'a-z'
  else
    cat /proc/sys/kernel/random/uuid
  fi
}

# Her koşuda yeni anahtar/kimlik: tekrar koşu replay'e (200) düşüp yanlış kırmızı vermesin.
CUSTOMER_A="${CUSTOMER_A:-$(new_uuid)}"
CUSTOMER_B="${CUSTOMER_B:-$(new_uuid)}"
IDEMPOTENCY_KEY="${IDEMPOTENCY_KEY:-$(new_uuid)}"
CONFLICT_KEY="${CONFLICT_KEY:-$(new_uuid)}"

# Aralık gerçek "şimdi"nin geleceğinde olmalı (Booking period.in_past reddeder).
# Rastgele ileri tarih: aynı gün ikinci koşu, önceki rezervasyonla çakışıp yanlış kırmızı vermesin.
OFFSET_DAYS=$(( (RANDOM % 58) + 3 ))
OFFSET_HOURS=$(( RANDOM % 24 ))
START="$(date -u -d "+${OFFSET_DAYS} days ${OFFSET_HOURS} hours" +%Y-%m-%dT%H:%M:%SZ)"
END="$(date -u -d "+${OFFSET_DAYS} days ${OFFSET_HOURS} hours 2 hours" +%Y-%m-%dT%H:%M:%SZ)"

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$ITEM_ID" "$START" "$END")"

fail() {
  echo "FAIL: $*" >&2
  exit 1
}

assert_status() {
  local expected="$1" actual="$2" step="$3"
  [[ "$actual" == "$expected" ]] || fail "$step: beklenen HTTP $expected, gelen $actual (gövde: $4)"
}

# call <ad> <curl argümanları...> → HTTP durum kodunu yazar, gövdeyi $TMP_DIR/<ad>.json'a bırakır.
call() {
  local name="$1"
  shift
  curl -sS -o "$TMP_DIR/$name.json" -w '%{http_code}' "$@"
}

json_id() {
  grep -o '"id":"[^"]*"' "$1" | head -n 1 | cut -d '"' -f 4
}

json_status() {
  grep -o '"status":"[^"]*"' "$1" | head -n 1 | cut -d '"' -f 4
}

health_status="$(curl -sS -o /dev/null -w '%{http_code}' "$BASE_URL/health")"
assert_status 200 "$health_status" "health" "-"
echo "ok  health                 200"

create_status="$(call create -X POST "$BASE_URL/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "X-Customer-Id: $CUSTOMER_A" \
  -H "Idempotency-Key: $IDEMPOTENCY_KEY" \
  --data "$BODY")"
assert_status 201 "$create_status" "create" "$(cat "$TMP_DIR/create.json")"

BOOKING_ID="$(json_id "$TMP_DIR/create.json")"
[[ -n "$BOOKING_ID" ]] || fail "create: yanıtta id yok"
[[ "$(json_status "$TMP_DIR/create.json")" == "Confirmed" ]] \
  || fail "create: status Confirmed değil: $(cat "$TMP_DIR/create.json")"
echo "ok  create                 201 id=$BOOKING_ID status=Confirmed"

replay_status="$(call replay -X POST "$BASE_URL/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "X-Customer-Id: $CUSTOMER_A" \
  -H "Idempotency-Key: $IDEMPOTENCY_KEY" \
  --data "$BODY")"
assert_status 200 "$replay_status" "replay" "$(cat "$TMP_DIR/replay.json")"
[[ "$(json_id "$TMP_DIR/replay.json")" == "$BOOKING_ID" ]] \
  || fail "replay: id değişti ($(json_id "$TMP_DIR/replay.json") != $BOOKING_ID)"
echo "ok  replay                 200 aynı id"

conflict_status="$(call conflict -X POST "$BASE_URL/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "X-Customer-Id: $CUSTOMER_B" \
  -H "Idempotency-Key: $CONFLICT_KEY" \
  --data "$BODY")"
assert_status 409 "$conflict_status" "conflict" "$(cat "$TMP_DIR/conflict.json")"
grep -q '"code":"availability.conflict"' "$TMP_DIR/conflict.json" \
  || fail "conflict: code availability.conflict değil: $(cat "$TMP_DIR/conflict.json")"
echo "ok  conflict               409 availability.conflict"

cancel_status="$(call cancel -X POST "$BASE_URL/api/bookings/$BOOKING_ID/cancel" \
  -H "X-Customer-Id: $CUSTOMER_A")"
assert_status 200 "$cancel_status" "cancel" "$(cat "$TMP_DIR/cancel.json")"
[[ "$(json_status "$TMP_DIR/cancel.json")" == "Cancelled" ]] \
  || fail "cancel: status Cancelled değil: $(cat "$TMP_DIR/cancel.json")"
echo "ok  cancel                 200 status=Cancelled"

get_status="$(call get "$BASE_URL/api/bookings/$BOOKING_ID" -H "X-Customer-Id: $CUSTOMER_A")"
assert_status 200 "$get_status" "get" "$(cat "$TMP_DIR/get.json")"
[[ "$(json_status "$TMP_DIR/get.json")" == "Cancelled" ]] \
  || fail "get: status Cancelled değil: $(cat "$TMP_DIR/get.json")"
echo "ok  get                    200 status=Cancelled"

echo "SMOKE PASS"
