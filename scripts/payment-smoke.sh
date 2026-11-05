#!/usr/bin/env bash
# P5-A Payment smoke (paket §5). Compose "payment" servisi ayaktayken koşulur.
#
#   docker compose -f deploy/compose/compose.yaml --profile single up -d --build
#   docker compose -f deploy/compose/compose.yaml ps          # payment healthy olmalı
#   scripts/payment-smoke.sh
#
# Beklenen: authorize 201 → aynı anahtar 200 (aynı id) → decline 402 → capture 200 →
#           capture replay 200 → refund 200 → refund replay 200 (aynı refundId) →
#           aşan iade 400 refund.exceeds_amount → GET 200 "Refunded".
#
# NOT: docker sandbox'ta yok; bu betik lead tarafından desktop'ta koşulacak.
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:5083}"

new_uuid() {
  if command -v uuidgen >/dev/null 2>&1; then
    uuidgen | tr 'A-Z' 'a-z'
  else
    cat /proc/sys/kernel/random/uuid
  fi
}

# Her koşuda yeni anahtar/kimlik: tekrar koşu replay'e düşüp yanlış kırmızı vermesin.
BOOKING_ID="${BOOKING_ID:-$(new_uuid)}"
CUSTOMER_ID="${CUSTOMER_ID:-$(new_uuid)}"
AUTHORIZE_KEY="${AUTHORIZE_KEY:-$(new_uuid)}"
DECLINE_KEY="${DECLINE_KEY:-$(new_uuid)}"
CAPTURE_KEY="${CAPTURE_KEY:-$(new_uuid)}"
REFUND_KEY="${REFUND_KEY:-$(new_uuid)}"
OVERPAY_BOOKING_ID="${OVERPAY_BOOKING_ID:-$(new_uuid)}"
OVERPAY_CUSTOMER_ID="${OVERPAY_CUSTOMER_ID:-$(new_uuid)}"
OVERPAY_AUTHORIZE_KEY="${OVERPAY_AUTHORIZE_KEY:-$(new_uuid)}"
OVERPAY_CAPTURE_KEY="${OVERPAY_CAPTURE_KEY:-$(new_uuid)}"
OVERPAY_REFUND_KEY="${OVERPAY_REFUND_KEY:-$(new_uuid)}"

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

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

json_code() {
  grep -o '"code":"[^"]*"' "$1" | head -n 1 | cut -d '"' -f 4
}

authorize_body() {
  printf '{"bookingId":"%s","customerId":"%s","amount":45.00,"currency":"EUR"}' "$1" "$2"
}

health_status="$(curl -sS -o /dev/null -w '%{http_code}' "$BASE_URL/health")"
assert_status 200 "$health_status" "health" "-"
echo "ok  health                 200"

authorize_status="$(call authorize -X POST "$BASE_URL/api/payments/authorize" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $AUTHORIZE_KEY" \
  -H 'X-Payment-Simulation: ok' \
  --data "$(authorize_body "$BOOKING_ID" "$CUSTOMER_ID")")"
assert_status 201 "$authorize_status" "authorize" "$(cat "$TMP_DIR/authorize.json")"

PAYMENT_ID="$(json_id "$TMP_DIR/authorize.json")"
[[ -n "$PAYMENT_ID" ]] || fail "authorize: yanıtta id yok"
[[ "$(json_status "$TMP_DIR/authorize.json")" == "Authorized" ]] \
  || fail "authorize: status Authorized değil: $(cat "$TMP_DIR/authorize.json")"
echo "ok  authorize              201 id=$PAYMENT_ID status=Authorized"

replay_status="$(call replay -X POST "$BASE_URL/api/payments/authorize" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $AUTHORIZE_KEY" \
  --data "$(authorize_body "$BOOKING_ID" "$CUSTOMER_ID")")"
assert_status 200 "$replay_status" "replay" "$(cat "$TMP_DIR/replay.json")"
[[ "$(json_id "$TMP_DIR/replay.json")" == "$PAYMENT_ID" ]] \
  || fail "replay: id değişti ($(json_id "$TMP_DIR/replay.json") != $PAYMENT_ID)"
echo "ok  replay                 200 aynı id"

decline_status="$(call decline -X POST "$BASE_URL/api/payments/authorize" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $DECLINE_KEY" \
  -H 'X-Payment-Simulation: decline' \
  --data "$(authorize_body "$(new_uuid)" "$(new_uuid)")")"
assert_status 402 "$decline_status" "decline" "$(cat "$TMP_DIR/decline.json")"
[[ "$(json_code "$TMP_DIR/decline.json")" == "payment.declined" ]] \
  || fail "decline: code payment.declined değil: $(cat "$TMP_DIR/decline.json")"
