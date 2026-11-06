#!/usr/bin/env bash
# P6-B — BFF oturumu uçtan uca smoke (gerçek Keycloak login formu).
#
# Kullanım (laptop dev; Keycloak + edge desktop'ta, HTTPS + dev CA):
#   WEB_URL=https://10.200.0.2 BOOKING_URL=http://10.200.0.2:5082 \
#   KC_ADMIN_PASSWORD=change_me CA_FILE=deploy/certs/ca.crt ./scripts/auth-smoke.sh
#
# Ortam değişkenleri:
#   WEB_URL              varsayılan https://10.200.0.2 (P12-B edge TLS; port yok)
#   WEB_HTTP_URL         varsayılan http://10.200.0.2:8080 (P12-B http→https 301 testi)
#   BOOKING_URL          varsayılan http://localhost:5082
#   KC_URL               varsayılan https://10.200.0.2:8443 (P12-A)
#   CA_FILE              varsayılan <repo>/deploy/certs/ca.crt; zorunlu, Keycloak **ve web**
#                        çağrıları --cacert ile doğrulanır (`-k` yasak); BFF iç çağrıları değişmez
#   KC_ADMIN_USER        varsayılan admin
#   KC_ADMIN_PASSWORD    varsayılan admin (canlıda env ile geçin)
#   KC_USER              varsayılan demo@kirala.test
#   KC_USER_PASSWORD     varsayılan kirala_dev
#   KC_STRANGER          varsayılan support@kirala.test
#   KC_STRANGER_PASSWORD varsayılan KC_USER_PASSWORD
#
# Kapsam: AC-10…AC-16 + P11/AC-1…AC-5 + P12-B/AC-2/AC-3. Adımlar:
#   1) `kirala-smoke` secret'ı admin API'den okunur; direct grant ile token.
#      P11/AC-1: realm token/oturum ayarları; P11/AC-3: refresh rotasyonu + reuse iptali.
#   2) Booking: token'sız 401, token'lı 201, başka sub 404.
#      P12-B/AC-2: http:8080 → 301 https; http /healthz 200.
#   3) BFF login: 302 + S256 + state/nonce/PKCE çerezleri + returnTo sınırları.
#      Bozuk state → 400; bozuk kod → 401.
#      Keycloak login formu ayrıştırılır, kullanıcı/parola POST edilir, callback
#      oturum çerezlerini yazar; gövdede token yoktur. P11/AC-2: exp-iat=300.
#      P12-B/AC-3: https origin + oturum çerezlerinde Secure/HttpOnly/SameSite=Lax.
#   4) BFF proxy: 201/401/403; access çerezi bozukken refresh ile 201; refresh
#      başarısızsa 401 + çerez silme.
#      P11/AC-5: iki paralel istek tek refresh grant'i paylaşır.
#      P11/AC-4: logout öncesi güncel rt yakalanır; logout sonrası refresh 400.
#   5) Logout: 302 + end_session + çerez silme.
#
# Sır politikası: token'lar ekrana yazılmaz; yalnız çerez varlığı/durum kodu
# doğrulanır. `kirala-smoke` secret'ı repoda yoktur, çalışma anında okunur.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WEB_URL="${WEB_URL:-https://10.200.0.2}"
WEB_HTTP_URL="${WEB_HTTP_URL:-http://10.200.0.2:8080}"
BOOKING_URL="${BOOKING_URL:-http://localhost:5082}"
KC_URL="${KC_URL:-https://10.200.0.2:8443}"
CA_FILE="${CA_FILE:-$ROOT/deploy/certs/ca.crt}"
KC_REALM="${KC_REALM:-kirala}"
KC_CLIENT_ID="${KC_CLIENT_ID:-kirala-smoke}"
KC_ADMIN_USER="${KC_ADMIN_USER:-admin}"
KC_ADMIN_PASSWORD="${KC_ADMIN_PASSWORD:-admin}"
KC_USER="${KC_USER:-demo@kirala.test}"
KC_USER_PASSWORD="${KC_USER_PASSWORD:-kirala_dev}"
KC_STRANGER="${KC_STRANGER:-support@kirala.test}"
KC_STRANGER_PASSWORD="${KC_STRANGER_PASSWORD:-$KC_USER_PASSWORD}"

