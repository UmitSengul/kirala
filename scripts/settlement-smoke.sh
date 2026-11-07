#!/usr/bin/env bash
# P20-B — Settlement smoke testi (admin sorguları + booking → defter → iade).
#
# Compose "settlement", "booking", "payment", "catalog", "keycloak" ayaktayken koşulur (lead/desktop):
#   docker compose -f deploy/compose/compose.yaml --profile single up -d --build
#   scripts/keycloak-smoke.sh                      # realm + kullanıcılar + client secret
#   SETTLEMENT_URL=http://10.200.0.2:5087 \
#   BOOKING_URL=http://10.200.0.2:5082 \
#   KC_URL=https://10.200.0.2:8443 KC_ADMIN_PASSWORD=change_me \
#     CA_FILE=deploy/certs/ca.crt ./scripts/settlement-smoke.sh
#
# Beklenen sıra:
#   health 200 → admin/customer token → demo booking 201 Confirmed →
#   settlement satırı (≤10 sn) → summary/ledger'da brüt + %15 komisyon + net →
#   booking iptal 200 Cancelled → payment.refunded → ters kayıt (negatif) →
#   netEarnings 0 → token'sız 401 auth.unauthenticated → customer token 403 auth.forbidden.
#
# Ortam değişkenleri:
#   SETTLEMENT_URL   varsayılan http://10.200.0.2:5087 (host port eşlemesi; HTTP)
#   BOOKING_URL      varsayılan http://10.200.0.2:5082
#   KC_URL           varsayılan https://10.200.0.2:8443
#   CA_FILE          varsayılan <repo>/deploy/certs/ca.crt; Keycloak çağrıları --cacert
#   KC_CLIENT_ID     varsayılan kirala-smoke (direct grant; secret admin API'den okunur)
#   KC_ADMIN         varsayılan admin@kirala.test (realm rolu: admin)
#   KC_USER          varsayılan demo@kirala.test (customer)
#   KC_PASSWORD      varsayılan kirala_dev
#   ITEM_ID          varsayılan DE seed "Kamera" (45.00 EUR)
#
# Sır politikası: yalnız env/compose .env; secret hiçbir zaman ekrana yazılmaz.
# NOT: docker sandbox'ta yok; bu betik lead tarafından desktop'ta koşulacak.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SETTLEMENT_URL="${SETTLEMENT_URL:-http://10.200.0.2:5087}"
BOOKING_URL="${BOOKING_URL:-http://10.200.0.2:5082}"
KC_URL="${KC_URL:-https://10.200.0.2:8443}"
CA_FILE="${CA_FILE:-$ROOT/deploy/certs/ca.crt}"
KC_REALM="${KC_REALM:-kirala}"
KC_CLIENT_ID="${KC_CLIENT_ID:-kirala-smoke}"
KC_ADMIN_USER="${KC_ADMIN_USER:-admin}"
KC_ADMIN_PASSWORD="${KC_ADMIN_PASSWORD:-admin}"
KC_ADMIN="${KC_ADMIN:-admin@kirala.test}"
KC_USER="${KC_USER:-demo@kirala.test}"
KC_PASSWORD="${KC_PASSWORD:-kirala_dev}"
ITEM_ID="${ITEM_ID:-11111111-1111-1111-1111-111111111101}"
MARKET="${MARKET:-DE}"
CURRENCY="${CURRENCY:-EUR}"
VENDOR_ID="${VENDOR_ID:-aaaaaaaa-0000-0000-0000-000000000001}"
COMMISSION_RATE="0.15"

SETTLEMENT="${SETTLEMENT_URL%/}"
BOOKING="${BOOKING_URL%/}"
KC_BASE="${KC_URL%/}"

command -v jq >/dev/null 2>&1 || { echo "FAIL: jq gerekli" >&2; exit 1; }

if [[ ! -r "$CA_FILE" ]]; then
  echo "FAIL: CA dosyası okunamıyor: $CA_FILE" >&2
  echo "      CA_FILE ile dev CA'yı verin (örn. deploy/certs/ca.crt); -k/insecure kullanılmaz." >&2
  exit 1
fi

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

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

fail() {
  echo "FAIL: $*" >&2
  exit 1
}

assert_status() {
  local expected="$1" actual="$2" step="$3" body_file="${4:-}"
  [[ "$actual" == "$expected" ]] \
    || fail "$step: beklenen HTTP $expected, gelen $actual (gövde: $(cat "$body_file" 2>/dev/null || true))"
}

assert_code() {
  local name="$1" expected="$2" actual
  actual="$(jq -r '.code // empty' "$TMP_DIR/$name.json")"
  [[ "$actual" == "$expected" ]] \
    || fail "$name: code '$expected' değil: $(cat "$TMP_DIR/$name.json")"
}

