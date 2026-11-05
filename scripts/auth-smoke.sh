#!/usr/bin/env bash
# P6-B — BFF oturumu uçtan uca smoke (gerçek Keycloak login formu).
#
# Kullanım (laptop dev; Keycloak desktop'ta):
#   WEB_URL=http://localhost:3000 BOOKING_URL=http://10.200.0.2:5082 \
#   KC_ADMIN_PASSWORD=change_me ./scripts/auth-smoke.sh
#
# Ortam değişkenleri:
#   WEB_URL              varsayılan http://localhost:3000
#   BOOKING_URL          varsayılan http://localhost:5082
#   KC_URL               varsayılan http://10.200.0.2:8081
#   KC_ADMIN_USER        varsayılan admin
#   KC_ADMIN_PASSWORD    varsayılan admin (canlıda env ile geçin)
#   KC_USER              varsayılan demo@kirala.test
#   KC_USER_PASSWORD     varsayılan kirala_dev
#   KC_STRANGER          varsayılan support@kirala.test
#   KC_STRANGER_PASSWORD varsayılan KC_USER_PASSWORD
#
# Kapsam: AC-10…AC-16. Adımlar:
#   1) `kirala-smoke` secret'ı admin API'den okunur; direct grant ile token.
#   2) Booking: token'sız 401, token'lı 201, başka sub 404.
#   3) BFF login: 302 + S256 + state/nonce/PKCE çerezleri + returnTo sınırları.
#      Bozuk state → 400; bozuk kod → 401.
#      Keycloak login formu ayrıştırılır, kullanıcı/parola POST edilir, callback
#      oturum çerezlerini yazar; gövdede token yoktur.
#   4) BFF proxy: 201/401/403; access çerezi bozukken refresh ile 201; refresh
#      başarısızsa 401 + çerez silme.
#   5) Logout: 302 + end_session + çerez silme.
#
# Sır politikası: token'lar ekrana yazılmaz; yalnız çerez varlığı/durum kodu
# doğrulanır. `kirala-smoke` secret'ı repoda yoktur, çalışma anında okunur.
set -euo pipefail

WEB_URL="${WEB_URL:-http://localhost:3000}"
BOOKING_URL="${BOOKING_URL:-http://localhost:5082}"
KC_URL="${KC_URL:-http://10.200.0.2:8081}"
KC_REALM="${KC_REALM:-kirala}"
KC_CLIENT_ID="${KC_CLIENT_ID:-kirala-smoke}"
KC_ADMIN_USER="${KC_ADMIN_USER:-admin}"
KC_ADMIN_PASSWORD="${KC_ADMIN_PASSWORD:-admin}"
KC_USER="${KC_USER:-demo@kirala.test}"
KC_USER_PASSWORD="${KC_USER_PASSWORD:-kirala_dev}"
KC_STRANGER="${KC_STRANGER:-support@kirala.test}"
KC_STRANGER_PASSWORD="${KC_STRANGER_PASSWORD:-$KC_USER_PASSWORD}"

WEB_BASE="${WEB_URL%/}"
BOOKING_BASE="${BOOKING_URL%/}"
KC_BASE="${KC_URL%/}"

# DE pazarındaki seed ürünlerden biri; her koşuda farklı ürün + farklı gün/saat
# seçilir ki art arda koşular önceki rezervasyonlarla çakışmasın (availability.conflict).
DE_ITEM_IDS=(
  11111111-1111-1111-1111-111111111101
  11111111-1111-1111-1111-111111111102
  11111111-1111-1111-1111-111111111103
  11111111-1111-1111-1111-111111111104
  11111111-1111-1111-1111-111111111105
  11111111-1111-1111-1111-111111111106
  11111111-1111-1111-1111-111111111107
  11111111-1111-1111-1111-111111111108
  11111111-1111-1111-1111-111111111109
)
if [[ -n "${ITEM_ID:-}" ]]; then
  SMOKE_ITEM_ID="$ITEM_ID"
