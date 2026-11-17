#!/usr/bin/env bash
# P6-A Booking smoke (token'lı). Compose "booking" + "keycloak" ayaktayken koşulur.
#
#   docker compose -f deploy/compose/compose.yaml --profile single up -d --build
#   scripts/keycloak-smoke.sh                      # realm + kullanıcılar + client secret hazır
#   KC_URL=https://10.200.0.2:8443 KC_ADMIN_PASSWORD=change_me \
#     CA_FILE=deploy/certs/ca.crt BASE_URL=http://localhost:5080 ./scripts/booking-smoke.sh
#
# P12-A: Keycloak çağrıları HTTPS + dev CA (`--cacert`); `-k` yok. CA_FILE varsayılanı
# <repo>/deploy/certs/ca.crt; eksikse net hata.
#
# Beklenen: token'sız 401 auth.unauthenticated → create 201 Confirmed → replay 200 (aynı id) →
#           çakışan aralık 409 availability.conflict → yabancı token GET/cancel 404 →
#           sahip cancel 200 Cancelled → sahip GET 200 Cancelled.
#
# Token: `kirala-smoke` password grant (D-P6-10). Client secret repoda yoktur; Keycloak admin
# API'sinden çalışma anında okunur (keycloak-smoke.sh deseni). P12-A'da token `iss`'i dış HTTPS
# adresidir (https://10.200.0.2:8443/realms/kirala); bu script iss'i iddia etmez
# (yalnız aud/roller Keycloak smoke'ta).
#
# NOT: docker sandbox'ta yok; bu betik lead tarafından desktop'ta koşulacak.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
BASE_URL="${BASE_URL:-http://localhost:5080}"
KC_URL="${KC_URL:-https://10.200.0.2:8443}"
CA_FILE="${CA_FILE:-$ROOT/deploy/certs/ca.crt}"
KC_REALM="${KC_REALM:-kirala}"
KC_CLIENT_ID="${KC_CLIENT_ID:-kirala-smoke}"
KC_ADMIN_USER="${KC_ADMIN_USER:-admin}"
KC_ADMIN_PASSWORD="${KC_ADMIN_PASSWORD:-admin}"
KC_USER="${KC_USER:-demo@kirala.test}"
KC_USER_PASSWORD="${KC_USER_PASSWORD:-kirala_dev}"
# Sahiplik 404 kanıtı için ikinci kullanıcı (customer rolü gerekmez; GET/iptal yalnız sahiplik ister).
KC_STRANGER="${KC_STRANGER:-support@kirala.test}"
KC_STRANGER_PASSWORD="${KC_STRANGER_PASSWORD:-$KC_USER_PASSWORD}"

KC_BASE="${KC_URL%/}"

# DE pazarındaki sabit seed ürün (CatalogSeed: "Kamera", 45.00 EUR).
ITEM_ID="${ITEM_ID:-11111111-1111-1111-1111-111111111101}"

command -v jq >/dev/null 2>&1 || { echo "FAIL: jq gerekli" >&2; exit 1; }

# P12-A (D-P12A-5): Keycloak HTTPS; dev CA zorunlu, `-k` yok.
if [[ ! -r "$CA_FILE" ]]; then
  echo "FAIL: CA dosyası okunamıyor: $CA_FILE" >&2
  echo "      CA_FILE ile dev CA'yı verin (örn. deploy/certs/ca.crt); -k/insecure kullanılmaz." >&2
  exit 1
fi

# Tüm Keycloak çağrıları aynı CA ile doğrulanır (P12-A); Booking çağrıları değişmez.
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

# Her koşuda yeni anahtar: tekrar koşu replay'e (200) düşüp yanlış kırmızı vermesin.
IDEMPOTENCY_KEY="${IDEMPOTENCY_KEY:-$(new_uuid)}"
CONFLICT_KEY="${CONFLICT_KEY:-$(new_uuid)}"

# Aralık gerçek "şimdi"nin geleceğinde olmalı (Booking period.in_past reddeder).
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
  local expected="$1" actual="$2" step="$3" body_file="${4:-}"
  [[ "$actual" == "$expected" ]] || fail "$step: beklenen HTTP $expected, gelen $actual (gövde: $(cat "$body_file" 2>/dev/null || true))"
}

assert_code() {
  local name="$1" expected="$2" actual
  actual="$(jq -r '.code // empty' "$TMP_DIR/$name.json")"
  [[ "$actual" == "$expected" ]] || fail "$name: code '$expected' değil: $(cat "$TMP_DIR/$name.json")"
}

# call <ad> <curl argümanları...> → HTTP durum kodunu yazar, gövdeyi $TMP_DIR/<ad>.json'a bırakır.
call() {
  local name="$1"
  shift
  curl -sS -o "$TMP_DIR/$name.json" -w '%{http_code}' "$@"
}

json_id() {
  jq -r '.id // empty' "$TMP_DIR/$1.json"
}