# call <ad> <curl argümanları...> → HTTP durum kodunu yazar, gövdeyi $TMP_DIR/<ad>.json'a bırakır.
call() {
  local name="$1"
  shift
  curl -sS --cacert "$CA_FILE" -o "$TMP_DIR/$name.json" -w '%{http_code}' "$@"
}

json_id() {
  jq -r '.id // empty' "$TMP_DIR/$1.json"
}

# Önceki smoke koşuları aynı satıcıda biriktiği için beklenen değer = taban + bu koşunun etkisi.
assert_amount_delta() {
  local name="$1" base="$2" add="$3" file="$4" actual expected
  actual="$(summary_value "$name" "$file")"
  [[ -n "$actual" && "$actual" != "null" ]] \
    || fail "summary: '$name' ($CURRENCY) yok: $(cat "$file")"
  expected="$(jq -n --argjson base "$base" --argjson add "$add" '$base + $add')"
  jq -n -e --argjson actual "$actual" --argjson expected "$expected" \
    '((($actual - $expected) | fabs) < 0.001)' >/dev/null \
    || fail "summary: '$name' beklenen $expected (taban $base + $add), gelen $actual — gövde: $(cat "$file")"
}

summary_value() {
  local name="$1" file="$2" value
  value="$(jq -r --arg c "$CURRENCY" --arg n "$name" \
    '.currencies[]? | select(.currency==$c) | .[$n] // empty' "$file" 2>/dev/null || true)"
  printf '%s' "${value:-0}"
}

# --- Keycloak: admin token + kirala-smoke client secret (repoda sır yok) ---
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

client_secret="$(kc_curl -H "Authorization: Bearer $admin_token" \
  "$KC_BASE/admin/realms/$KC_REALM/clients/$client_uuid/client-secret" | jq -r '.value // empty')"

if [[ -z "$client_secret" ]]; then
  client_secret="$(kc_curl -X POST -H "Authorization: Bearer $admin_token" \
    "$KC_BASE/admin/realms/$KC_REALM/clients/$client_uuid/client-secret" | jq -r '.value // empty')"
fi
[[ -n "$client_secret" ]] || fail "kirala-smoke client secret okunamadı"

get_token() {
  local username="$1" response token
  response="$(kc_curl -X POST "$KC_BASE/realms/$KC_REALM/protocol/openid-connect/token" \
    -H 'Content-Type: application/x-www-form-urlencoded' \
    --data-urlencode 'grant_type=password' \
    --data-urlencode "client_id=$KC_CLIENT_ID" \
    --data-urlencode "client_secret=$client_secret" \
    --data-urlencode "username=$username" \
    --data-urlencode "password=$KC_PASSWORD" \
    --data-urlencode 'scope=openid')"

  token="$(jq -r '.access_token // empty' <<<"$response")"
  [[ -n "$token" ]] \
    || fail "token alınamadı ($username): $(jq -r '.error_description // .error // "yanıt yok"' <<<"$response" 2>/dev/null || true)"
  printf '%s' "$token"
}

ADMIN_TOKEN="$(get_token "$KC_ADMIN")"
CUSTOMER_TOKEN="$(get_token "$KC_USER")"

# Taban özet: aynı satıcıda önceki koşulardan kalan satırlar olabilir.
summary_status="$(call summary-baseline "$SETTLEMENT/api/settlement/sellers/$VENDOR_ID/summary" \
  -H "Authorization: Bearer $ADMIN_TOKEN")"
assert_status 200 "$summary_status" "summary-baseline" "$TMP_DIR/summary-baseline.json"
BASE_GROSS_SALES="$(summary_value grossSales "$TMP_DIR/summary-baseline.json")"
BASE_REFUNDS="$(summary_value refunds "$TMP_DIR/summary-baseline.json")"
BASE_COMMISSION="$(summary_value commission "$TMP_DIR/summary-baseline.json")"
BASE_COMMISSION_REVERSED="$(summary_value commissionReversed "$TMP_DIR/summary-baseline.json")"
BASE_NET_EARNINGS="$(summary_value netEarnings "$TMP_DIR/summary-baseline.json")"

# Her koşuda yeni anahtar/aralık: tekrar koşu eski kayıtlarla karışmasın.
IDEMPOTENCY_KEY="$(new_uuid)"
OFFSET_DAYS=$(( (RANDOM % 58) + 3 ))
OFFSET_HOURS=$(( RANDOM % 24 ))
START="$(date -u -d "+${OFFSET_DAYS} days ${OFFSET_HOURS} hours" +%Y-%m-%dT%H:%M:%SZ)"
END="$(date -u -d "+${OFFSET_DAYS} days ${OFFSET_HOURS} hours 2 hours" +%Y-%m-%dT%H:%M:%SZ)"
BOOKING_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$ITEM_ID" "$START" "$END")"