else
  SMOKE_ITEM_ID="${DE_ITEM_IDS[$((RANDOM % ${#DE_ITEM_IDS[@]}))]}"
fi

for bin in curl jq python3; do
  command -v "$bin" >/dev/null 2>&1 || { echo "FAIL: $bin gerekli" >&2; exit 1; }
done

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

ok()  { printf 'ok  %s\n' "$*"; }
fail() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }

assert_status() {
  local expected="$1" actual="$2" step="$3" body="${4:-}"
  [[ "$actual" == "$expected" ]] \
    || fail "$step: beklenen HTTP $expected, gelen $actual${body:+ (gövde: $(cat "$body" 2>/dev/null || true))}"
}

assert_code() {
  local file="$1" expected="$2" step="$3" actual
  actual="$(jq -r '.code // empty' "$file" 2>/dev/null || true)"
  [[ "$actual" == "$expected" ]] \
    || fail "$step: code '$expected' değil: $(cat "$file" 2>/dev/null || true)"
}

assert_bff_problem() {
  local file="$1" code="$2" step="$3" actual_code actual_type
  actual_code="$(jq -r '.code // empty' "$file" 2>/dev/null || true)"
  actual_type="$(jq -r '.type // empty' "$file" 2>/dev/null || true)"
  [[ "$actual_code" == "$code" ]] \
    || fail "$step: code '$code' değil: $(cat "$file" 2>/dev/null || true)"
  [[ "$actual_type" == "https://kirala.dev/problems/$code" ]] \
    || fail "$step: BFF problem türü beklenmiyor: '$actual_type' (BFF guard'ı devrede değil?)"
}

new_uuid() {
  if command -v uuidgen >/dev/null 2>&1; then
    uuidgen | tr 'A-Z' 'a-z'
  else
    cat /proc/sys/kernel/random/uuid
  fi
}

header_value() {
  local file="$1" name="$2"
  grep -i "^${name}:" "$file" 2>/dev/null | head -1 \
    | sed -e 's/^[^:]*:[[:space:]]*//' -e 's/\r$//' || true
}

cookie_value() {
  local jar="$1" name="$2"
  awk -v n="$name" \
    '($0 ~ /^#HttpOnly_/ || $0 !~ /^#/) && $6 == n { value = $7 } END { print value }' \
    "$jar"
}

has_httponly_cookie() {
  local jar="$1" name="$2"
  grep -q "^#HttpOnly_.*[[:space:]]${name}[[:space:]]" "$jar"
}

add_cookie() {
  local jar="$1" name="$2" value="$3"
  local host
  host="$(printf '%s' "$WEB_BASE" | sed -E 's#^https?://##; s#[:/].*$##')"
  printf '%s\tFALSE\t/\tFALSE\t0\t%s\t%s\n' "$host" "$name" "$value" >> "$jar"
}