# P12-A (D-P12A-5): Keycloak HTTPS; dev CA zorunlu, `-k` yasak.
if [[ ! -r "$CA_FILE" ]]; then
  echo "FAIL: CA dosyası okunamıyor: $CA_FILE" >&2
  echo "      CA_FILE ile dev CA'yı verin (örn. deploy/certs/ca.crt); -k/insecure kullanılmaz." >&2
  exit 1
fi

# Tüm Keycloak çağrıları aynı CA ile doğrulanır (P12-A); P12-B'de web çağrıları da.
kc_curl() {
  curl -sS --cacert "$CA_FILE" "$@"
}

# P12-B (D-P12B-5): edge https; web çağrıları da dev CA ile doğrulanır (`-k` yok).
web_curl() {
  curl -sS --cacert "$CA_FILE" "$@"
}

WEB_BASE="${WEB_URL%/}"
WEB_HTTP_BASE="${WEB_HTTP_URL%/}"
BOOKING_BASE="${BOOKING_URL%/}"
KC_BASE="${KC_URL%/}"

# P12-B sınır değeri: WEB_URL http iken (AUTH_URL https) `Secure` çerez tarayıcıda
# gönderilmez. Sessiz geçme: net uyarı; https'te Secure zorunlu olarak doğrulanır.
WEB_IS_HTTPS=0
if [[ "$WEB_BASE" == https://* ]]; then
  WEB_IS_HTTPS=1
fi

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

# P11/AC-2: access token payload'ından exp-iat = 300 (±1 sn) doğrular.
# Token değeri hiçbir çıktıya yazılmaz; yalnız süre farkı raporlanır.
assert_access_lifespan() {
  local token="$1" step="$2" payload iat exp delta
  payload="$(b64url_decode "$(cut -d. -f2 <<<"$token")" 2>/dev/null || true)"
  [[ -n "$payload" ]] || fail "$step: access token payload çözülemedi"
  iat="$(jq -r '.iat // empty' <<<"$payload" 2>/dev/null || true)"
  exp="$(jq -r '.exp // empty' <<<"$payload" 2>/dev/null || true)"
  [[ "$iat" =~ ^[0-9]+$ && "$exp" =~ ^[0-9]+$ ]] || fail "$step: iat/exp yok"
  delta=$(( exp - iat ))
  (( delta >= 299 && delta <= 301 )) || fail "$step: exp-iat=$delta (beklenen 300 ±1)"
  ok "$step: exp-iat=$delta (300 ±1)"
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

# Set-Cookie başlığından tek bir çerezin değerini okur; değer ekrana yazılmaz.
header_set_cookie_value() {
  local file="$1" name="$2" line value
  line="$(grep -i "^set-cookie: ${name}=" "$file" 2>/dev/null | head -1 | tr -d '\r' || true)"
  [[ -n "$line" ]] || return 0
  value="${line#*:}"
  value="${value# }"
  value="${value#"$name"=}"
  printf '%s' "${value%%;*}"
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

# P12-B: BFF (web) çağrıları da dev CA ile doğrulanır; `-k` yasak.
web_call() {
  local name="$1"
  shift
  web_curl -o "$TMP_DIR/$name.json" -w '%{http_code}' "$@"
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
PAR_A_START="$(day_at "$((DAY_OFFSET + 50))" "$SLOT")"
PAR_A_END="$(day_at "$((DAY_OFFSET + 50))" "$SLOT_END")"
PAR_B_START="$(day_at "$((DAY_OFFSET + 51))" "$SLOT")"
PAR_B_END="$(day_at "$((DAY_OFFSET + 51))" "$SLOT_END")"

DIRECT_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$DIRECT_START" "$DIRECT_END")"
BFF_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$BFF_START" "$BFF_END")"
CSRF_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$CSRF_START" "$CSRF_END")"
REFRESH_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$REFRESH_START" "$REFRESH_END")"
PAR_A_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$PAR_A_START" "$PAR_A_END")"
PAR_B_BODY="$(printf '{"itemId":"%s","period":{"start":"%s","end":"%s"}}' "$SMOKE_ITEM_ID" "$PAR_B_START" "$PAR_B_END")"

# --- 1) Keycloak: admin token + kirala-smoke secret (repoda sır yok) ---
admin_token="$(kc_curl -X POST "$KC_BASE/realms/master/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=password' \
  --data-urlencode 'client_id=admin-cli' \
  --data-urlencode "username=$KC_ADMIN_USER" \
  --data-urlencode "password=$KC_ADMIN_PASSWORD" | jq -r '.access_token // empty')"
[[ -n "$admin_token" ]] || fail "Keycloak admin token alınamadı ($KC_BASE, kullanıcı: $KC_ADMIN_USER)"
ok "Keycloak admin token"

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
ok "kirala-smoke secret (admin API)"

# --- 1b) P11/AC-1: realm token/oturum ayarları canlıda explicit mi? ---
REALM_STATUS="$(kc_curl -H "Authorization: Bearer $admin_token" \
  -o "$TMP_DIR/realm.json" -w '%{http_code}' "$KC_BASE/admin/realms/$KC_REALM")"
assert_status 200 "$REALM_STATUS" "AC-1 realm GET" "$TMP_DIR/realm.json"
jq -e '.accessTokenLifespan == 300
  and .accessCodeLifespan == 60
  and .revokeRefreshToken == true
  and .refreshTokenMaxReuse == 0
  and .ssoSessionIdleTimeout == 1800
  and .ssoSessionMaxLifespan == 36000' "$TMP_DIR/realm.json" >/dev/null \
  || fail "AC-1 realm ayarları beklenen değerlerde değil: $(jq -c '{accessTokenLifespan,accessCodeLifespan,revokeRefreshToken,refreshTokenMaxReuse,ssoSessionIdleTimeout,ssoSessionMaxLifespan}' "$TMP_DIR/realm.json")"
ok "AC-1 realm: access=300s code=60s revoke=true maxReuse=0 idle=1800s max=36000s"

# P11/AC-3: refresh_token grant; yalnız HTTP kodu ve hata kodu raporlanır.
refresh_grant() {
  local rt="$1" out="$2"
  kc_curl -o "$out" -w '%{http_code}' -X POST \
    "$KC_BASE/realms/$KC_REALM/protocol/openid-connect/token" \
    -H 'Content-Type: application/x-www-form-urlencoded' \
    --data-urlencode 'grant_type=refresh_token' \
    --data-urlencode "client_id=$KC_CLIENT_ID" \
    --data-urlencode "client_secret=$client_secret" \
    --data-urlencode "refresh_token=$rt"
}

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
ok "direct grant: $KC_USER + $KC_STRANGER"

# --- 1c) P11/AC-3: rotasyon + reuse iptali (ayrı direct-grant oturumu) ---
AC3_GRANT="$(kc_curl -X POST "$KC_BASE/realms/$KC_REALM/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=password' \
  --data-urlencode "client_id=$KC_CLIENT_ID" \
  --data-urlencode "client_secret=$client_secret" \
  --data-urlencode "username=$KC_USER" \
  --data-urlencode "password=$KC_USER_PASSWORD" \
  --data-urlencode 'scope=openid')"
AC3_AT="$(jq -r '.access_token // empty' <<<"$AC3_GRANT")"
AC3_RT="$(jq -r '.refresh_token // empty' <<<"$AC3_GRANT")"
[[ -n "$AC3_AT" && -n "$AC3_RT" ]] || fail "AC-3 direct grant: access/refresh token yok"
ok "AC-3 direct grant: at+rt alındı (değer yazılmadı)"
assert_access_lifespan "$AC3_AT" "AC-2 direct-grant access token"

AC3_REFRESH_STATUS="$(refresh_grant "$AC3_RT" "$TMP_DIR/ac3-refresh.json")"
AC3_ERROR="$(jq -r '.error // empty' "$TMP_DIR/ac3-refresh.json" 2>/dev/null || true)"
[[ "$AC3_REFRESH_STATUS" == "200" ]] \
  || fail "AC-3 refresh: beklenen 200, gelen $AC3_REFRESH_STATUS (kod: ${AC3_ERROR:-yok})"
AC3_RT2="$(jq -r '.refresh_token // empty' "$TMP_DIR/ac3-refresh.json")"
[[ -n "$AC3_RT2" ]] || fail "AC-3 refresh: yeni refresh_token yok"
[[ "$AC3_RT2" != "$AC3_RT" ]] || fail "AC-3 refresh: yeni rt eskiyle aynı (rotasyon kapalı)"
ok "AC-3 refresh: yeni rt üretildi (eski ≠ yeni)"

AC3_REPLAY_STATUS="$(refresh_grant "$AC3_RT" "$TMP_DIR/ac3-replay.json")"
AC3_REPLAY_CODE="$(jq -r '.error // empty' "$TMP_DIR/ac3-replay.json" 2>/dev/null || true)"
[[ "$AC3_REPLAY_STATUS" == "400" ]] \
  || fail "AC-3 eski rt replay: beklenen 400, gelen $AC3_REPLAY_STATUS (kod: ${AC3_REPLAY_CODE:-yok}) — DUR: Keycloak reuse davranışı beklenenden farklı"
[[ "$AC3_REPLAY_CODE" == "invalid_grant" ]] \
  || fail "AC-3 eski rt replay: beklenen invalid_grant, gelen '${AC3_REPLAY_CODE:-yok}' — DUR"
ok "AC-3 eski rt replay: 400 invalid_grant"

AC3_REVOKED_STATUS="$(refresh_grant "$AC3_RT2" "$TMP_DIR/ac3-revoked.json")"
AC3_REVOKED_CODE="$(jq -r '.error // empty' "$TMP_DIR/ac3-revoked.json" 2>/dev/null || true)"
[[ "$AC3_REVOKED_STATUS" == "400" ]] \
  || fail "AC-3 reuse sonrası yeni rt: beklenen 400, gelen $AC3_REVOKED_STATUS (kod: ${AC3_REVOKED_CODE:-yok}) — DUR: reuse oturumu iptal etmedi"
ok "AC-3 reuse sonrası yeni rt: 400 ${AC3_REVOKED_CODE:-invalid_grant} (oturum iptal edildi)"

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

# --- 2b) P12-B/AC-2: edge http→https + healthz ---
# http olduğu için CA gerekmez; `-k` yine yok.
HTTP_HEADERS="$TMP_DIR/edge-http.headers"
http_edge_status="$(curl -sS -I -D "$HTTP_HEADERS" -o /dev/null -w '%{http_code}' "$WEB_HTTP_BASE/")"
case "$http_edge_status" in
  301|308) ;;
  *) fail "edge http→https: beklenen 301/308, gelen $http_edge_status ($WEB_HTTP_BASE/)" ;;
esac
http_edge_location="$(header_value "$HTTP_HEADERS" location)"
[[ "$http_edge_location" == "$WEB_BASE/"* ]] \
  || fail "edge http→https: Location beklenmiyor: '$http_edge_location' (beklenen $WEB_BASE/…)"
ok "edge http→https                  $http_edge_status → $http_edge_location"

http_health_status="$(curl -sS -o /dev/null -w '%{http_code}' "$WEB_HTTP_BASE/healthz")"
assert_status 200 "$http_health_status" "edge http /healthz"
ok "edge http /healthz               200"

# --- 3) BFF login: AC-10 ---
JAR="$TMP_DIR/jar"
: > "$JAR"
LOGIN_HEADERS="$TMP_DIR/login.headers"

login_status="$(web_curl -c "$JAR" -b "$JAR" -D "$LOGIN_HEADERS" \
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
  web_curl -c "$jar" -b "$jar" -o /dev/null \
    --get --data-urlencode "returnTo=$value" "$WEB_BASE/api/auth/login"
  state="$(cookie_value "$jar" kirala.state)"
  encoded="${state#*.}"
  decoded="$(b64url_decode "$encoded")"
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
web_curl -c "$BAD_STATE_JAR" -b "$BAD_STATE_JAR" -o /dev/null "$WEB_BASE/api/auth/login"
bad_state_status="$(web_curl -c "$BAD_STATE_JAR" -b "$BAD_STATE_JAR" \
  -o "$TMP_DIR/bad-state.json" -w '%{http_code}' \
  "$WEB_BASE/api/auth/callback?code=bogus&state=wrong")"
assert_status 400 "$bad_state_status" "BFF callback bozuk state" "$TMP_DIR/bad-state.json"
assert_code "$TMP_DIR/bad-state.json" "auth.state_mismatch" "BFF callback bozuk state"
ok "BFF callback bozuk state          400 auth.state_mismatch"

# AC-11: state doğru ama kod geçersiz → token exchange 401 auth.login_failed.
BAD_CODE_JAR="$TMP_DIR/bad-code-jar"
: > "$BAD_CODE_JAR"
web_curl -c "$BAD_CODE_JAR" -b "$BAD_CODE_JAR" -o /dev/null "$WEB_BASE/api/auth/login"
BAD_CODE_STATE="$(cookie_value "$BAD_CODE_JAR" kirala.state)"
bad_code_status="$(web_curl -c "$BAD_CODE_JAR" -b "$BAD_CODE_JAR" \
  -o "$TMP_DIR/bad-code.json" -w '%{http_code}' \
  "$WEB_BASE/api/auth/callback?code=bogus&state=$BAD_CODE_STATE")"
assert_status 401 "$bad_code_status" "BFF callback bozuk kod" "$TMP_DIR/bad-code.json"
assert_code "$TMP_DIR/bad-code.json" "auth.login_failed" "BFF callback bozuk kod"
ok "BFF callback bozuk kod           401 auth.login_failed"

# --- 3b) Gerçek Keycloak login formu → callback → oturum çerezi (AC-11/12) ---
LOGIN_PAGE="$TMP_DIR/login.html"
page_status="$(kc_curl -c "$JAR" -b "$JAR" -o "$LOGIN_PAGE" -w '%{http_code}' "$location")"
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
post_status="$(kc_curl -c "$JAR" -b "$JAR" -D "$POST_HEADERS" \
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
callback_status="$(web_curl -c "$JAR" -b "$JAR" -D "$CALLBACK_HEADERS" \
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

# P12-B/AC-3: https origin'de oturum çerezleri `Secure`; HttpOnly + SameSite=Lax korunur.
# (En az kirala.at/kirala.rt; id de aynı seçeneklerle yazılır.)
if (( WEB_IS_HTTPS == 1 )); then
  for cookie in kirala.at kirala.rt; do
    grep -qi "^set-cookie: $cookie=.*Secure" "$CALLBACK_HEADERS" \
      || fail "BFF callback: $cookie Set-Cookie Secure değil (https origin: $WEB_BASE)"
    grep -qi "^set-cookie: $cookie=.*SameSite=Lax" "$CALLBACK_HEADERS" \
      || fail "BFF callback: $cookie SameSite=Lax değil"
  done
  ok "BFF callback çerezleri            Secure + HttpOnly + SameSite=Lax (origin: $WEB_BASE)"
else
  echo "uyarı: WEB_URL https değil ($WEB_BASE); AUTH_URL https iken Secure çerez http üzerinden gönderilmez — edge https kullanın."
fi

# P11/AC-2: BFF login sonrası access token ömrü tam 300 sn.
BFF_ACCESS="$(cookie_value "$JAR" kirala.at)"
[[ -n "$BFF_ACCESS" ]] || fail "AC-2 BFF: kirala.at çerezi yok"
assert_access_lifespan "$BFF_ACCESS" "AC-2 BFF login access token"

# Item detayı DE pazarındaki seed ürünü gösterir; pazar çerezi gerçek UI'daki
# MarketSwitcher ile aynı biçimde eklenir (X-Market alt alan adı yokken).
add_cookie "$JAR" market DE
ITEM_STATUS="$(web_curl -c "$JAR" -b "$JAR" -o "$TMP_DIR/item.html" -w '%{http_code}' \
  "$WEB_BASE/en/items/$SMOKE_ITEM_ID")"
assert_status 200 "$ITEM_STATUS" "oturumlu item sayfası"
grep -q "data-item-id=\"$SMOKE_ITEM_ID\"" "$TMP_DIR/item.html" \
  || fail "oturumlu item sayfası: beklenen ürün içeriği yok"
ok "oturumlu item sayfası            200"

# --- 4) BFF proxy: AC-13 ---
BFF_KEY="$(new_uuid)"
bff_create_status="$(web_call bff-create -X POST "$WEB_BASE/api/bookings" \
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

bff_get_status="$(web_call bff-get -b "$JAR" -c "$JAR" "$WEB_BASE/api/bookings/$BFF_ID")"
assert_status 200 "$bff_get_status" "BFF get" "$TMP_DIR/bff-get.json"
[[ "$(jq -r '.id // empty' "$TMP_DIR/bff-get.json")" == "$BFF_ID" ]] \
  || fail "BFF get: id eşleşmiyor"
ok "BFF get                           200 aynı id"

bff_cancel_status="$(web_call bff-cancel -X POST -H "Origin: $WEB_BASE" \
  -b "$JAR" -c "$JAR" "$WEB_BASE/api/bookings/$BFF_ID/cancel")"
assert_status 200 "$bff_cancel_status" "BFF cancel" "$TMP_DIR/bff-cancel.json"
[[ "$(jq -r '.status // empty' "$TMP_DIR/bff-cancel.json")" == "Cancelled" ]] \
  || fail "BFF cancel: status Cancelled değil"
ok "BFF cancel                        200 Cancelled"

# AC-13: oturum çerezi yok → 401 (yarıda kalmaz).
EMPTY_JAR="$TMP_DIR/empty-jar"
: > "$EMPTY_JAR"
empty_status="$(web_call bff-empty -X POST "$WEB_BASE/api/bookings" \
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
csrf_status="$(web_call bff-csrf -X POST "$WEB_BASE/api/bookings" \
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
no_access_status="$(web_call bff-no-access -X POST "$WEB_BASE/api/bookings" \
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
refresh_status="$(web_call bff-refresh -X POST "$WEB_BASE/api/bookings" \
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
bad_refresh_status="$(web_curl -b "$BAD_REFRESH_JAR" -c "$BAD_REFRESH_JAR" \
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

# --- 4b) P11/AC-5: iki paralel proxy isteği tek refresh grant'i paylaşmalı ---
PAR_RT_BEFORE="$(cookie_value "$REFRESH_JAR" kirala.rt)"
[[ -n "$PAR_RT_BEFORE" ]] || fail "AC-5: oturumda geçerli refresh çerezi yok"

PAR_A_JAR="$TMP_DIR/par-a-jar"
PAR_B_JAR="$TMP_DIR/par-b-jar"
cp "$REFRESH_JAR" "$PAR_A_JAR"
cp "$REFRESH_JAR" "$PAR_B_JAR"
set_cookie_value "$PAR_A_JAR" kirala.at "invalid.jwt.token"
set_cookie_value "$PAR_B_JAR" kirala.at "invalid.jwt.token"

PAR_A_HEADERS="$TMP_DIR/par-a.headers"
PAR_B_HEADERS="$TMP_DIR/par-b.headers"

# Aynı anda başlat: ikisi de aynı (geçerli) refresh token'ı taşır.
web_curl -b "$PAR_A_JAR" -c "$PAR_A_JAR" -D "$PAR_A_HEADERS" \
  -o "$TMP_DIR/par-a.json" -w '%{http_code}' -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" -H 'Content-Type: application/json' -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" --data "$PAR_A_BODY" > "$TMP_DIR/par-a.status" &
PAR_A_PID=$!
web_curl -b "$PAR_B_JAR" -c "$PAR_B_JAR" -D "$PAR_B_HEADERS" \
  -o "$TMP_DIR/par-b.json" -w '%{http_code}' -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" -H 'Content-Type: application/json' -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" --data "$PAR_B_BODY" > "$TMP_DIR/par-b.status" &
PAR_B_PID=$!

PAR_A_RC=0
PAR_B_RC=0
wait "$PAR_A_PID" || PAR_A_RC=$?
wait "$PAR_B_PID" || PAR_B_RC=$?
[[ "$PAR_A_RC" -eq 0 && "$PAR_B_RC" -eq 0 ]] \
  || fail "AC-5: paralel curl başarısız (a=$PAR_A_RC b=$PAR_B_RC)"

PAR_A_STATUS="$(cat "$TMP_DIR/par-a.status")"
PAR_B_STATUS="$(cat "$TMP_DIR/par-b.status")"
assert_status 201 "$PAR_A_STATUS" "AC-5 paralel A" "$TMP_DIR/par-a.json"
assert_status 201 "$PAR_B_STATUS" "AC-5 paralel B" "$TMP_DIR/par-b.json"

PAR_A_RT="$(header_set_cookie_value "$PAR_A_HEADERS" kirala.rt)"
PAR_B_RT="$(header_set_cookie_value "$PAR_B_HEADERS" kirala.rt)"
[[ -n "$PAR_A_RT" && -n "$PAR_B_RT" ]] || fail "AC-5: paralel yanıtlarda yeni rt çerezi yok"
[[ "$PAR_A_RT" == "$PAR_B_RT" ]] || fail "AC-5: iki yanıt farklı rt yazdı (tek uçuş değil: çift refresh grant)"
[[ "$PAR_A_RT" != "$PAR_RT_BEFORE" ]] || fail "AC-5: rt çerezi yenilenmedi"
[[ "$(cookie_value "$PAR_A_JAR" kirala.rt)" == "$PAR_A_RT" ]] \
  || fail "AC-5: A çerez kavanozundaki rt yanıtla eşleşmiyor"
[[ "$(cookie_value "$PAR_B_JAR" kirala.rt)" == "$PAR_B_RT" ]] \
  || fail "AC-5: B çerez kavanozundaki rt yanıtla eşleşmiyor"

# AC-4 için logout öncesi güncel rt dosyaya alınır; hiçbir yere yazdırılmaz.
printf '%s' "$PAR_A_RT" > "$TMP_DIR/current-rt"
chmod 600 "$TMP_DIR/current-rt"
ok "AC-5 paralel 2 istek: 201/201 + tek yeni rt çerezi (değer yazılmadı)"

# --- 4c) P11/AC-4: logout sonrası o oturumun güncel rt'si 400 vermeli ---
CURRENT_RT="$(cat "$TMP_DIR/current-rt")"
[[ -n "$CURRENT_RT" ]] || fail "AC-4: güncel rt yakalanamadı"

AC4_JAR="$TMP_DIR/ac4-jar"
cp "$REFRESH_JAR" "$AC4_JAR"
set_cookie_value "$AC4_JAR" kirala.rt "$CURRENT_RT"
AC4_HEADERS="$TMP_DIR/ac4-logout.headers"
ac4_logout_status="$(web_curl -b "$AC4_JAR" -c "$AC4_JAR" -D "$AC4_HEADERS" \
  -o /dev/null -w '%{http_code}' -X POST \
  -H "Origin: $WEB_BASE" "$WEB_BASE/api/auth/logout")"
assert_status 302 "$ac4_logout_status" "AC-4 BFF logout"
AC4_LOCATION="$(header_value "$AC4_HEADERS" location)"
[[ "$AC4_LOCATION" == "$KC_BASE"* ]] \
  || fail "AC-4 BFF logout: end_session adresi beklenmiyor: $AC4_LOCATION"
grep -q 'id_token_hint=' <<<"$AC4_LOCATION" || fail "AC-4 BFF logout: id_token_hint yok"
grep -q 'post_logout_redirect_uri=' <<<"$AC4_LOCATION" \
  || fail "AC-4 BFF logout: post_logout_redirect_uri yok"
for cookie in kirala.at kirala.rt kirala.id; do
  [[ -z "$(cookie_value "$AC4_JAR" "$cookie")" ]] || fail "AC-4 BFF logout: $cookie silinmedi"
  grep -qi "^set-cookie: $cookie=;.*Max-Age=0" "$AC4_HEADERS" \
    || fail "AC-4 BFF logout: $cookie silme başlığı yok"
done
ok "AC-4 BFF logout: 302 end_session (id_token_hint) + 3 çerez silindi"

AC4_STATUS="$(refresh_grant "$CURRENT_RT" "$TMP_DIR/ac4-post-logout.json")"
AC4_CODE="$(jq -r '.error // empty' "$TMP_DIR/ac4-post-logout.json" 2>/dev/null || true)"
[[ "$AC4_STATUS" == "400" ]] \
  || fail "AC-4 logout sonrası güncel rt: beklenen 400, gelen $AC4_STATUS (kod: ${AC4_CODE:-yok}) — DUR: end_session refresh token'ı iptal etmedi"
[[ "$AC4_CODE" == "invalid_grant" ]] \
  || fail "AC-4 logout sonrası güncel rt: beklenen invalid_grant, gelen '${AC4_CODE:-yok}'"
ok "AC-4 logout sonrası güncel rt: 400 invalid_grant (oturum iptal edildi)"

# --- 5) Logout (AC-15) ---
LOGOUT_HEADERS="$TMP_DIR/logout.headers"
logout_status="$(web_curl -b "$JAR" -c "$JAR" -D "$LOGOUT_HEADERS" \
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
