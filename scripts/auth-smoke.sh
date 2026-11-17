#!/usr/bin/env bash
# P6-B — BFF oturumu uçtan uca smoke (gerçek Keycloak login formu).
#
# Kullanım (laptop dev; Keycloak + edge desktop'ta, HTTPS + dev CA):
#   WEB_URL=https://10.200.0.2 BOOKING_URL=http://10.200.0.2:5080 \
#   KC_ADMIN_PASSWORD=change_me CA_FILE=deploy/certs/ca.crt ./scripts/auth-smoke.sh
#
# Ortam değişkenleri:
#   WEB_URL              varsayılan https://10.200.0.2 (P12-B edge TLS; port yok)
#   WEB_HTTP_URL         varsayılan http://10.200.0.2:8080 (P12-B http→https 301 testi)
#   BOOKING_URL          varsayılan http://localhost:5080
#   KC_URL               varsayılan https://10.200.0.2:8443 (P12-A)
#   CA_FILE              varsayılan <repo>/deploy/certs/ca.crt; zorunlu, Keycloak **ve web**
#                        çağrıları --cacert ile doğrulanır (`-k` yasak); BFF iç çağrıları değişmez
#   KC_ADMIN_USER        varsayılan admin
#   KC_ADMIN_PASSWORD    varsayılan admin (canlıda env ile geçin)
#   KC_USER              varsayılan demo@kirala.test
#   KC_USER_PASSWORD     varsayılan kirala_dev
#   KC_STRANGER          varsayılan support@kirala.test
#   KC_STRANGER_PASSWORD varsayılan KC_USER_PASSWORD
#   REDIS_CLI            P16: Redis komut öneki (boşsa `redis-cli -h <WEB host> -p 6379`).
#                        Örn: docker compose -f deploy/compose/compose.yaml exec -T redis redis-cli
#   REDIS_HOST/REDIS_PORT P16: doğrudan redis-cli hedefi (varsayılan WEB_URL host'u, 6379)
#   REDIS_DOWN           1 ise yalnız AC-6 fail-closed 503 adımı koşar; Redis durdurulmuş olmalı
#   SKIP_REDIS           1 ise Redis tabanlı AC-4/AC-5 anahtar kontrolleri atlanır (kanıt eksik)
#
# Kapsam: AC-10…AC-16 + P11/AC-1…AC-5 + P12-B/AC-2/AC-3 + P16/AC-1…AC-7. Adımlar:
#   1) `kirala-smoke` secret'ı admin API'den okunur; direct grant ile token.
#      P11/AC-1: realm token/oturum ayarları; P11/AC-3: refresh rotasyonu + reuse iptali.
#   2) Booking: token'sız 401, token'lı 201, başka sub 404.
#      P12-B/AC-2: http:8080 → 301 https; http /healthz 200.
#   3) BFF login: 302 + S256 + state/nonce/PKCE çerezleri + returnTo sınırları.
#      Bozuk state → 400; bozuk kod → 401.
#      Keycloak login formu ayrıştırılır, kullanıcı/parola POST edilir, callback
#      **tek** `kirala.sid` çerezi yazar (P16/AC-1: ≤100 bayt, JWT değil, token yok).
#      Callback başlığı ≤1024 bayt (P16/AC-2). P11/AC-2: direct-grant exp-iat=300.
#      P12-B/AC-3: https origin + `kirala.sid` Secure/HttpOnly/SameSite=Lax.
#   4) BFF proxy: 201/401/403; uydurma sid → 401 + çerez silme; yalnız eski
#      `kirala.at` çerezi → 401 + eski çerezlerin silinmesi (P16/AC-7).
#      P16/AC-4: Redis'te `atExp` geçmişe alınır → refresh + 201; iki paralel
#      istekte `invalid_grant`/401 yok; geçersiz `rt` → oturum silinir + 401.
#      P16/AC-3: oturumlu `/en/bookings` 200 + liste.
#   5) Logout: 302 + end_session (id_token_hint) + oturum silme + sid çerez silme;
#      aynı sid ile `/api/bookings` → 401 (P16/AC-5).
#   6) REDIS_DOWN=1 ise: `/api/bookings` → 503 auth.unavailable (P16/AC-6).
#
# Sır politikası: token'lar ekrana yazılmaz; yalnız çerez varlığı/durum kodu
# doğrulanır. `kirala-smoke` secret'ı repoda yoktur, çalışma anında okunur.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
WEB_URL="${WEB_URL:-https://10.200.0.2}"
WEB_HTTP_URL="${WEB_HTTP_URL:-http://10.200.0.2:8080}"
BOOKING_URL="${BOOKING_URL:-http://localhost:5080}"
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
# P16: refresh (AC-4) ve logout Redis doğrulaması (AC-5) için oturum kaydına erişim.
# `REDIS_CLI` bir komut öneki olarak verilebilir (docker compose exec ... redis-cli);
# boşsa doğrudan `redis-cli -h <WEB_URL host> -p 6379` denenir.
REDIS_CLI="${REDIS_CLI:-}"
REDIS_PORT="${REDIS_PORT:-6379}"
REDIS_DOWN="${REDIS_DOWN:-0}"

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