set_cookie_value() {
  local jar="$1" name="$2" value="$3"
  awk -v n="$name" -v v="$value" 'BEGIN { FS = OFS = "\t" } {
    if (($0 ~ /^#HttpOnly_/ || $0 !~ /^#/) && $6 == n) { $7 = v }
    print
  }' "$jar" > "$jar.new"
  mv "$jar.new" "$jar"
}

remove_cookie() {
  local jar="$1" name="$2"
  awk -v n="$name" '($0 !~ /^#/ || $0 ~ /^#HttpOnly_/) { if ($6 == n) next } { print }' \
    "$jar" > "$jar.new"
  mv "$jar.new" "$jar"
}

b64url_decode() {
  local data="$1"
  data="${data//-/+}"
  data="${data//_//}"
  case $(( ${#data} % 4 )) in
    2) data+="==" ;;
    3) data+="=" ;;
  esac
  printf '%s' "$data" | base64 -d
}

call() {
  local name="$1"
  shift
  curl -sS -o "$TMP_DIR/$name.json" -w '%{http_code}' "$@"
}

# --- Zaman aralıkları: gelecekte, çakışmayan üç ayrı gün ---
DAY_OFFSET=$(( (RANDOM % 15) + 3 ))
HOUR=$(( (RANDOM % 10) + 8 ))
MINUTE=$(( RANDOM % 60 ))
SLOT="$(printf '%02d:%02d:00' "$HOUR" "$MINUTE")"
SLOT_END="$(printf '%02d:%02d:00' "$((HOUR + 2))" "$MINUTE")"
day_at() { date -u -d "+$1 days $2" +%Y-%m-%dT%H:%M:%SZ; }

DIRECT_START="$(day_at "$DAY_OFFSET" "$SLOT")"
DIRECT_END="$(day_at "$DAY_OFFSET" "$SLOT_END")"
BFF_START="$(day_at "$((DAY_OFFSET + 20))" "$SLOT")"
BFF_END="$(day_at "$((DAY_OFFSET + 20))" "$SLOT_END")"
CSRF_START="$(day_at "$((DAY_OFFSET + 30))" "$SLOT")"
CSRF_END="$(day_at "$((DAY_OFFSET + 30))" "$SLOT_END")"
REFRESH_START="$(day_at "$((DAY_OFFSET + 40))" "$SLOT")"
REFRESH_END="$(day_at "$((DAY_OFFSET + 40))" "$SLOT_END")"

DIRECT_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$DIRECT_START" "$DIRECT_END")"
BFF_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$BFF_START" "$BFF_END")"
CSRF_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$CSRF_START" "$CSRF_END")"
REFRESH_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$REFRESH_START" "$REFRESH_END")"

# --- 1) Keycloak: admin token + kirala-smoke secret (repoda sır yok) ---
admin_token="$(curl -sS -X POST "$KC_BASE/realms/master/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=password' \
  --data-urlencode 'client_id=admin-cli' \
  --data-urlencode "username=$KC_ADMIN_USER" \
  --data-urlencode "password=$KC_ADMIN_PASSWORD" | jq -r '.access_token // empty')"
[[ -n "$admin_token" ]] || fail "Keycloak admin token alınamadı ($KC_BASE, kullanıcı: $KC_ADMIN_USER)"
ok "Keycloak admin token"

client_uuid="$(curl -sS -H "Authorization: Bearer $admin_token" \
  "$KC_BASE/admin/realms/$KC_REALM/clients?clientId=$KC_CLIENT_ID" | jq -r '.[0].id // empty')"
[[ -n "$client_uuid" ]] || fail "Keycloak istemcisi bulunamadı: $KC_CLIENT_ID (önce keycloak-smoke.sh)"
client_secret="$(curl -sS -H "Authorization: Bearer $admin_token" \
  "$KC_BASE/admin/realms/$KC_REALM/clients/$client_uuid/client-secret" | jq -r '.value // empty')"
if [[ -z "$client_secret" ]]; then
  client_secret="$(curl -sS -X POST -H "Authorization: Bearer $admin_token" \
    "$KC_BASE/admin/realms/$KC_REALM/clients/$client_uuid/client-secret" | jq -r '.value // empty')"
fi
[[ -n "$client_secret" ]] || fail "kirala-smoke client secret okunamadı"
ok "kirala-smoke secret (admin API)"

get_token() {
  local username="$1" password="$2" response token
  response="$(curl -sS -X POST "$KC_BASE/realms/$KC_REALM/protocol/openid-connect/token" \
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
ok "direct grant: $KC_USER + $KC_STRANGER"

# --- 2) Booking doğrudan: 401 / 201 / yabancı 404 ---
DIRECT_KEY="$(new_uuid)"

booking_health="$(curl -sS -o /dev/null -w '%{http_code}' "$BOOKING_BASE/health")"
assert_status 200 "$booking_health" "booking health"
ok "booking health                    200"

direct_unauth="$(call direct-unauth -X POST "$BOOKING_BASE/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $DIRECT_KEY" \
  --data "$DIRECT_BODY")"
assert_status 401 "$direct_unauth" "booking token'sız" "$TMP_DIR/direct-unauth.json"
assert_code "$TMP_DIR/direct-unauth.json" "auth.unauthenticated" "booking token'sız"
ok "booking token'sız                 401 auth.unauthenticated"

direct_create="$(call direct-create -X POST "$BOOKING_BASE/api/bookings" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Authorization: Bearer $TOKEN_A" \
  -H "Idempotency-Key: $DIRECT_KEY" \
  --data "$DIRECT_BODY")"
assert_status 201 "$direct_create" "booking create" "$TMP_DIR/direct-create.json"
DIRECT_ID="$(jq -r '.id // empty' "$TMP_DIR/direct-create.json")"
[[ -n "$DIRECT_ID" ]] || fail "booking create: id yok"
[[ "$(jq -r '.status // empty' "$TMP_DIR/direct-create.json")" == "Confirmed" ]] \
  || fail "booking create: status Confirmed değil"
ok "booking create                    201 Confirmed"

stranger_get="$(call direct-stranger -X GET "$BOOKING_BASE/api/bookings/$DIRECT_ID" \
  -H "Authorization: Bearer $TOKEN_B")"
assert_status 404 "$stranger_get" "booking yabancı GET" "$TMP_DIR/direct-stranger.json"
assert_code "$TMP_DIR/direct-stranger.json" "booking.not_found" "booking yabancı GET"
ok "booking yabancı GET               404 booking.not_found"

# --- 3) BFF login: AC-10 ---
JAR="$TMP_DIR/jar"
: > "$JAR"
LOGIN_HEADERS="$TMP_DIR/login.headers"

login_status="$(curl -sS -c "$JAR" -b "$JAR" -D "$LOGIN_HEADERS" \
  -o "$TMP_DIR/login.body" -w '%{http_code}' \
  "$WEB_BASE/api/auth/login?returnTo=/en/items/$SMOKE_ITEM_ID")"
assert_status 302 "$login_status" "BFF login" "$TMP_DIR/login.body"

location="$(header_value "$LOGIN_HEADERS" location)"
[[ "$location" == "$KC_BASE"* ]] || fail "BFF login: authorize adresi KC_URL değil: $location"
grep -q 'response_type=code' <<<"$location" || fail "BFF login: response_type=code yok"
grep -q 'code_challenge=' <<<"$location" || fail "BFF login: code_challenge yok"
grep -q 'code_challenge_method=S256' <<<"$location" || fail "BFF login: code_challenge_method=S256 yok"

STATE="$(cookie_value "$JAR" kirala.state)"
NONCE="$(cookie_value "$JAR" kirala.nonce)"
VERIFIER="$(cookie_value "$JAR" kirala.verifier)"
[[ -n "$STATE" && -n "$NONCE" && -n "$VERIFIER" ]] || fail "BFF login: state/nonce/verifier çerezi yok"
grep -qF "state=$STATE" <<<"$location" || fail "BFF login: state parametresi çerezle eşleşmiyor"
grep -qF "nonce=$NONCE" <<<"$location" || fail "BFF login: nonce parametresi çerezle eşleşmiyor"
for cookie in kirala.state kirala.nonce kirala.verifier; do
  has_httponly_cookie "$JAR" "$cookie" || fail "BFF login: $cookie httpOnly değil"
done
grep -qi '^set-cookie: kirala.state=.*Max-Age=600' "$LOGIN_HEADERS" \
  || fail "BFF login: state çerezi Max-Age=600 değil"
grep -qi '^set-cookie: kirala.state=.*HttpOnly' "$LOGIN_HEADERS" \
  || fail "BFF login: state çerezi HttpOnly değil"
ok "BFF login                         302 + S256 + state/nonce/verifier (httpOnly, 600s)"

# AC-10 returnTo sınırları: geçerli yol korunur; dış/çift-slash reddedilir.
check_return_to() {
  local value="$1" expected="$2" jar="$TMP_DIR/rt-jar" state encoded decoded
  : > "$jar"
  curl -sS -c "$jar" -b "$jar" -o /dev/null \
    --get --data-urlencode "returnTo=$value" "$WEB_BASE/api/auth/login"
  state="$(cookie_value "$jar" kirala.state)"
  encoded="${state#*.}"
  decoded="$(printf '%s' "$encoded" | b64url_decode)"
  [[ "$decoded" == "$expected" ]] \
    || fail "returnTo '$value' → '$decoded' (beklenen '$expected')"
}

check_return_to "/en/items/$SMOKE_ITEM_ID" "/en/items/$SMOKE_ITEM_ID"
check_return_to "//evil.com" "/"
check_return_to "http://evil.com" "/"
check_return_to "/%2F%2Fevil.com" "/"
ok "returnTo sınırları               yerel yol korunur, // ve dış URL reddedilir"

# AC-11: state uyuşmazlığı → 400 auth.state_mismatch.
BAD_STATE_JAR="$TMP_DIR/bad-state-jar"
: > "$BAD_STATE_JAR"
curl -sS -c "$BAD_STATE_JAR" -b "$BAD_STATE_JAR" -o /dev/null "$WEB_BASE/api/auth/login"
bad_state_status="$(curl -sS -c "$BAD_STATE_JAR" -b "$BAD_STATE_JAR" \
  -o "$TMP_DIR/bad-state.json" -w '%{http_code}' \
  "$WEB_BASE/api/auth/callback?code=bogus&state=wrong")"
assert_status 400 "$bad_state_status" "BFF callback bozuk state" "$TMP_DIR/bad-state.json"
assert_code "$TMP_DIR/bad-state.json" "auth.state_mismatch" "BFF callback bozuk state"
ok "BFF callback bozuk state          400 auth.state_mismatch"

# AC-11: state doğru ama kod geçersiz → token exchange 401 auth.login_failed.
BAD_CODE_JAR="$TMP_DIR/bad-code-jar"
: > "$BAD_CODE_JAR"
curl -sS -c "$BAD_CODE_JAR" -b "$BAD_CODE_JAR" -o /dev/null "$WEB_BASE/api/auth/login"
BAD_CODE_STATE="$(cookie_value "$BAD_CODE_JAR" kirala.state)"
bad_code_status="$(curl -sS -c "$BAD_CODE_JAR" -b "$BAD_CODE_JAR" \
  -o "$TMP_DIR/bad-code.json" -w '%{http_code}' \
  "$WEB_BASE/api/auth/callback?code=bogus&state=$BAD_CODE_STATE")"
assert_status 401 "$bad_code_status" "BFF callback bozuk kod" "$TMP_DIR/bad-code.json"
assert_code "$TMP_DIR/bad-code.json" "auth.login_failed" "BFF callback bozuk kod"
ok "BFF callback bozuk kod           401 auth.login_failed"

# --- 3b) Gerçek Keycloak login formu → callback → oturum çerezi (AC-11/12) ---
LOGIN_PAGE="$TMP_DIR/login.html"
page_status="$(curl -sS -c "$JAR" -b "$JAR" -o "$LOGIN_PAGE" -w '%{http_code}' "$location")"
assert_status 200 "$page_status" "Keycloak login sayfası"
if ! ACTION="$(python3 - "$LOGIN_PAGE" <<'PY'
import html
import re
import sys

page = open(sys.argv[1], encoding="utf-8", errors="replace").read()
form = re.search(r'<form\b[^>]*id="kc-form-login"[^>]*>', page, re.I | re.S)
if form is None:
    form = re.search(r'<form\b[^>]*action="[^"]+"[^>]*>', page, re.I | re.S)
if form is None:
    sys.exit(1)
action = re.search(r'action="([^"]*)"', form.group(0), re.I | re.S)
if action is None:
    sys.exit(1)
print(html.unescape(action.group(1)))
PY
)"; then
  fail "Keycloak login formu ayrıştırılamadı (kc-form-login/action)"
fi
[[ -n "$ACTION" ]] || fail "Keycloak login formu: action boş"

# Form action iç host'a işaret etse bile taşıma KC_URL üzerinden yapılır (D-P6-6).
ACTION_PATH="${ACTION#*://}"
if [[ "$ACTION_PATH" != "$ACTION" ]]; then
  ACTION_PATH="/${ACTION_PATH#*/}"
fi
if [[ "$ACTION_PATH" != /* ]]; then
  ACTION_PATH="/$ACTION_PATH"
fi
ACTION_URL="$KC_BASE$ACTION_PATH"
ok "Keycloak login formu             action ayrıştırıldı"

POST_HEADERS="$TMP_DIR/keycloak-post.headers"
post_status="$(curl -sS -c "$JAR" -b "$JAR" -D "$POST_HEADERS" \
  -o "$TMP_DIR/keycloak-post.body" -w '%{http_code}' \
  --data-urlencode "username=$KC_USER" \
  --data-urlencode "password=$KC_USER_PASSWORD" \
  --data-urlencode "credentialId=" \
  "$ACTION_URL")"
assert_status 302 "$post_status" "Keycloak login POST" "$TMP_DIR/keycloak-post.body"
CALLBACK_URL="$(header_value "$POST_HEADERS" location)"
[[ "$CALLBACK_URL" == "$WEB_BASE/api/auth/callback"* ]] \
  || fail "Keycloak login POST: callback adresi beklenmiyor: $CALLBACK_URL"
ok "Keycloak login POST               302 → BFF callback"

CALLBACK_HEADERS="$TMP_DIR/callback.headers"
callback_status="$(curl -sS -c "$JAR" -b "$JAR" -D "$CALLBACK_HEADERS" \
  -o "$TMP_DIR/callback.body" -w '%{http_code}' "$CALLBACK_URL")"
assert_status 302 "$callback_status" "BFF callback" "$TMP_DIR/callback.body"
CALLBACK_LOCATION="$(header_value "$CALLBACK_HEADERS" location)"
[[ "$CALLBACK_LOCATION" == "$WEB_BASE/en/items/$SMOKE_ITEM_ID" ]] \
  || fail "BFF callback: returnTo yönlendirmesi beklenmiyor: $CALLBACK_LOCATION"

# AC-12: token'lar httpOnly çerezde; callback gövdesinde token yok.
for cookie in kirala.at kirala.rt kirala.id; do
  [[ -n "$(cookie_value "$JAR" "$cookie")" ]] || fail "BFF callback: $cookie çerezi yok"
  has_httponly_cookie "$JAR" "$cookie" || fail "BFF callback: $cookie httpOnly değil"
  grep -qi "^set-cookie: $cookie=.*HttpOnly" "$CALLBACK_HEADERS" \
    || fail "BFF callback: $cookie Set-Cookie HttpOnly değil"
done
[[ -s "$TMP_DIR/callback.body" ]] && fail "BFF callback: yanıt gövdesi boş değil"
if grep -qiE 'access_token|refresh_token|id_token' "$TMP_DIR/callback.body" 2>/dev/null; then
  fail "BFF callback: gövdede token alanı var"
fi
for cookie in kirala.state kirala.nonce kirala.verifier; do
  [[ -z "$(cookie_value "$JAR" "$cookie")" ]] || fail "BFF callback: $cookie silinmedi"
  grep -qi "^set-cookie: $cookie=;.*Max-Age=0" "$CALLBACK_HEADERS" \
    || fail "BFF callback: $cookie silme başlığı yok"
done
ok "BFF callback                      302 returnTo + httpOnly at/rt/id, token gövdesiz"

# Item detayı DE pazarındaki seed ürünü gösterir; pazar çerezi gerçek UI'daki
# MarketSwitcher ile aynı biçimde eklenir (X-Market alt alan adı yokken).
add_cookie "$JAR" market DE
ITEM_STATUS="$(curl -sS -c "$JAR" -b "$JAR" -o "$TMP_DIR/item.html" -w '%{http_code}' \
  "$WEB_BASE/en/items/$SMOKE_ITEM_ID")"
assert_status 200 "$ITEM_STATUS" "oturumlu item sayfası"
grep -q "data-item-id=\"$SMOKE_ITEM_ID\"" "$TMP_DIR/item.html" \
  || fail "oturumlu item sayfası: beklenen ürün içeriği yok"
ok "oturumlu item sayfası            200"

# --- 4) BFF proxy: AC-13 ---
BFF_KEY="$(new_uuid)"
bff_create_status="$(call bff-create -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $BFF_KEY" \
  -b "$JAR" -c "$JAR" \
  --data "$BFF_BODY")"
assert_status 201 "$bff_create_status" "BFF create" "$TMP_DIR/bff-create.json"
BFF_ID="$(jq -r '.id // empty' "$TMP_DIR/bff-create.json")"
[[ -n "$BFF_ID" ]] || fail "BFF create: id yok"
[[ "$(jq -r '.status // empty' "$TMP_DIR/bff-create.json")" == "Confirmed" ]] \
  || fail "BFF create: status Confirmed değil"
ok "BFF create                        201 Confirmed"

bff_get_status="$(call bff-get -b "$JAR" -c "$JAR" "$WEB_BASE/api/bookings/$BFF_ID")"
assert_status 200 "$bff_get_status" "BFF get" "$TMP_DIR/bff-get.json"
[[ "$(jq -r '.id // empty' "$TMP_DIR/bff-get.json")" == "$BFF_ID" ]] \
  || fail "BFF get: id eşleşmiyor"
ok "BFF get                           200 aynı id"

bff_cancel_status="$(call bff-cancel -X POST -H "Origin: $WEB_BASE" \
  -b "$JAR" -c "$JAR" "$WEB_BASE/api/bookings/$BFF_ID/cancel")"
assert_status 200 "$bff_cancel_status" "BFF cancel" "$TMP_DIR/bff-cancel.json"
[[ "$(jq -r '.status // empty' "$TMP_DIR/bff-cancel.json")" == "Cancelled" ]] \
  || fail "BFF cancel: status Cancelled değil"
ok "BFF cancel                        200 Cancelled"

# AC-13: oturum çerezi yok → 401 (yarıda kalmaz).
EMPTY_JAR="$TMP_DIR/empty-jar"
: > "$EMPTY_JAR"
empty_status="$(call bff-empty -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" \
  -b "$EMPTY_JAR" -c "$EMPTY_JAR" \
  --data "$BFF_BODY")"
assert_status 401 "$empty_status" "BFF oturumsuz" "$TMP_DIR/bff-empty.json"
assert_bff_problem "$TMP_DIR/bff-empty.json" "auth.unauthenticated" "BFF oturumsuz"
ok "BFF oturumsuz                     401 auth.unauthenticated"

# AC-16: Origin uyuşmazlığı → 403 auth.csrf.
csrf_status="$(call bff-csrf -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: https://evil.test" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" \
  -b "$JAR" -c "$JAR" \
  --data "$CSRF_BODY")"
assert_status 403 "$csrf_status" "BFF CSRF" "$TMP_DIR/bff-csrf.json"
assert_code "$TMP_DIR/bff-csrf.json" "auth.csrf" "BFF CSRF"
ok "BFF CSRF                          403 auth.csrf"

# AC-14: access çerezi yok + refresh yok → 401.
NO_ACCESS_JAR="$TMP_DIR/no-access-jar"
cp "$JAR" "$NO_ACCESS_JAR"
remove_cookie "$NO_ACCESS_JAR" kirala.at
remove_cookie "$NO_ACCESS_JAR" kirala.rt
no_access_status="$(call bff-no-access -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" \
  -b "$NO_ACCESS_JAR" -c "$NO_ACCESS_JAR" \
  --data "$BFF_BODY")"
assert_status 401 "$no_access_status" "BFF access çerezi yok" "$TMP_DIR/bff-no-access.json"
assert_bff_problem "$TMP_DIR/bff-no-access.json" "auth.unauthenticated" "BFF access çerezi yok"
ok "BFF access çerezi yok             401 auth.unauthenticated"

# AC-14: access çerezi geçersiz + refresh geçerli → bir kez refresh → 201.
REFRESH_JAR="$TMP_DIR/refresh-jar"
cp "$JAR" "$REFRESH_JAR"
set_cookie_value "$REFRESH_JAR" kirala.at "invalid.jwt.token"
refresh_status="$(call bff-refresh -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" \
  -b "$REFRESH_JAR" -c "$REFRESH_JAR" \
  --data "$REFRESH_BODY")"
assert_status 201 "$refresh_status" "BFF refresh" "$TMP_DIR/bff-refresh.json"
NEW_ACCESS="$(cookie_value "$REFRESH_JAR" kirala.at)"
[[ -n "$NEW_ACCESS" && "$NEW_ACCESS" != "invalid.jwt.token" ]] \
  || fail "BFF refresh: access çerezi yenilenmedi"
ok "BFF refresh (geçerli rt)          201 + yeni access çerezi"

# AC-14: refresh başarısız → çerezler silinir + 401.
BAD_REFRESH_JAR="$TMP_DIR/bad-refresh-jar"
cp "$JAR" "$BAD_REFRESH_JAR"
set_cookie_value "$BAD_REFRESH_JAR" kirala.at "invalid.jwt.token"
set_cookie_value "$BAD_REFRESH_JAR" kirala.rt "invalid.refresh.token"
BAD_REFRESH_HEADERS="$TMP_DIR/bad-refresh.headers"
bad_refresh_status="$(curl -sS -b "$BAD_REFRESH_JAR" -c "$BAD_REFRESH_JAR" \
  -D "$BAD_REFRESH_HEADERS" -o "$TMP_DIR/bff-bad-refresh.json" -w '%{http_code}' \
  -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" \
  --data "$REFRESH_BODY")"
assert_status 401 "$bad_refresh_status" "BFF refresh başarısız" "$TMP_DIR/bff-bad-refresh.json"
BAD_REFRESH_CODE="$(jq -r '.code // empty' "$TMP_DIR/bff-bad-refresh.json")"
case "$BAD_REFRESH_CODE" in
  auth.invalid_token|auth.unauthenticated) ;;
  *) fail "BFF refresh başarısız: beklenmeyen problem kodu: '$BAD_REFRESH_CODE'" ;;
esac
for cookie in kirala.at kirala.rt kirala.id; do
  grep -qi "^set-cookie: $cookie=;.*Max-Age=0" "$BAD_REFRESH_HEADERS" \
    || fail "BFF refresh başarısız: $cookie silme başlığı yok"
done
ok "BFF refresh (geçersiz rt)         401 + çerezler silindi"

# --- 5) Logout (AC-15) ---
LOGOUT_HEADERS="$TMP_DIR/logout.headers"
logout_status="$(curl -sS -b "$JAR" -c "$JAR" -D "$LOGOUT_HEADERS" \
  -o /dev/null -w '%{http_code}' -X POST \
  -H "Origin: $WEB_BASE" "$WEB_BASE/api/auth/logout")"
assert_status 302 "$logout_status" "BFF logout"
LOGOUT_LOCATION="$(header_value "$LOGOUT_HEADERS" location)"
[[ "$LOGOUT_LOCATION" == "$KC_BASE"* ]] \
  || fail "BFF logout: end_session adresi beklenmiyor: $LOGOUT_LOCATION"
grep -q 'id_token_hint=' <<<"$LOGOUT_LOCATION" || fail "BFF logout: id_token_hint yok"
grep -q 'post_logout_redirect_uri=' <<<"$LOGOUT_LOCATION" \
  || fail "BFF logout: post_logout_redirect_uri yok"
for cookie in kirala.at kirala.rt kirala.id; do
  [[ -z "$(cookie_value "$JAR" "$cookie")" ]] || fail "BFF logout: $cookie silinmedi"
  grep -qi "^set-cookie: $cookie=;.*Max-Age=0" "$LOGOUT_HEADERS" \
    || fail "BFF logout: $cookie silme başlığı yok"
done
ok "BFF logout                        302 end_session (id_token_hint) + çerezler silindi"

printf '\nSMOKE PASS — AC-10…AC-16\n'
