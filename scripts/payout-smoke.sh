#!/usr/bin/env bash
# P20-C — hakediş + payout simülasyonu smoke testi.
#
# Compose "settlement", "booking", "payment", "catalog", "keycloak" ayaktayken koşulur (lead/desktop):
#   docker compose -f deploy/compose/compose.yaml --profile single up -d --build
#   scripts/keycloak-smoke.sh                      # realm + vendor@kirala.test + client secret
#   SETTLEMENT_URL=http://10.200.0.2:5087 \
#   BOOKING_URL=http://10.200.0.2:5082 \
#   KC_URL=https://10.200.0.2:8443 KC_ADMIN_PASSWORD=change_me \
#     CA_FILE=deploy/certs/ca.crt ./scripts/payout-smoke.sh
#
# Beklenen sıra:
#   settlement health 200 → vendor/customer token → (varsa) açık talep temizliği →
#   demo booking 201 Confirmed → defter satışı (≤10 sn) → /me/summary'de bakiye artar →
#   talep 201 → bakiye düşer → ikinci talep 409 payout.already_requested →
#   admin /payouts?status=requested → /paid 200 → bakiye kalıcı düşük →
#   customer /me/summary 403 auth.forbidden → admin /me/summary 403 → tokensız 401.
#
# Ortam değişkenleri:
#   SETTLEMENT_URL   varsayılan http://10.200.0.2:5087 (host port eşlemesi; HTTP)
#   BOOKING_URL      varsayılan http://10.200.0.2:5082
#   KC_URL           varsayılan https://10.200.0.2:8443
#   CA_FILE          varsayılan <repo>/deploy/certs/ca.crt; Keycloak çağrıları --cacert
#   KC_CLIENT_ID     varsayılan kirala-smoke (direct grant; secret admin API'den okunur)
#   KC_ADMIN         varsayılan admin@kirala.test (realm rolu: admin)
#   KC_VENDOR        varsayılan vendor@kirala.test (realm rolu: vendor; sub aaaaaaaa-...0001)
#   KC_USER          varsayılan demo@kirala.test (customer; 403 kanıtı)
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
KC_VENDOR="${KC_VENDOR:-vendor@kirala.test}"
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

summary_value() {
  local file="$1" name="$2" value
  value="$(jq -r --arg c "$CURRENCY" --arg n "$name" \
    '.currencies[]? | select(.currency == $c) | .[$n] // empty' "$file" 2>/dev/null || true)"
  printf '%s' "${value:-0}"
}