# P16: Redis genelde edge host'unda yayınlanır (compose 6379:6379).
WEB_HOST="$(printf '%s' "$WEB_BASE" | sed -E 's#^https?://##; s#[:/].*$##')"
REDIS_HOST="${REDIS_HOST:-$WEB_HOST}"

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
skip() { printf 'skip %s\n' "$*"; }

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

# --- P16: Redis oturum deposu yardımcıları (token değerleri ekrana yazılmaz) ---
redis_exec() {
  if [[ -n "$REDIS_CLI" ]]; then
    # shellcheck disable=SC2086
    $REDIS_CLI "$@"
  else
    redis-cli -h "$REDIS_HOST" -p "$REDIS_PORT" "$@"
  fi
}

redis_available() {
  if [[ -n "$REDIS_CLI" ]]; then
    command -v "${REDIS_CLI%% *}" >/dev/null 2>&1 || return 1
  else
    command -v redis-cli >/dev/null 2>&1 || return 1
  fi
  [[ "$(redis_exec PING 2>/dev/null | tr -d '\r' || true)" == "PONG" ]]
}

session_raw() {
  redis_exec GET "bff:session:$1" 2>/dev/null | tr -d '\r'
}

session_field() {
  session_raw "$1" | jq -r ".$2 // empty" 2>/dev/null || true
}

session_exists() {
  [[ "$(redis_exec EXISTS "bff:session:$1" 2>/dev/null | tr -d '\r' || true)" == "1" ]]
}

refresh_lock_exists() {
  [[ "$(redis_exec EXISTS "bff:refresh-lock:$1" 2>/dev/null | tr -d '\r' || true)" == "1" ]]
}

# AC-4: 300 sn beklemeden refresh tetiklemek için yalnız `atExp` geçmişe alınır.
# Access/refresh token değerleri değişmez ve hiçbir yere yazdırılmaz.
age_session_access() {
  local sid="$1" raw updated
  raw="$(session_raw "$sid")"
  [[ -n "$raw" ]] || fail "P16: Redis oturum kaydı yok (sid)"
  updated="$(jq -c '.atExp = 1' <<<"$raw")"
  redis_exec SET "bff:session:$sid" "$updated" KEEPTTL >/dev/null
}

# AC-4 başarısız refresh: `rt` geçersiz yapılır; oturum silinmeli + 401.
corrupt_session_refresh() {
  local sid="$1" raw updated
  raw="$(session_raw "$sid")"
  [[ -n "$raw" ]] || fail "P16: Redis oturum kaydı yok (sid)"
  updated="$(jq -c '.rt = "invalid.refresh.token"' <<<"$raw")"
  redis_exec SET "bff:session:$sid" "$updated" KEEPTTL >/dev/null
}

# İkinci bir oturum gerektiren adımlar için kayıt kopyası (değer yazdırılmaz).
clone_session() {
  local from="$1" to="$2" ttl="$3" raw
  raw="$(session_raw "$from")"
  [[ -n "$raw" ]] || fail "P16: klonlanacak oturum yok"
  redis_exec SET "bff:session:$to" "$raw" EX "$ttl" >/dev/null
}

