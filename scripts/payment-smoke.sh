#!/usr/bin/env bash
# P5-A/P8-B Payment smoke (paket §5). Compose "payment" servisi ayaktayken koşulur.
#
#   docker compose -f deploy/compose/compose.yaml --profile single up -d --build
#   docker compose -f deploy/compose/compose.yaml ps          # payment healthy olmalı
#   KC_ADMIN_PASSWORD=change_me CA_FILE=deploy/certs/ca.crt scripts/payment-smoke.sh
#
# P8-B/P12-A: Payment 8080 ve Keycloak 8443 yalnız HTTPS. CA_FILE **zorunludur** (public dev CA'sı;
# deploy/certs/ca.crt); tüm Payment ve Keycloak çağrıları --cacert ile doğrulanır. -k/insecure yasaktır.
# CA_FILE varsayılanı <repo>/deploy/certs/ca.crt; eksikse net hata.
#
# P13 (D-P13-7): Payment iç hattı mTLS ister. Bu betik doğrudan Payment'a gittiği için istemci
# sertifikası **CLIENT_CERT** (varsayılan deploy/certs/booking-client.crt) ve **CLIENT_KEY**
# (deploy/certs/booking-client.key) ile sunulur; tüm Payment çağrıları --cert/--key taşır.
# Sertifika/anahtar yoksa net hata; -k yok. Keycloak çağrıları etkilenmez (yalnız --cacert).
#
# P6-C1: Payment iş uçları servis token'ı ister (aud=payment-api, rol=service). Betik
# `booking-payment` istemcisiyle client_credentials token'ı alır; secret repoda yoktur,
# `BOOKING_PAYMENT_SECRET` verilirse o kullanılır, yoksa Keycloak admin API'sinden okunur.
# Token/secret ekrana yazılmaz. Başta tokensız çağrının 401 döndüğü doğrulanır.
#
# Beklenen: tokensız 401 auth.unauthenticated → authorize 201 → aynı anahtar 200 (aynı id) → decline 402 → capture 200 →
#           capture replay 200 → kısmi iade 200 (PartiallyRefunded, refundedAmount) →
#           kalan iade 200 (Refunded) → replay 200 (aynı refundId, çift düşmez) →
#           aşan iade 409 refund.exceeds_amount → GET 200 "Refunded".
#
# NOT: docker sandbox'ta yok; bu betik lead tarafından desktop'ta koşulacak.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BASE_URL="${BASE_URL:-https://localhost:5083}"
CA_FILE="${CA_FILE:-$ROOT/deploy/certs/ca.crt}"
# P13: Payment mTLS istemcisi (bkz. scripts/gen-dev-certs.sh → booking-client seti).
CLIENT_CERT="${CLIENT_CERT:-$ROOT/deploy/certs/booking-client.crt}"
CLIENT_KEY="${CLIENT_KEY:-$ROOT/deploy/certs/booking-client.key}"
KC_URL="${KC_URL:-https://10.200.0.2:8443}"
KC_REALM="${KC_REALM:-kirala}"
KC_CLIENT_ID="${KC_CLIENT_ID:-booking-payment}"
KC_ADMIN_USER="${KC_ADMIN_USER:-admin}"
KC_ADMIN_PASSWORD="${KC_ADMIN_PASSWORD:-admin}"
BOOKING_PAYMENT_SECRET="${BOOKING_PAYMENT_SECRET:-}"

command -v jq >/dev/null 2>&1 || { echo "FAIL: jq gerekli" >&2; exit 1; }

# P12-A (D-P12A-5): Keycloak 8443 HTTPS; dev CA her iki hedef için de zorunlu, `-k` yok.
[[ -n "$CA_FILE" && -r "$CA_FILE" ]] || {
  echo "FAIL: CA_FILE gerekli/okunamıyor: ${CA_FILE:-<boş>} (örn. deploy/certs/ca.crt)" >&2
  exit 1
}

# P8-B: https'te CA doğrulaması zorunlu; `-k` yok. http:// yalnız negatif test/geri uyum içindir.
# P13: https'te ayrıca istemci sertifikası zorunlu (Payment mTLS); yoksa net hata.
use_ca=0
case "$BASE_URL" in
  https://*)
    [[ -n "$CA_FILE" ]] || { echo "FAIL: CA_FILE gerekli: https ($BASE_URL)" >&2; exit 1; }
    [[ -r "$CA_FILE" ]] || { echo "FAIL: CA_FILE okunamıyor: $CA_FILE" >&2; exit 1; }
    [[ -n "$CLIENT_CERT" && -r "$CLIENT_CERT" ]] || {
      echo "FAIL: CLIENT_CERT gerekli/okunamıyor: ${CLIENT_CERT:-<boş>} (P13 mTLS; scripts/gen-dev-certs.sh)" >&2
      exit 1
    }
    [[ -n "$CLIENT_KEY" && -r "$CLIENT_KEY" ]] || {
      echo "FAIL: CLIENT_KEY gerekli/okunamıyor: ${CLIENT_KEY:-<boş>} (P13 mTLS; scripts/gen-dev-certs.sh)" >&2
      exit 1
    }
    use_ca=1
    ;;
  http://*)
    ;;
  *)
    echo "FAIL: BASE_URL http:// veya https:// olmalı: $BASE_URL" >&2
    exit 1
    ;;
