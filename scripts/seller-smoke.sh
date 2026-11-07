#!/usr/bin/env bash
# P20-A — satıcı ürün yönetimi smoke testi (token'lı).
#
# Compose "catalog", "web", "keycloak" ayaktayken koşulur (lead/desktop):
#   docker compose -f deploy/compose/compose.yaml --profile single up -d --build
#   scripts/keycloak-smoke.sh                      # realm + vendor@kirala.test + client secret
#   CATALOG_URL=http://10.200.0.2:5080 \
#   WEB_URL=https://10.200.0.2 \
#   KC_URL=https://10.200.0.2:8443 KC_ADMIN_PASSWORD=change_me \
#     CA_FILE=deploy/certs/ca.crt ./scripts/seller-smoke.sh
#
# Beklenen sıra:
#   token'sız 401 auth.unauthenticated → demo (customer) 403 auth.forbidden →
#   vendor create 201 (public listede + kendi listesinde) → update 200 →
#   delete 204 → public detay 404 item.not_found → BFF /api/seller/items 401 (oturumsuz) →
#   ikinci delete 404.
#
# Ortam değişkenleri:
#   CATALOG_URL        varsayılan http://10.200.0.2:5080 (host port eşlemesi; HTTP)
#   WEB_URL            varsayılan https://10.200.0.2 (nginx edge TLS 443; BFF)
#   KC_URL             varsayılan https://10.200.0.2:8443
#   CA_FILE            varsayılan <repo>/deploy/certs/ca.crt; Keycloak ve web çağrıları --cacert
#   KC_CLIENT_ID       varsayılan kirala-smoke (direct grant; secret admin API'den okunur)
#   KC_VENDOR          varsayılan vendor@kirala.test (realm'de sabit id: aaaaaaaa-...0001)
#   KC_USER            varsayılan demo@kirala.test (customer; 403 kanıtı)
#   KC_PASSWORD        varsayılan kirala_dev
#
# Sır politikası: yalnız env/compose .env; secret hiçbir zaman ekrana yazılmaz.
# NOT: docker sandbox'ta yok; bu betik lead tarafından desktop'ta koşulacak.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CATALOG_URL="${CATALOG_URL:-http://10.200.0.2:5080}"
WEB_URL="${WEB_URL:-https://10.200.0.2}"
KC_URL="${KC_URL:-https://10.200.0.2:8443}"
CA_FILE="${CA_FILE:-$ROOT/deploy/certs/ca.crt}"
KC_REALM="${KC_REALM:-kirala}"
KC_CLIENT_ID="${KC_CLIENT_ID:-kirala-smoke}"
KC_ADMIN_USER="${KC_ADMIN_USER:-admin}"
KC_ADMIN_PASSWORD="${KC_ADMIN_PASSWORD:-admin}"
KC_USER="${KC_USER:-demo@kirala.test}"
KC_VENDOR="${KC_VENDOR:-vendor@kirala.test}"
KC_PASSWORD="${KC_PASSWORD:-kirala_dev}"
MARKET="${MARKET:-DE}"
CURRENCY="${CURRENCY:-EUR}"
VENDOR_ID="${VENDOR_ID:-aaaaaaaa-0000-0000-0000-000000000001}"

CATALOG="${CATALOG_URL%/}"
WEB="${WEB_URL%/}"
KC_BASE="${KC_URL%/}"

command -v jq >/dev/null 2>&1 || { echo "FAIL: jq gerekli" >&2; exit 1; }

# P12-A: Keycloak ve web HTTPS; dev CA zorunlu, `-k` yok.
if [[ ! -r "$CA_FILE" ]]; then
  echo "FAIL: CA dosyası okunamıyor: $CA_FILE" >&2
  echo "      CA_FILE ile dev CA'yı verin (örn. deploy/certs/ca.crt); -k/insecure kullanılmaz." >&2
  exit 1
fi

kc_curl() {
  curl -sS --cacert "$CA_FILE" "$@"
}