# --- P16/AC-6: Redis kapalıyken yalnız fail-closed 503 kontrolü ---
if [[ "$REDIS_DOWN" == "1" ]]; then
  echo "REDIS_DOWN=1: yalnız P16/AC-6 fail-closed 503 kontrolü (diğer adımlar atlanır)."
  DOWN_JAR="$TMP_DIR/redis-down-jar"
  : > "$DOWN_JAR"
  add_cookie "$DOWN_JAR" kirala.sid "redis-down-probe"
  down_status="$(web_call bff-redis-down -X POST "$WEB_BASE/api/bookings" \
    -H "Origin: $WEB_BASE" \
    -H 'Content-Type: application/json' \
    -H 'X-Market: DE' \
    -H "Idempotency-Key: $(new_uuid)" \
    -b "$DOWN_JAR" -c "$DOWN_JAR" \
    --data '{}')"
  assert_status 503 "$down_status" "AC-6 Redis kapalı" "$TMP_DIR/bff-redis-down.json"
  assert_bff_problem "$TMP_DIR/bff-redis-down.json" "auth.unavailable" "AC-6 Redis kapalı"
  ok "AC-6 Redis kapalı               503 auth.unavailable"
  printf '\nSMOKE PASS — P16/AC-6 (REDIS_DOWN)\n'
  exit 0
fi

HAVE_REDIS=0
if redis_available; then
  HAVE_REDIS=1
elif [[ "${SKIP_REDIS:-0}" == "1" ]]; then
  echo "uyarı: SKIP_REDIS=1 — Redis tabanlı AC-4/AC-5 kontrolleri atlanacak (kanıt eksik)." >&2
else
  fail "P16/AC-4: Redis'e erişilemedi ($REDIS_HOST:$REDIS_PORT). REDIS_CLI/REDIS_HOST verin veya bilinçli olarak SKIP_REDIS=1 kullanın."
fi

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

# P16/AC-1: yalnız opak `kirala.sid`; token çerezi yazılmaz.
SID_VALUE="$(cookie_value "$JAR" kirala.sid)"
[[ -n "$SID_VALUE" ]] || fail "P16/AC-1: kirala.sid çerezi yok"
has_httponly_cookie "$JAR" kirala.sid || fail "P16/AC-1: kirala.sid httpOnly değil"
grep -qi "^set-cookie: kirala.sid=.*HttpOnly" "$CALLBACK_HEADERS" \
  || fail "P16/AC-1: kirala.sid Set-Cookie HttpOnly değil"