health_status="$(curl -sS -o /dev/null -w '%{http_code}' "$SETTLEMENT/health")"
assert_status 200 "$health_status" "settlement health"
echo "ok  settlement health             200"

# AC-1/AC-2: demo booking (Payment simüle → Confirmed → booking.confirmed yayınlanır).
create_status="$(call booking-create -X POST "$BOOKING/api/bookings" \
  -H 'Content-Type: application/json' \
  -H "X-Market: $MARKET" \
  -H "Authorization: Bearer $CUSTOMER_TOKEN" \
  -H "Idempotency-Key: $IDEMPOTENCY_KEY" \
  --data "$BOOKING_BODY")"
assert_status 201 "$create_status" "booking-create" "$TMP_DIR/booking-create.json"

BOOKING_ID="$(json_id booking-create)"
[[ -n "$BOOKING_ID" ]] || fail "booking-create: yanıtta id yok"
[[ "$(jq -r '.status // empty' "$TMP_DIR/booking-create.json")" == "Confirmed" ]] \
  || fail "booking-create: status Confirmed değil: $(cat "$TMP_DIR/booking-create.json")"

TOTAL="$(jq -r '.total.amount // empty' "$TMP_DIR/booking-create.json")"
[[ -n "$TOTAL" ]] || fail "booking-create: total.amount yok"
COMMISSION="$(jq -n --argjson gross "$TOTAL" --argjson rate "$COMMISSION_RATE" \
  '($gross * $rate) | . * 100 | round / 100')"
NET="$(jq -n --argjson gross "$TOTAL" --argjson commission "$COMMISSION" \
  '$gross - $commission')"
echo "ok  booking create                 201 id=$BOOKING_ID total=$TOTAL $CURRENCY"

# AC-1: settlement satırı ≤10 sn içinde oluşur.
detail_status=""
for _ in $(seq 1 20); do
  detail_status="$(call settlement-detail "$SETTLEMENT/api/settlement/bookings/$BOOKING_ID" \
    -H "Authorization: Bearer $ADMIN_TOKEN")"
  if [[ "$detail_status" == "200" ]] \
    && jq -e '(.entries | map(select(.kind == "sale")) | length) >= 1' \
      "$TMP_DIR/settlement-detail.json" >/dev/null 2>&1; then
    break
  fi
  sleep 0.5
done
assert_status 200 "$detail_status" "settlement-detail" "$TMP_DIR/settlement-detail.json"

sale_gross="$(jq -r '.entries[] | select(.kind == "sale") | .gross' "$TMP_DIR/settlement-detail.json" | head -1)"
sale_commission="$(jq -r '.entries[] | select(.kind == "sale") | .commission' "$TMP_DIR/settlement-detail.json" | head -1)"
sale_net="$(jq -r '.entries[] | select(.kind == "sale") | .vendorAmount' "$TMP_DIR/settlement-detail.json" | head -1)"
[[ "$sale_gross" == "$TOTAL" ]] \
  || fail "sale: gross $TOTAL değil: $sale_gross"
jq -n -e --argjson actual "$sale_commission" --argjson expected "$COMMISSION" \
  '((($actual - $expected) | fabs) < 0.001)' >/dev/null \
  || fail "sale: komisyon 15% değil: $sale_commission (beklenen $COMMISSION)"
jq -n -e --argjson actual "$sale_net" --argjson expected "$NET" \
  '((($actual - $expected) | fabs) < 0.001)' >/dev/null \
  || fail "sale: net $NET değil: $sale_net"
echo "ok  settlement sale               200 gross=$TOTAL commission=$COMMISSION net=$NET"

# AC-8: admin summary + ledger.
summary_status="$(call summary "$SETTLEMENT/api/settlement/sellers/$VENDOR_ID/summary" \
  -H "Authorization: Bearer $ADMIN_TOKEN")"
assert_status 200 "$summary_status" "summary" "$TMP_DIR/summary.json"
assert_amount_delta grossSales "$BASE_GROSS_SALES" "$TOTAL" "$TMP_DIR/summary.json"
assert_amount_delta commission "$BASE_COMMISSION" "$COMMISSION" "$TMP_DIR/summary.json"
assert_amount_delta netEarnings "$BASE_NET_EARNINGS" "$NET" "$TMP_DIR/summary.json"
echo "ok  summary                       200 brüt/komisyon/net doğru"

ledger_status="$(call ledger "$SETTLEMENT/api/settlement/sellers/$VENDOR_ID/ledger?pageSize=200" \
  -H "Authorization: Bearer $ADMIN_TOKEN")"