esac

# Payment çağrıları TLS doğrulamalıdır. Dizi yerine bayrak: eski bash sürümlerinde
# boş dizi + `set -u` sorun çıkarmasın. P13: istemci sertifikası (--cert/--key) her çağrıda.
payment_curl() {
  if [[ "$use_ca" -eq 1 ]]; then
    curl -sS --cacert "$CA_FILE" --cert "$CLIENT_CERT" --key "$CLIENT_KEY" "$@"
  else
    curl -sS "$@"
  fi
}

# P12-A: Keycloak çağrıları da dev CA ile doğrulanır (8443 HTTPS). `-k` yok.
kc_curl() {
  curl -sS --cacert "$CA_FILE" "$@"
}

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
REFUND_REMAIN_KEY="${REFUND_REMAIN_KEY:-$(new_uuid)}"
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
# P6-C1: iş uçlarının tamamı servis token'ı taşır.
call() {
  local name="$1"
  shift
  payment_curl -o "$TMP_DIR/$name.json" -w '%{http_code}' \
    -H "Authorization: Bearer $ACCESS_TOKEN" "$@"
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

# P17: Payment yanıtındaki refundedAmount (`{"amount":10.00,...}` veya düz sayı) → normalize edilmiş sayı.
json_refunded_amount() {
  local raw
  raw="$(grep -o '"refundedAmount":[^,}]*' "$1" | head -n 1 | grep -o '[0-9.]\+' | head -n 1)"
  [[ -n "$raw" ]] || return 1
  awk -v value="$raw" 'BEGIN { printf "%g", value }'
}

authorize_body() {
  printf '{"bookingId":"%s","customerId":"%s","amount":45.00,"currency":"EUR"}' "$1" "$2"
}

# --- Keycloak: admin token + booking-payment secret + client_credentials token (repoda sır yok) ---
KC_BASE="${KC_URL%/}"
admin_token="$(kc_curl -X POST "$KC_BASE/realms/master/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=password' \
  --data-urlencode 'client_id=admin-cli' \
  --data-urlencode "username=$KC_ADMIN_USER" \
  --data-urlencode "password=$KC_ADMIN_PASSWORD" | jq -r '.access_token // empty')"
[[ -n "$admin_token" ]] || fail "Keycloak admin token alınamadı ($KC_BASE, kullanıcı: $KC_ADMIN_USER)"

client_uuid="$(kc_curl -H "Authorization: Bearer $admin_token" \
  "$KC_BASE/admin/realms/$KC_REALM/clients?clientId=$KC_CLIENT_ID" | jq -r '.[0].id // empty')"
[[ -n "$client_uuid" ]] || fail "Keycloak istemcisi bulunamadı: $KC_CLIENT_ID (önce keycloak-smoke.sh)"

if [[ -n "$BOOKING_PAYMENT_SECRET" ]]; then
  client_secret="$BOOKING_PAYMENT_SECRET"
else
  client_secret="$(kc_curl -H "Authorization: Bearer $admin_token" \
    "$KC_BASE/admin/realms/$KC_REALM/clients/$client_uuid/client-secret" | jq -r '.value // empty')"

  if [[ -z "$client_secret" ]]; then
    client_secret="$(kc_curl -X POST -H "Authorization: Bearer $admin_token" \
      "$KC_BASE/admin/realms/$KC_REALM/clients/$client_uuid/client-secret" | jq -r '.value // empty')"
  fi
fi
[[ -n "$client_secret" ]] || fail "$KC_CLIENT_ID client secret okunamadı"

token_resp="$(kc_curl -X POST "$KC_BASE/realms/$KC_REALM/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=client_credentials' \
  --data-urlencode "client_id=$KC_CLIENT_ID" \
  --data-urlencode "client_secret=$client_secret")"
ACCESS_TOKEN="$(jq -r '.access_token // empty' <<<"$token_resp")"
[[ -n "$ACCESS_TOKEN" ]] \
  || fail "client_credentials token alınamadı ($KC_CLIENT_ID): $(jq -r '.error_description // .error // "yanıt yok"' <<<"$token_resp" 2>/dev/null || true)"
echo "ok  token                       client_credentials ($KC_CLIENT_ID)"

# AC-20/AC-27: tokensız iş ucu 401 auth.unauthenticated + WWW-Authenticate.
unauth_status="$(payment_curl -o "$TMP_DIR/unauthenticated.json" -w '%{http_code}' \
  -D "$TMP_DIR/unauthenticated.headers" \
  -X POST "$BASE_URL/api/payments/authorize" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $(new_uuid)" \
  --data "$(authorize_body "$(new_uuid)" "$(new_uuid)")")"