(( ${#SID_VALUE} <= 100 && ${#SID_VALUE} >= 32 )) \
  || fail "P16/AC-1: kirala.sid uzunluğu ${#SID_VALUE} (beklenen 32..100 bayt)"
[[ ! "$SID_VALUE" =~ ^[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+$ ]] \
  || fail "P16/AC-1: kirala.sid JWT biçiminde (3 parçalı)"
for legacy in kirala.at kirala.rt kirala.id; do
  [[ -z "$(cookie_value "$JAR" "$legacy")" ]] || fail "P16/AC-1: $legacy çerezi yazıldı"
  if grep -qi "^set-cookie: ${legacy}=" "$CALLBACK_HEADERS"; then
    fail "P16/AC-1: $legacy için Set-Cookie yazıldı"
  fi
done
# AC-1: hiçbir çerez/başlık değerinde JWT parçası yok (JWT'ler `eyJ` ile başlar).
if grep -qE 'eyJ[A-Za-z0-9_-]{10,}\.' "$CALLBACK_HEADERS"; then
  fail "P16/AC-1: callback başlığında JWT benzeri değer var"
fi
[[ -s "$TMP_DIR/callback.body" ]] && fail "BFF callback: yanıt gövdesi boş değil"
if grep -qiE 'access_token|refresh_token|id_token' "$TMP_DIR/callback.body" 2>/dev/null; then
  fail "BFF callback: gövdede token alanı var"
fi
for cookie in kirala.state kirala.nonce kirala.verifier; do
  [[ -z "$(cookie_value "$JAR" "$cookie")" ]] || fail "BFF callback: $cookie silinmedi"
  grep -qi "^set-cookie: $cookie=;.*Max-Age=0" "$CALLBACK_HEADERS" \
    || fail "BFF callback: $cookie silme başlığı yok"
done
ok "P16/AC-1 callback: tek kirala.sid (${#SID_VALUE}B, JWT değil) + token'sız gövde"

# P16/AC-2: callback yanıt başlığı ≤1024 bayt (INC-55 sınıfı ortadan kalkar).
CALLBACK_HEADER_BYTES="$(wc -c < "$CALLBACK_HEADERS" | tr -d ' ')"
(( CALLBACK_HEADER_BYTES <= 1024 )) \
  || fail "P16/AC-2: callback başlığı ${CALLBACK_HEADER_BYTES}B > 1024B"
ok "P16/AC-2 callback başlığı         ${CALLBACK_HEADER_BYTES}B ≤ 1024B"

# P12-B/AC-3: https origin'de `kirala.sid` Secure; HttpOnly + SameSite=Lax korunur.
if (( WEB_IS_HTTPS == 1 )); then
  grep -qi "^set-cookie: kirala.sid=.*Secure" "$CALLBACK_HEADERS" \
    || fail "P16/AC-1: kirala.sid Set-Cookie Secure değil (https origin: $WEB_BASE)"
  grep -qi "^set-cookie: kirala.sid=.*SameSite=Lax" "$CALLBACK_HEADERS" \
    || fail "P16/AC-1: kirala.sid SameSite=Lax değil"
  grep -qi "^set-cookie: kirala.sid=.*Max-Age=1800" "$CALLBACK_HEADERS" \
    || fail "P16/AC-1: kirala.sid Max-Age=1800 değil"
  ok "P16/AC-1 sid çerezi                Secure + HttpOnly + SameSite=Lax + Max-Age=1800"
else
  echo "uyarı: WEB_URL https değil ($WEB_BASE); AUTH_URL https iken Secure çerez http üzerinden gönderilmez — edge https kullanın."
fi

# P11/AC-2: access token ömrü direct-grant adımında (AC3_AT) doğrulanır; BFF
# token'ı artık çerezde değil, Redis oturumundadır.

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

# P16/AC-3: oturumlu "Rezervasyonlarım" sayfası 200 + liste (Bearer oturumdan).
BOOKINGS_PAGE_STATUS="$(web_curl -b "$JAR" -c "$JAR" \
  -o "$TMP_DIR/bookings.html" -w '%{http_code}' "$WEB_BASE/en/bookings")"
assert_status 200 "$BOOKINGS_PAGE_STATUS" "P16/AC-3 oturumlu bookings sayfası"
grep -q 'data-bookings-list' "$TMP_DIR/bookings.html" \
  || fail "P16/AC-3: bookings sayfasında liste yok"
ok "P16/AC-3 oturumlu /en/bookings    200 + liste"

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

# --- P16/AC-3: sid sınırları ---
# (a) Uydurma sid (Redis'te anahtar yok) → 401 + sid çerezi silinir.
FAKE_SID_JAR="$TMP_DIR/fake-sid-jar"
: > "$FAKE_SID_JAR"
add_cookie "$FAKE_SID_JAR" kirala.sid "invalid-sid-not-in-redis"
FAKE_SID_HEADERS="$TMP_DIR/fake-sid.headers"
fake_sid_status="$(web_curl -b "$FAKE_SID_JAR" -c "$FAKE_SID_JAR" \
  -D "$FAKE_SID_HEADERS" -o "$TMP_DIR/bff-fake-sid.json" -w '%{http_code}' \
  -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" \
  --data "$BFF_BODY")"
assert_status 401 "$fake_sid_status" "P16/AC-3 uydurma sid" "$TMP_DIR/bff-fake-sid.json"
assert_bff_problem "$TMP_DIR/bff-fake-sid.json" "auth.unauthenticated" "P16/AC-3 uydurma sid"
grep -qi '^set-cookie: kirala.sid=;.*Max-Age=0' "$FAKE_SID_HEADERS" \
  || fail "P16/AC-3: uydurma sid çerezi silinmedi"
ok "P16/AC-3 uydurma sid              401 auth.unauthenticated + sid silindi"

# (b) P16/AC-7: yalnız eski `kirala.at` çerezi → oturum yok + eski çerezler silinir.
LEGACY_JAR="$TMP_DIR/legacy-jar"
: > "$LEGACY_JAR"
add_cookie "$LEGACY_JAR" kirala.at "legacy.jwt.token.value"
LEGACY_HEADERS="$TMP_DIR/legacy.headers"
legacy_status="$(web_curl -b "$LEGACY_JAR" -c "$LEGACY_JAR" \
  -D "$LEGACY_HEADERS" -o "$TMP_DIR/bff-legacy.json" -w '%{http_code}' \
  -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" \
  --data "$BFF_BODY")"
assert_status 401 "$legacy_status" "P16/AC-7 eski çerez" "$TMP_DIR/bff-legacy.json"
assert_bff_problem "$TMP_DIR/bff-legacy.json" "auth.unauthenticated" "P16/AC-7 eski çerez"
for legacy in kirala.at kirala.rt kirala.id; do
  grep -qi "^set-cookie: ${legacy}=;.*Max-Age=0" "$LEGACY_HEADERS" \
    || fail "P16/AC-7: $legacy silme başlığı yok"
done
ok "P16/AC-7 eski çerez               401 + kirala.at/rt/id silindi"

BFF_SID="$(cookie_value "$JAR" kirala.sid)"
[[ -n "$BFF_SID" ]] || fail "P16: jar'da kirala.sid yok"

if (( HAVE_REDIS == 1 )); then
  session_exists "$BFF_SID" || fail "P16/AC-4: Redis oturum kaydı yok"

  # --- P16/AC-4: süresi dolmuş access token → tek uçuş refresh ---
  age_session_access "$BFF_SID"
  REFRESH_JAR="$TMP_DIR/refresh-jar"
  cp "$JAR" "$REFRESH_JAR"
  refresh_status="$(web_call bff-refresh -X POST "$WEB_BASE/api/bookings" \
    -H "Origin: $WEB_BASE" \
    -H 'Content-Type: application/json' \
    -H 'X-Market: DE' \
    -H "Idempotency-Key: $(new_uuid)" \
    -b "$REFRESH_JAR" -c "$REFRESH_JAR" \
    --data "$REFRESH_BODY")"
  assert_status 201 "$refresh_status" "P16/AC-4 refresh" "$TMP_DIR/bff-refresh.json"
  NEW_AT_EXP="$(session_field "$BFF_SID" atExp)"
  NOW_MS="$(( $(date +%s) * 1000 ))"
  [[ "$NEW_AT_EXP" =~ ^[0-9]+$ ]] || fail "P16/AC-4: oturum atExp okunamadı"
  (( NEW_AT_EXP > NOW_MS )) || fail "P16/AC-4: oturum atExp yenilenmedi"
  if grep -qiE 'access_token|refresh_token|id_token|eyJ[A-Za-z0-9_-]{10,}\.' \
    "$TMP_DIR/bff-refresh.json"; then
    fail "P16/AC-3: proxy yanıtında token değeri var"
  fi
  ok "P16/AC-4 süresi dolmuş at        201 + Redis atExp yenilendi (token yazdırılmadı)"

  # --- P16/AC-4: iki paralel istek → tek refresh grant'i (`invalid_grant` yok) ---
  age_session_access "$BFF_SID"
  PAR_AT_BEFORE="$(session_field "$BFF_SID" at)"
  [[ -n "$PAR_AT_BEFORE" ]] || fail "P16/AC-4: paralel öncesi at okunamadı"

  PAR_A_JAR="$TMP_DIR/par-a-jar"
  PAR_B_JAR="$TMP_DIR/par-b-jar"
  cp "$REFRESH_JAR" "$PAR_A_JAR"
  cp "$REFRESH_JAR" "$PAR_B_JAR"
  PAR_A_HEADERS="$TMP_DIR/par-a.headers"
  PAR_B_HEADERS="$TMP_DIR/par-b.headers"

  # Aynı anda başlat: ikisi de aynı (süresi dolmuş) oturumu taşır.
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
    || fail "P16/AC-4: paralel curl başarısız (a=$PAR_A_RC b=$PAR_B_RC)"

  PAR_A_STATUS="$(cat "$TMP_DIR/par-a.status")"
  PAR_B_STATUS="$(cat "$TMP_DIR/par-b.status")"
  assert_status 201 "$PAR_A_STATUS" "P16/AC-4 paralel A" "$TMP_DIR/par-a.json"
  assert_status 201 "$PAR_B_STATUS" "P16/AC-4 paralel B" "$TMP_DIR/par-b.json"

  for par_file in par-a.json par-b.json par-a.headers par-b.headers; do
    if grep -qi 'invalid_grant' "$TMP_DIR/$par_file"; then
      fail "P16/AC-4: paralel yanıtta invalid_grant var ($par_file)"
    fi
  done

  session_exists "$BFF_SID" || fail "P16/AC-4: paralel sonrası oturum silindi (çift grant?)"
  PAR_AT_AFTER="$(session_field "$BFF_SID" at)"
  [[ -n "$PAR_AT_AFTER" && "$PAR_AT_AFTER" != "$PAR_AT_BEFORE" ]] \
    || fail "P16/AC-4: paralel sonrası at yenilenmedi"
  PAR_AT_EXP_AFTER="$(session_field "$BFF_SID" atExp)"
  (( PAR_AT_EXP_AFTER > NOW_MS )) || fail "P16/AC-4: paralel sonrası atExp geçmişte"
  if refresh_lock_exists "$BFF_SID"; then
    fail "P16/AC-4: refresh kilidi bırakılmadı"
  fi
  [[ "$(cookie_value "$PAR_A_JAR" kirala.sid)" == "$BFF_SID" ]] \
    || fail "P16/AC-4: A isteğinin sid'i değişti"
  [[ "$(cookie_value "$PAR_B_JAR" kirala.sid)" == "$BFF_SID" ]] \
    || fail "P16/AC-4: B isteğinin sid'i değişti"
  ok "P16/AC-4 paralel 2 istek         201/201, invalid_grant yok, tek oturum"

  # --- P16/AC-4: refresh başarısız → oturum silinir + 401 ---
  FAIL_SID="smoke-fail-$(new_uuid | tr -d '-')"
  clone_session "$BFF_SID" "$FAIL_SID" 600
  corrupt_session_refresh "$FAIL_SID"
  age_session_access "$FAIL_SID"
  BAD_REFRESH_JAR="$TMP_DIR/bad-refresh-jar"
  : > "$BAD_REFRESH_JAR"
  add_cookie "$BAD_REFRESH_JAR" kirala.sid "$FAIL_SID"
  BAD_REFRESH_HEADERS="$TMP_DIR/bad-refresh.headers"
  bad_refresh_status="$(web_curl -b "$BAD_REFRESH_JAR" -c "$BAD_REFRESH_JAR" \
    -D "$BAD_REFRESH_HEADERS" -o "$TMP_DIR/bff-bad-refresh.json" -w '%{http_code}' \
    -X POST "$WEB_BASE/api/bookings" \
    -H "Origin: $WEB_BASE" \
    -H 'Content-Type: application/json' \
    -H 'X-Market: DE' \
    -H "Idempotency-Key: $(new_uuid)" \
    --data "$REFRESH_BODY")"
  assert_status 401 "$bad_refresh_status" "P16/AC-4 refresh başarısız" "$TMP_DIR/bff-bad-refresh.json"
  assert_bff_problem "$TMP_DIR/bff-bad-refresh.json" "auth.unauthenticated" "P16/AC-4 refresh başarısız"
  grep -qi '^set-cookie: kirala.sid=;.*Max-Age=0' "$BAD_REFRESH_HEADERS" \
    || fail "P16/AC-4 refresh başarısız: sid çerezi silinmedi"
  if session_exists "$FAIL_SID"; then
    fail "P16/AC-4 refresh başarısız: Redis oturumu silinmedi"
  fi
  ok "P16/AC-4 refresh başarısız        401 + oturum ve sid silindi"
else
  skip "P16/AC-4 refresh/paralel adımları (SKIP_REDIS=1; kanıt eksik)"
fi

# --- P16/AC-5: logout anında geçersiz + end_session ---
SID_BEFORE_LOGOUT="$(cookie_value "$JAR" kirala.sid)"
[[ -n "$SID_BEFORE_LOGOUT" ]] || fail "P16/AC-5: logout öncesi sid yok"
LOGOUT_HEADERS="$TMP_DIR/logout.headers"
logout_status="$(web_curl -b "$JAR" -c "$JAR" -D "$LOGOUT_HEADERS" \
  -o /dev/null -w '%{http_code}' -X POST \
  -H "Origin: $WEB_BASE" "$WEB_BASE/api/auth/logout")"
assert_status 302 "$logout_status" "P16/AC-5 BFF logout"
LOGOUT_LOCATION="$(header_value "$LOGOUT_HEADERS" location)"
[[ "$LOGOUT_LOCATION" == "$KC_BASE"* ]] \
  || fail "P16/AC-5 BFF logout: end_session adresi beklenmiyor (prefix: ${LOGOUT_LOCATION%%\?*})"
grep -q 'id_token_hint=' <<<"$LOGOUT_LOCATION" || fail "P16/AC-5 BFF logout: id_token_hint yok"
grep -q 'post_logout_redirect_uri=' <<<"$LOGOUT_LOCATION" \
  || fail "P16/AC-5 BFF logout: post_logout_redirect_uri yok"
[[ -z "$(cookie_value "$JAR" kirala.sid)" ]] || fail "P16/AC-5 BFF logout: sid çerezi silinmedi"
grep -qi '^set-cookie: kirala.sid=;.*Max-Age=0' "$LOGOUT_HEADERS" \
  || fail "P16/AC-5 BFF logout: sid silme başlığı yok"
for legacy in kirala.at kirala.rt kirala.id; do
  grep -qi "^set-cookie: ${legacy}=;.*Max-Age=0" "$LOGOUT_HEADERS" \
    || fail "P16/AC-5 BFF logout: $legacy silme başlığı yok"
done
ok "P16/AC-5 logout                   302 end_session (id_token_hint) + çerezler silindi"

if (( HAVE_REDIS == 1 )); then
  if session_exists "$SID_BEFORE_LOGOUT"; then
    fail "P16/AC-5: logout sonrası Redis oturum anahtarı duruyor"
  fi
  ok "P16/AC-5 Redis anahtarı           yok (oturum anında silindi)"
fi

# Aynı sid ile API → 401 (oturum anında geçersiz).
AFTER_LOGOUT_JAR="$TMP_DIR/after-logout-jar"
: > "$AFTER_LOGOUT_JAR"
add_cookie "$AFTER_LOGOUT_JAR" kirala.sid "$SID_BEFORE_LOGOUT"
after_logout_status="$(web_call bff-after-logout -X POST "$WEB_BASE/api/bookings" \
  -H "Origin: $WEB_BASE" \
  -H 'Content-Type: application/json' \
  -H 'X-Market: DE' \
  -H "Idempotency-Key: $(new_uuid)" \
  -b "$AFTER_LOGOUT_JAR" -c "$AFTER_LOGOUT_JAR" \
  --data "$BFF_BODY")"
assert_status 401 "$after_logout_status" "P16/AC-5 logout sonrası" "$TMP_DIR/bff-after-logout.json"
assert_bff_problem "$TMP_DIR/bff-after-logout.json" "auth.unauthenticated" "P16/AC-5 logout sonrası"
ok "P16/AC-5 logout sonrası          401 auth.unauthenticated (aynı sid)"

# AC-3/AC-7: oturumsuz sayfa giriş çağrısı gösterir (sessiz downgrade yok).
SIGNED_OUT_PAGE_STATUS="$(web_curl -b "$JAR" -c "$JAR" \
  -o "$TMP_DIR/bookings-signed-out.html" -w '%{http_code}' "$WEB_BASE/en/bookings")"
assert_status 200 "$SIGNED_OUT_PAGE_STATUS" "oturumsuz bookings sayfası"
grep -q '/api/auth/login' "$TMP_DIR/bookings-signed-out.html" \
  || fail "oturumsuz bookings sayfası: giriş bağlantısı yok"
ok "oturumsuz /en/bookings            200 + giriş bağlantısı"

printf '\nSMOKE PASS — AC-10…AC-16 + P11/AC-1…AC-5 + P12-B + P16/AC-1…AC-7\n'