assert_status 200 "$ledger_status" "ledger" "$TMP_DIR/ledger.json"
jq -e --arg id "$BOOKING_ID" '.items | any(.bookingId == $id and .kind == "sale")' \
  "$TMP_DIR/ledger.json" >/dev/null \
  || fail "ledger: satış satırı görünmüyor ($BOOKING_ID)"
echo "ok  ledger                        200 satış satırı görünür"

# AC-3/AC-4: iptal → Payment tam iade → payment.refunded → ters kayıt.
cancel_status="$(call cancel -X POST "$BOOKING/api/bookings/$BOOKING_ID/cancel" \
  -H "Authorization: Bearer $CUSTOMER_TOKEN")"
assert_status 200 "$cancel_status" "cancel" "$TMP_DIR/cancel.json"
[[ "$(jq -r '.status // empty' "$TMP_DIR/cancel.json")" == "Cancelled" ]] \
  || fail "cancel: status Cancelled değil: $(cat "$TMP_DIR/cancel.json")"
echo "ok  booking cancel                 200 status=Cancelled"

detail_status=""
for _ in $(seq 1 20); do
  detail_status="$(call settlement-detail "$SETTLEMENT/api/settlement/bookings/$BOOKING_ID" \
    -H "Authorization: Bearer $ADMIN_TOKEN")"
  if [[ "$detail_status" == "200" ]] \
    && jq -e '(.entries | map(select(.kind == "refund")) | length) >= 1' \
      "$TMP_DIR/settlement-detail.json" >/dev/null 2>&1; then
    break
  fi
  sleep 0.5
done
assert_status 200 "$detail_status" "settlement-detail-refund" "$TMP_DIR/settlement-detail.json"

refund_gross="$(jq -r '.entries[] | select(.kind == "refund") | .gross' "$TMP_DIR/settlement-detail.json" | head -1)"
refund_commission="$(jq -r '.entries[] | select(.kind == "refund") | .commission' "$TMP_DIR/settlement-detail.json" | head -1)"
refund_net="$(jq -r '.entries[] | select(.kind == "refund") | .vendorAmount' "$TMP_DIR/settlement-detail.json" | head -1)"
jq -n -e --argjson actual "$refund_gross" --argjson total "$TOTAL" \
  '((($actual + $total) | fabs) < 0.001)' >/dev/null \
  || fail "refund: gross -$TOTAL değil: $refund_gross"
jq -n -e --argjson actual "$refund_commission" --argjson commission "$COMMISSION" \
  '((($actual + $commission) | fabs) < 0.001)' >/dev/null \
  || fail "refund: komisyon -$COMMISSION değil: $refund_commission"
jq -n -e --argjson actual "$refund_net" --argjson net "$NET" \
  '((($actual + $net) | fabs) < 0.001)' >/dev/null \
  || fail "refund: net -$NET değil: $refund_net"
echo "ok  settlement refund             200 ters kayıt negatif"

summary_status="$(call summary-refund "$SETTLEMENT/api/settlement/sellers/$VENDOR_ID/summary" \
  -H "Authorization: Bearer $ADMIN_TOKEN")"
assert_status 200 "$summary_status" "summary-refund" "$TMP_DIR/summary-refund.json"
assert_amount_delta netEarnings "$BASE_NET_EARNINGS" "0" "$TMP_DIR/summary-refund.json"
assert_amount_delta commissionReversed "$BASE_COMMISSION_REVERSED" "$COMMISSION" "$TMP_DIR/summary-refund.json"
assert_amount_delta refunds "$BASE_REFUNDS" "$TOTAL" "$TMP_DIR/summary-refund.json"
assert_amount_delta grossSales "$BASE_GROSS_SALES" "$TOTAL" "$TMP_DIR/summary-refund.json"
assert_amount_delta commission "$BASE_COMMISSION" "$COMMISSION" "$TMP_DIR/summary-refund.json"
echo "ok  summary refund                200 netEarnings tabanına döndü, komisyon iade edildi"

# AC-8: yalnız admin. Token'sız 401, customer 403.
unauth_status="$(call unauthenticated "$SETTLEMENT/api/settlement/sellers/$VENDOR_ID/summary")"
assert_status 401 "$unauth_status" "unauthenticated" "$TMP_DIR/unauthenticated.json"
assert_code unauthenticated auth.unauthenticated
echo "ok  token'sız                    401 auth.unauthenticated"

customer_status="$(call customer "$SETTLEMENT/api/settlement/sellers/$VENDOR_ID/summary" \
  -H "Authorization: Bearer $CUSTOMER_TOKEN")"
assert_status 403 "$customer_status" "customer" "$TMP_DIR/customer.json"
assert_code customer auth.forbidden
echo "ok  customer token                403 auth.forbidden"

echo "SMOKE PASS"