# Yüzen nokta yok: jq ile 0.001 toleranslı karşılaştırma (para birimi kuruşu).
assert_amount_close() {
  local actual="$1" expected="$2" step="$3"
  jq -n -e --argjson actual "$actual" --argjson expected "$expected" \
    '((($actual - $expected) | fabs) < 0.001)' >/dev/null \
    || fail "$step: beklenen $expected, gelen $actual"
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
VENDOR_TOKEN="$(get_token "$KC_VENDOR")"
CUSTOMER_TOKEN="$(get_token "$KC_USER")"

health_status="$(curl -sS -o /dev/null -w '%{http_code}' "$SETTLEMENT/health")"
assert_status 200 "$health_status" "settlement health"
echo "ok  settlement health             200"

# AC-1/AC-2: satıcı kendi özetini görür; vendorId token sub'ıdır.
vendor_summary_status="$(call vendor-summary "$SETTLEMENT/api/settlement/me/summary" \
  -H "Authorization: Bearer $VENDOR_TOKEN")"
assert_status 200 "$vendor_summary_status" "vendor-summary" "$TMP_DIR/vendor-summary.json"

summary_vendor="$(jq -r '.vendorId // empty' "$TMP_DIR/vendor-summary.json")"
[[ "$summary_vendor" == "$VENDOR_ID" ]] \
  || fail "vendor-summary: vendorId '$VENDOR_ID' değil: $summary_vendor"
echo "ok  satıcı özeti                 200 vendorId=$VENDOR_ID"

# Tekrar koşularda açık talep kalırsa 409 üretmesin: önce admin reddeder (temizlik).
while IFS= read -r open_id; do
  [[ -z "$open_id" ]] && continue
  cleanup_status="$(call cleanup -X POST "$SETTLEMENT/api/settlement/payouts/$open_id/rejected" \
    -H 'Content-Type: application/json' \
    -H "Authorization: Bearer $ADMIN_TOKEN" \
    --data '{"note":"payout-smoke cleanup"}')"
  assert_status 200 "$cleanup_status" "cleanup" "$TMP_DIR/cleanup.json"
  echo "ok  önceki açık talep temizlendi 200 id=$open_id"
done < <(jq -r '.openPayouts[]?.id' "$TMP_DIR/vendor-summary.json")

# Temizlik sonrası taban: reddedilen talep rezervi geri bıraktığı için yeniden okunur.
baseline_status="$(call vendor-summary-clean "$SETTLEMENT/api/settlement/me/summary" \
  -H "Authorization: Bearer $VENDOR_TOKEN")"
assert_status 200 "$baseline_status" "vendor-summary-clean" "$TMP_DIR/vendor-summary-clean.json"
BASE_AVAILABLE="$(summary_value "$TMP_DIR/vendor-summary-clean.json" availableAmount)"

# AC-2: satış üret (demo booking → booking.confirmed → Settlement defteri).
IDEMPOTENCY_KEY="$(new_uuid)"
OFFSET_DAYS=$(( (RANDOM % 58) + 3 ))
OFFSET_HOURS=$(( RANDOM % 24 ))
START="$(date -u -d "+${OFFSET_DAYS} days ${OFFSET_HOURS} hours" +%Y-%m-%dT%H:%M:%SZ)"
END="$(date -u -d "+${OFFSET_DAYS} days ${OFFSET_HOURS} hours 2 hours" +%Y-%m-%dT%H:%M:%SZ)"
BOOKING_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$ITEM_ID" "$START" "$END")"

create_status="$(call booking-create -X POST "$BOOKING/api/bookings" \
  -H 'Content-Type: application/json' \
  -H "X-Market: $MARKET" \
  -H "Authorization: Bearer $CUSTOMER_TOKEN" \
  -H "Idempotency-Key: $IDEMPOTENCY_KEY" \
  --data "$BOOKING_BODY")"
assert_status 201 "$create_status" "booking-create" "$TMP_DIR/booking-create.json"

BOOKING_ID="$(json_id booking-create)"
[[ -n "$BOOKING_ID" ]] || fail "booking-create: yanıtta id yok"

TOTAL="$(jq -r '.total.amount // empty' "$TMP_DIR/booking-create.json")"
[[ -n "$TOTAL" ]] || fail "booking-create: total.amount yok"
COMMISSION="$(jq -n --argjson gross "$TOTAL" --argjson rate "$COMMISSION_RATE" \
  '($gross * $rate) | . * 100 | round / 100')"
NET="$(jq -n --argjson gross "$TOTAL" --argjson commission "$COMMISSION" '$gross - $commission')"
echo "ok  booking create                 201 id=$BOOKING_ID total=$TOTAL $CURRENCY"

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

AFTER_SALE_STATUS="$(call vendor-summary-sale "$SETTLEMENT/api/settlement/me/summary" \
  -H "Authorization: Bearer $VENDOR_TOKEN")"
assert_status 200 "$AFTER_SALE_STATUS" "vendor-summary-sale" "$TMP_DIR/vendor-summary-sale.json"
AVAILABLE_AFTER_SALE="$(summary_value "$TMP_DIR/vendor-summary-sale.json" availableAmount)"
EXPECTED_AFTER_SALE="$(jq -n --argjson base "$BASE_AVAILABLE" --argjson net "$NET" '$base + $net')"
assert_amount_close "$AVAILABLE_AFTER_SALE" "$EXPECTED_AFTER_SALE" "satış sonrası bakiye"
echo "ok  satış sonrası bakiye          200 available=$AVAILABLE_AFTER_SALE (+$NET)"

# AC-3/AC-4: tam bakiye kadar talep 201.
PAYOUT_KEY="$(new_uuid)"
PAYOUT_BODY="$(jq -n --argjson amount "$NET" --arg currency "$CURRENCY" \
  '{amount: $amount, currency: $currency}')"

payout_status="$(call payout-create -X POST "$SETTLEMENT/api/settlement/me/payouts" \
  -H 'Content-Type: application/json' \
  -H "Authorization: Bearer $VENDOR_TOKEN" \
  -H "Idempotency-Key: $PAYOUT_KEY" \
  --data "$PAYOUT_BODY")"
assert_status 201 "$payout_status" "payout-create" "$TMP_DIR/payout-create.json"

PAYOUT_ID="$(json_id payout-create)"
[[ -n "$PAYOUT_ID" ]] || fail "payout-create: yanıtta id yok"
[[ "$(jq -r '.status // empty' "$TMP_DIR/payout-create.json")" == "requested" ]] \
  || fail "payout-create: status requested değil: $(cat "$TMP_DIR/payout-create.json")"
assert_amount_close "$(jq -r '.amount' "$TMP_DIR/payout-create.json")" "$NET" "payout-create: amount"
echo "ok  payout talebi                 201 id=$PAYOUT_ID amount=$NET $CURRENCY"

# AC-2/AC-4: talep bakiyeyi rezerve eder; ikinci talep 409 already_requested.
AFTER_REQUEST_STATUS="$(call vendor-summary-request "$SETTLEMENT/api/settlement/me/summary" \
  -H "Authorization: Bearer $VENDOR_TOKEN")"
assert_status 200 "$AFTER_REQUEST_STATUS" "vendor-summary-request" "$TMP_DIR/vendor-summary-request.json"
AVAILABLE_AFTER_REQUEST="$(summary_value "$TMP_DIR/vendor-summary-request.json" availableAmount)"
EXPECTED_AFTER_REQUEST="$(jq -n --argjson before "$AVAILABLE_AFTER_SALE" --argjson amount "$NET" \
  '$before - $amount')"
assert_amount_close "$AVAILABLE_AFTER_REQUEST" "$EXPECTED_AFTER_REQUEST" "talep sonrası bakiye"
echo "ok  talep sonrası bakiye          200 available=$AVAILABLE_AFTER_REQUEST (-$NET)"

second_status="$(call payout-second -X POST "$SETTLEMENT/api/settlement/me/payouts" \
  -H 'Content-Type: application/json' \
  -H "Authorization: Bearer $VENDOR_TOKEN" \
  -H "Idempotency-Key: $(new_uuid)" \
  --data "$(jq -n --argjson amount 1 --arg currency "$CURRENCY" '{amount: $amount, currency: $currency}')")"
assert_status 409 "$second_status" "payout-second" "$TMP_DIR/payout-second.json"
assert_code payout-second payout.already_requested
echo "ok  ikinci talep                  409 payout.already_requested"

# AC-5: admin listesi + paid kararı; bakiye kalıcı düşük kalır.
list_status="$(call payout-list "$SETTLEMENT/api/settlement/payouts?status=requested" \
  -H "Authorization: Bearer $ADMIN_TOKEN")"
assert_status 200 "$list_status" "payout-list" "$TMP_DIR/payout-list.json"
jq -e --arg id "$PAYOUT_ID" '.items | any(.id == $id)' "$TMP_DIR/payout-list.json" >/dev/null \
  || fail "payout-list: talep görünmüyor ($PAYOUT_ID)"
echo "ok  admin liste                   200 talep görünür"

paid_status="$(call payout-paid -X POST "$SETTLEMENT/api/settlement/payouts/$PAYOUT_ID/paid" \
  -H "Authorization: Bearer $ADMIN_TOKEN")"
assert_status 200 "$paid_status" "payout-paid" "$TMP_DIR/payout-paid.json"
[[ "$(jq -r '.status // empty' "$TMP_DIR/payout-paid.json")" == "paid" ]] \
  || fail "payout-paid: status paid değil: $(cat "$TMP_DIR/payout-paid.json")"
echo "ok  admin paid                    200 status=paid"

AFTER_PAID_STATUS="$(call vendor-summary-paid "$SETTLEMENT/api/settlement/me/summary" \
  -H "Authorization: Bearer $VENDOR_TOKEN")"
assert_status 200 "$AFTER_PAID_STATUS" "vendor-summary-paid" "$TMP_DIR/vendor-summary-paid.json"
AVAILABLE_AFTER_PAID="$(summary_value "$TMP_DIR/vendor-summary-paid.json" availableAmount)"
assert_amount_close "$AVAILABLE_AFTER_PAID" "$AVAILABLE_AFTER_REQUEST" "paid sonrası bakiye kalıcı"
echo "ok  paid sonrası bakiye           200 available=$AVAILABLE_AFTER_PAID (kalıcı)"

# AC-8: rol ayrımı + kimlik doğrulama.
customer_me_status="$(call customer-me "$SETTLEMENT/api/settlement/me/summary" \
  -H "Authorization: Bearer $CUSTOMER_TOKEN")"
assert_status 403 "$customer_me_status" "customer-me" "$TMP_DIR/customer-me.json"
assert_code customer-me auth.forbidden
echo "ok  customer /me                  403 auth.forbidden"

admin_me_status="$(call admin-me "$SETTLEMENT/api/settlement/me/summary" \
  -H "Authorization: Bearer $ADMIN_TOKEN")"
assert_status 403 "$admin_me_status" "admin-me" "$TMP_DIR/admin-me.json"
assert_code admin-me auth.forbidden
echo "ok  admin /me                     403 auth.forbidden"

unauth_me_status="$(call unauth-me "$SETTLEMENT/api/settlement/me/summary")"
assert_status 401 "$unauth_me_status" "unauth-me" "$TMP_DIR/unauth-me.json"
assert_code unauth-me auth.unauthenticated
echo "ok  token'sız                    401 auth.unauthenticated"

echo "SMOKE PASS"