json_status() {
  jq -r '.status // empty' "$TMP_DIR/$1.json"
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
  local username="$1" password="$2" response token
  response="$(kc_curl -X POST "$KC_BASE/realms/$KC_REALM/protocol/openid-connect/token" \
    -H 'Content-Type: application/x-www-form-urlencoded' \
    --data-urlencode 'grant_type=password' \
    --data-urlencode "client_id=$KC_CLIENT_ID" \
    --data-urlencode "client_secret=$client_secret" \
    --data-urlencode "username=$username" \
    --data-urlencode "password=$password" \
    --data-urlencode 'scope=openid')"

  token="$(jq -r '.access_token // empty' <<<"$response")"
  [[ -n "$token" ]] || fail "token alınamadı ($username): $(jq -r '.error_description // .error // "yanıt yok"' <<<"$response" 2>/dev/null || true)"
  printf '%s' "$token"
}

TOKEN_A="$(get_token "$KC_USER" "$KC_USER_PASSWORD")"
TOKEN_B="$(get_token "$KC_STRANGER" "$KC_STRANGER_PASSWORD")"

health_status="$(curl -sS -o /dev/null -w '%{http_code}' "$BASE_URL/health")"
assert_status 200 "$health_status" "health"
echo "ok  health                         200"

# AC-1: token yok → 401 auth.unauthenticated + WWW-Authenticate: Bearer.
unauth_status="$(call unauthenticated -D "$TMP_DIR/unauthenticated.headers" -X POST "$BASE_URL/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $IDEMPOTENCY_KEY" \
  --data "$BODY")"
assert_status 401 "$unauth_status" "unauthenticated" "$TMP_DIR/unauthenticated.json"
assert_code unauthenticated auth.unauthenticated
grep -qi '^www-authenticate: Bearer' "$TMP_DIR/unauthenticated.headers" \
  || fail "unauthenticated: WWW-Authenticate: Bearer yok"
echo "ok  token'sız                    401 auth.unauthenticated + WWW-Authenticate"

create_status="$(call create -X POST "$BASE_URL/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Authorization: Bearer $TOKEN_A" \
  -H "Idempotency-Key: $IDEMPOTENCY_KEY" \
  --data "$BODY")"
assert_status 201 "$create_status" "create" "$TMP_DIR/create.json"

BOOKING_ID="$(json_id create)"
[[ -n "$BOOKING_ID" ]] || fail "create: yanıtta id yok"
[[ "$(json_status create)" == "Confirmed" ]] \
  || fail "create: status Confirmed değil: $(cat "$TMP_DIR/create.json")"
echo "ok  create                         201 id=$BOOKING_ID status=Confirmed"

replay_status="$(call replay -X POST "$BASE_URL/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Authorization: Bearer $TOKEN_A" \
  -H "Idempotency-Key: $IDEMPOTENCY_KEY" \
  --data "$BODY")"
assert_status 200 "$replay_status" "replay" "$TMP_DIR/replay.json"
[[ "$(json_id replay)" == "$BOOKING_ID" ]] \
  || fail "replay: id değişti ($(json_id replay) != $BOOKING_ID)"
echo "ok  replay                         200 aynı id"

conflict_status="$(call conflict -X POST "$BASE_URL/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Authorization: Bearer $TOKEN_A" \
  -H "Idempotency-Key: $CONFLICT_KEY" \
  --data "$BODY")"
assert_status 409 "$conflict_status" "conflict" "$TMP_DIR/conflict.json"
assert_code conflict availability.conflict
echo "ok  conflict                       409 availability.conflict"

# AC-6: başka müşterinin token'ı detayda/iptalde 404 (varlık sızdırmaz).
stranger_get_status="$(call stranger-get "$BASE_URL/api/bookings/$BOOKING_ID" \
  -H "Authorization: Bearer $TOKEN_B")"
assert_status 404 "$stranger_get_status" "stranger-get" "$TMP_DIR/stranger-get.json"
assert_code stranger-get booking.not_found
echo "ok  yabancı GET                    404 booking.not_found"

stranger_cancel_status="$(call stranger-cancel -X POST "$BASE_URL/api/bookings/$BOOKING_ID/cancel" \
  -H "Authorization: Bearer $TOKEN_B")"
assert_status 404 "$stranger_cancel_status" "stranger-cancel" "$TMP_DIR/stranger-cancel.json"
assert_code stranger-cancel booking.not_found
echo "ok  yabancı cancel                 404 booking.not_found"

cancel_status="$(call cancel -X POST "$BASE_URL/api/bookings/$BOOKING_ID/cancel" \
  -H "Authorization: Bearer $TOKEN_A")"
assert_status 200 "$cancel_status" "cancel" "$TMP_DIR/cancel.json"
[[ "$(json_status cancel)" == "Cancelled" ]] \
  || fail "cancel: status Cancelled değil: $(cat "$TMP_DIR/cancel.json")"
echo "ok  sahip cancel                   200 status=Cancelled"

get_status="$(call get "$BASE_URL/api/bookings/$BOOKING_ID" -H "Authorization: Bearer $TOKEN_A")"
assert_status 200 "$get_status" "get" "$TMP_DIR/get.json"
[[ "$(json_status get)" == "Cancelled" ]] \
  || fail "get: status Cancelled değil: $(cat "$TMP_DIR/get.json")"
echo "ok  sahip GET                      200 status=Cancelled"

echo "SMOKE PASS"