echo "ok  decline                402 payment.declined"

capture_status="$(call capture -X POST "$BASE_URL/api/payments/$PAYMENT_ID/capture" \
  -H "Idempotency-Key: $CAPTURE_KEY" \
  -H 'X-Payment-Simulation: ok')"
assert_status 200 "$capture_status" "capture" "$(cat "$TMP_DIR/capture.json")"
[[ "$(json_status "$TMP_DIR/capture.json")" == "Captured" ]] \
  || fail "capture: status Captured değil: $(cat "$TMP_DIR/capture.json")"
echo "ok  capture                200 status=Captured"

capture_replay_status="$(call capture-replay -X POST "$BASE_URL/api/payments/$PAYMENT_ID/capture" \
  -H "Idempotency-Key: $(new_uuid)")"
assert_status 200 "$capture_replay_status" "capture replay" "$(cat "$TMP_DIR/capture-replay.json")"
[[ "$(json_status "$TMP_DIR/capture-replay.json")" == "Captured" ]] \
  || fail "capture replay: status Captured değil: $(cat "$TMP_DIR/capture-replay.json")"
echo "ok  capture replay         200 status=Captured"

refund_status="$(call refund -X POST "$BASE_URL/api/payments/$PAYMENT_ID/refund" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $REFUND_KEY" \
  --data '{"reason":"customer_cancelled"}')"
assert_status 200 "$refund_status" "refund" "$(cat "$TMP_DIR/refund.json")"
REFUND_ID="$(json_id "$TMP_DIR/refund.json")"
[[ -n "$REFUND_ID" ]] || fail "refund: yanıtta id yok"
[[ "$(json_status "$TMP_DIR/refund.json")" == "Refunded" ]] \
  || fail "refund: status Refunded değil: $(cat "$TMP_DIR/refund.json")"
echo "ok  refund                 200 id=$REFUND_ID status=Refunded"

refund_replay_status="$(call refund-replay -X POST "$BASE_URL/api/payments/$PAYMENT_ID/refund" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $REFUND_KEY" \
  --data '{"reason":"customer_cancelled"}')"
assert_status 200 "$refund_replay_status" "refund replay" "$(cat "$TMP_DIR/refund-replay.json")"
[[ "$(json_id "$TMP_DIR/refund-replay.json")" == "$REFUND_ID" ]] \
  || fail "refund replay: refundId değişti ($(json_id "$TMP_DIR/refund-replay.json") != $REFUND_ID)"
echo "ok  refund replay          200 aynı refundId"

overpay_authorize_status="$(call overpay-authorize -X POST "$BASE_URL/api/payments/authorize" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $OVERPAY_AUTHORIZE_KEY" \
  --data "$(authorize_body "$OVERPAY_BOOKING_ID" "$OVERPAY_CUSTOMER_ID")")"
assert_status 201 "$overpay_authorize_status" "overpay authorize" "$(cat "$TMP_DIR/overpay-authorize.json")"
OVERPAY_PAYMENT_ID="$(json_id "$TMP_DIR/overpay-authorize.json")"

overpay_capture_status="$(call overpay-capture -X POST "$BASE_URL/api/payments/$OVERPAY_PAYMENT_ID/capture" \
  -H "Idempotency-Key: $OVERPAY_CAPTURE_KEY")"
assert_status 200 "$overpay_capture_status" "overpay capture" "$(cat "$TMP_DIR/overpay-capture.json")"

overpay_refund_status="$(call overpay-refund -X POST "$BASE_URL/api/payments/$OVERPAY_PAYMENT_ID/refund" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $OVERPAY_REFUND_KEY" \
  --data '{"amount":45.01,"reason":"other"}')"
assert_status 400 "$overpay_refund_status" "overpay refund" "$(cat "$TMP_DIR/overpay-refund.json")"
[[ "$(json_code "$TMP_DIR/overpay-refund.json")" == "refund.exceeds_amount" ]] \
  || fail "overpay refund: code refund.exceeds_amount değil: $(cat "$TMP_DIR/overpay-refund.json")"
echo "ok  overpay refund         400 refund.exceeds_amount"

get_status="$(call get "$BASE_URL/api/payments/$PAYMENT_ID")"
assert_status 200 "$get_status" "get" "$(cat "$TMP_DIR/get.json")"
[[ "$(json_status "$TMP_DIR/get.json")" == "Refunded" ]] \
  || fail "get: status Refunded değil: $(cat "$TMP_DIR/get.json")"
echo "ok  get                    200 status=Refunded"

echo "SMOKE PASS"