assert_status 401 "$unauth_status" "tokensız authorize" "$(cat "$TMP_DIR/unauthenticated.json")"

[[ "$(json_code "$TMP_DIR/unauthenticated.json")" == "auth.unauthenticated" ]] \
  || fail "tokensız authorize: code auth.unauthenticated değil: $(cat "$TMP_DIR/unauthenticated.json")"
grep -qi '^www-authenticate: Bearer' "$TMP_DIR/unauthenticated.headers" \
  || fail "tokensız authorize: WWW-Authenticate: Bearer yok"
echo "ok  token'sız authorize         401 auth.unauthenticated + WWW-Authenticate"

health_status="$(payment_curl -o /dev/null -w '%{http_code}' "$BASE_URL/health")"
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

# P17/AC-1: kısmi iade kabul edilir; ödeme PartiallyRefunded + refundedAmount artar.
partial_status="$(call refund-partial -X POST "$BASE_URL/api/payments/$PAYMENT_ID/refund" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $REFUND_KEY" \
  --data '{"amount":10.00,"reason":"customer_cancelled"}')"
assert_status 200 "$partial_status" "partial refund" "$(cat "$TMP_DIR/refund-partial.json")"
REFUND_ID="$(json_id "$TMP_DIR/refund-partial.json")"
[[ -n "$REFUND_ID" ]] || fail "partial refund: yanıtta id yok"

partial_get_status="$(call refund-partial-get "$BASE_URL/api/payments/$PAYMENT_ID")"
assert_status 200 "$partial_get_status" "partial refund GET" "$(cat "$TMP_DIR/refund-partial-get.json")"
[[ "$(json_status "$TMP_DIR/refund-partial-get.json")" == "PartiallyRefunded" ]] \
  || fail "partial refund: status PartiallyRefunded değil: $(cat "$TMP_DIR/refund-partial-get.json")"
[[ "$(json_refunded_amount "$TMP_DIR/refund-partial-get.json")" == "10" ]] \
  || fail "partial refund: refundedAmount 10 değil: $(cat "$TMP_DIR/refund-partial-get.json")"
echo "ok  partial refund         200 id=$REFUND_ID status=PartiallyRefunded refunded=10.00"

# P17/AC-3: tutarsız iade kalan bakiyeyi (35.00) kapatır.
remain_status="$(call refund-remain -X POST "$BASE_URL/api/payments/$PAYMENT_ID/refund" \
  -H 'Content-Type: application/json' \
  -H "Idempotency-Key: $REFUND_REMAIN_KEY" \
  --data '{"reason":"customer_cancelled"}')"
assert_status 200 "$remain_status" "remaining refund" "$(cat "$TMP_DIR/refund-remain.json")"

refund_get_status="$(call refund-get "$BASE_URL/api/payments/$PAYMENT_ID")"
assert_status 200 "$refund_get_status" "refund GET" "$(cat "$TMP_DIR/refund-get.json")"
[[ "$(json_status "$TMP_DIR/refund-get.json")" == "Refunded" ]] \
  || fail "remaining refund: status Refunded değil: $(cat "$TMP_DIR/refund-get.json")"
[[ "$(json_refunded_amount "$TMP_DIR/refund-get.json")" == "45" ]] \
  || fail "remaining refund: refundedAmount 45 değil: $(cat "$TMP_DIR/refund-get.json")"
echo "ok  remaining refund       200 status=Refunded refunded=45.00"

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
assert_status 409 "$overpay_refund_status" "overpay refund" "$(cat "$TMP_DIR/overpay-refund.json")"
[[ "$(json_code "$TMP_DIR/overpay-refund.json")" == "refund.exceeds_amount" ]] \
  || fail "overpay refund: code refund.exceeds_amount değil: $(cat "$TMP_DIR/overpay-refund.json")"
echo "ok  overpay refund         409 refund.exceeds_amount"

get_status="$(call get "$BASE_URL/api/payments/$PAYMENT_ID")"
assert_status 200 "$get_status" "get" "$(cat "$TMP_DIR/get.json")"
[[ "$(json_status "$TMP_DIR/get.json")" == "Refunded" ]] \
  || fail "get: status Refunded değil: $(cat "$TMP_DIR/get.json")"
echo "ok  get                    200 status=Refunded"

echo "SMOKE PASS"