web_curl() {
  curl -sS --cacert "$CA_FILE" "$@"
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
# P12-A: tüm çağrılar dev CA ile doğrulanır (`-k` yok); Catalog HTTP çağrıları bu bayraktan etkilenmez.
call() {
  local name="$1"
  shift
  curl -sS --cacert "$CA_FILE" -o "$TMP_DIR/$name.json" -w '%{http_code}' "$@"
}

json_id() {
  jq -r '.id // empty' "$TMP_DIR/$1.json"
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

CUSTOMER_TOKEN="$(get_token "$KC_USER")"
VENDOR_TOKEN="$(get_token "$KC_VENDOR")"

# Her koşuda yeni başlık: tekrar koşu eski kayıtlarla karışmasın.
TITLE="Satıcı Smoke $(date -u +%Y%m%d-%H%M%S)"
UPDATED_TITLE="$TITLE (güncel)"
CREATE_BODY="$(printf '{"title":"%s","amount":12.34,"currency":"%s","imageUrl":"/items/de-camera.jpg"}' "$TITLE" "$CURRENCY")"
UPDATE_BODY="$(printf '{"title":"%s","amount":23.45,"currency":"%s","imageUrl":null}' "$UPDATED_TITLE" "$CURRENCY")"

health_status="$(curl -sS -o /dev/null -w '%{http_code}' "$CATALOG/health")"
assert_status 200 "$health_status" "catalog health"
echo "ok  catalog health                 200"

# AC-2: token yok → 401 auth.unauthenticated.
unauth_status="$(call unauthenticated -X POST "$CATALOG/api/vendor/items" \
  -H 'Content-Type: application/json' \
  -H "X-Market: $MARKET" \
  --data "$CREATE_BODY")"
assert_status 401 "$unauth_status" "unauthenticated" "$TMP_DIR/unauthenticated.json"
assert_code unauthenticated auth.unauthenticated
echo "ok  token'sız                    401 auth.unauthenticated"

# AC-2: customer rolü → 403 auth.forbidden.
customer_status="$(call customer -X POST "$CATALOG/api/vendor/items" \
  -H 'Content-Type: application/json' \
  -H "X-Market: $MARKET" \
  -H "Authorization: Bearer $CUSTOMER_TOKEN" \
  --data "$CREATE_BODY")"
assert_status 403 "$customer_status" "customer" "$TMP_DIR/customer.json"
assert_code customer auth.forbidden
echo "ok  customer token                403 auth.forbidden"

# AC-3: vendor create 201; vendorId token sub'ından, market başlıktan.
create_status="$(call create -X POST "$CATALOG/api/vendor/items" \
  -H 'Content-Type: application/json' \
  -H "X-Market: $MARKET" \
  -H "Authorization: Bearer $VENDOR_TOKEN" \
  --data "$CREATE_BODY")"
assert_status 201 "$create_status" "create" "$TMP_DIR/create.json"

ITEM_ID="$(json_id create)"
[[ -n "$ITEM_ID" ]] || fail "create: yanıtta id yok"

created_vendor="$(jq -r '.vendorId // empty' "$TMP_DIR/create.json")"
[[ "$created_vendor" == "$VENDOR_ID" ]] \
  || fail "create: vendorId '$VENDOR_ID' değil: $created_vendor"
[[ "$(jq -r '.market // empty' "$TMP_DIR/create.json")" == "$MARKET" ]] \
  || fail "create: market '$MARKET' değil: $(cat "$TMP_DIR/create.json")"
echo "ok  vendor create                  201 id=$ITEM_ID"

# Public liste: yeni ürün anonim GET'te görünür.
public_list_status="$(call public-list "$CATALOG/api/items?pageSize=100" \
  -H "X-Market: $MARKET")"
assert_status 200 "$public_list_status" "public-list" "$TMP_DIR/public-list.json"
jq -e --arg id "$ITEM_ID" '.items | any(.id == $id)' "$TMP_DIR/public-list.json" >/dev/null \
  || fail "public list: yeni ürün görünmüyor ($ITEM_ID)"
echo "ok  public liste                  200 ürün görünür"

# AC-8: vendor kendi listesinde görür.
vendor_list_status="$(call vendor-list "$CATALOG/api/vendor/items?pageSize=100" \
  -H "X-Market: $MARKET" \
  -H "Authorization: Bearer $VENDOR_TOKEN")"
assert_status 200 "$vendor_list_status" "vendor-list" "$TMP_DIR/vendor-list.json"
jq -e --arg id "$ITEM_ID" '.items | any(.id == $id)' "$TMP_DIR/vendor-list.json" >/dev/null \
  || fail "vendor list: yeni ürün görünmüyor ($ITEM_ID)"
echo "ok  vendor liste                  200 ürün görünür"

# AC-6: update 200.
update_status="$(call update -X PUT "$CATALOG/api/vendor/items/$ITEM_ID" \
  -H 'Content-Type: application/json' \
  -H "X-Market: $MARKET" \
  -H "Authorization: Bearer $VENDOR_TOKEN" \
  --data "$UPDATE_BODY")"
assert_status 200 "$update_status" "update" "$TMP_DIR/update.json"
[[ "$(jq -r '.title // empty' "$TMP_DIR/update.json")" == "$UPDATED_TITLE" ]] \
  || fail "update: başlık güncellenmedi: $(cat "$TMP_DIR/update.json")"
echo "ok  vendor update                  200 başlık güncel"

# AC-7: delete 204.
delete_status="$(call delete -X DELETE "$CATALOG/api/vendor/items/$ITEM_ID" \
  -H "X-Market: $MARKET" \
  -H "Authorization: Bearer $VENDOR_TOKEN")"
assert_status 204 "$delete_status" "delete"
echo "ok  vendor delete                  204"

# AC-7: public detay 404 item.not_found.
public_detail_status="$(call public-detail "$CATALOG/api/items/$ITEM_ID" \
  -H "X-Market: $MARKET")"
assert_status 404 "$public_detail_status" "public-detail" "$TMP_DIR/public-detail.json"
assert_code public-detail item.not_found
echo "ok  public detay                   404 item.not_found"

# AC-9: BFF oturumsuz 401.
bff_status="$(call bff "$WEB/api/seller/items" \
  -H "X-Market: $MARKET")"
assert_status 401 "$bff_status" "bff" "$TMP_DIR/bff.json"
assert_code bff auth.unauthenticated
echo "ok  BFF oturumsuz                 401 auth.unauthenticated"

# AC-7: ikinci delete 404.
second_delete_status="$(call second-delete -X DELETE "$CATALOG/api/vendor/items/$ITEM_ID" \
  -H "X-Market: $MARKET" \
  -H "Authorization: Bearer $VENDOR_TOKEN")"
assert_status 404 "$second_delete_status" "second-delete" "$TMP_DIR/second-delete.json"
assert_code second-delete item.not_found
echo "ok  ikinci delete                  404 item.not_found"

echo "SMOKE PASS"
