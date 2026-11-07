#!/usr/bin/env bash
# P2-B — kirala realm smoke testi (idempotent kurulum + doğrulama).
#
# Kullanım:
#   KC_URL=https://10.200.0.2:8443 \
#   KC_ADMIN_PASSWORD=... \
#   CA_FILE=deploy/certs/ca.crt \
#   ./scripts/keycloak-smoke.sh
#
# Ortam değişkenleri:
#   KC_URL             varsayılan https://10.200.0.2:8443 (P12-A: Keycloak HTTPS)
#   CA_FILE            varsayılan <repo>/deploy/certs/ca.crt; zorunlu, tüm Keycloak
#                      çağrıları --cacert ile doğrulanır (`-k` yasak)
#   KC_ADMIN_USER      varsayılan admin
#   KC_ADMIN_PASSWORD  varsayılan admin (gerçek ortamda env ile geçin)
#   KC_DEMO_PASSWORD   varsayılan kirala_dev
#   REALM_FILE         varsayılan infra/keycloak/realm-kirala.json
#   COMPOSE_ENV_FILE   servis secret'ları için compose .env yolu
#                      (varsayılan deploy/compose/.env; P9/#37)
#   KEYCLOAK_BOOKING_PAYMENT_SECRET
#                      booking-payment istemcisinin secret'ı; shell env öncelikli,
#                      yoksa compose .env'den okunur; ikisi farklıysa uyarı basılır.
#                      Hiçbiri yoksa mevcut secret korunur. Secret hiçbir zaman
#                      ekrana yazılmaz.
#   KEYCLOAK_BOOKING_AVAILABILITY_SECRET
#                      booking-availability istemcisinin secret'ı; kaynak kuralları
#                      yukarıdakiyle aynıdır. Secret hiçbir zaman ekrana yazılmaz.
#
# Sır politikası: admin/demo şifreleri yalnız env'den okunur; hiçbir sır dosyaya
# yazılmaz. `kirala-smoke` istemcisinin secret'ı JSON'da yoktur — Keycloak üretir,
# script çalışma anında admin API'den okur.
set -euo pipefail

KC_URL="${KC_URL:-https://10.200.0.2:8443}"
KC_ADMIN_USER="${KC_ADMIN_USER:-admin}"
KC_ADMIN_PASSWORD="${KC_ADMIN_PASSWORD:-admin}"
KC_DEMO_PASSWORD="${KC_DEMO_PASSWORD:-kirala_dev}"

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
REALM_FILE="${REALM_FILE:-$ROOT/infra/keycloak/realm-kirala.json}"
COMPOSE_ENV_FILE="${COMPOSE_ENV_FILE:-$ROOT/deploy/compose/.env}"
CA_FILE="${CA_FILE:-$ROOT/deploy/certs/ca.crt}"
BASE="${KC_URL%/}"

[[ -f "$REALM_FILE" ]] || { echo "✗ realm dosyası yok: $REALM_FILE" >&2; exit 1; }

# P12-A (D-P12A-5): Keycloak HTTPS; dev CA zorunlu. Eksik CA'da sessiz düşüş yok, `-k` yasak.
if [[ ! -r "$CA_FILE" ]]; then
  echo "✗ CA dosyası okunamıyor: $CA_FILE" >&2
  echo "  CA_FILE ile dev CA'yı verin (örn. deploy/certs/ca.crt); -k/insecure kullanılmaz." >&2
  exit 1
fi

# Tüm Keycloak çağrıları aynı CA ile doğrulanır (P12-A).
kc_curl() {
  curl -sS --cacert "$CA_FILE" "$@"
}

REALM="$(jq -r '.realm' "$REALM_FILE")"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

ok()  { printf '✓ %s\n' "$*"; }
die() { printf '✗ %s\n' "$*" >&2; exit 1; }

# P9 (#37/D-P9-4): compose .env'den yalnız düz `KEY=value` okur. `source`/`eval` yok.
# Yorum ve boş satır atlanır; `export ` öneki ile tek/çift tırnak tolere edilir.
# Değer yalnız çağırana döner; burada ekrana yazılmaz.
read_env_file_value() {
  local key="${1:-}" line k v found=0
  [[ -n "$key" && -f "$COMPOSE_ENV_FILE" && -r "$COMPOSE_ENV_FILE" ]] || return 1

  while IFS= read -r line || [[ -n "$line" ]]; do
    line="${line%$'\r'}"
    line="${line#"${line%%[![:space:]]*}"}"
    [[ -z "$line" || "$line" == \#* ]] && continue
    if [[ "$line" == export[[:space:]]* ]]; then
      line="${line#export}"
      line="${line#"${line%%[![:space:]]*}"}"
    fi
    [[ "$line" == *=* ]] || continue
    k="${line%%=*}"
    k="${k%"${k##*[![:space:]]}"}"
    [[ "$k" == "$key" ]] || continue
    v="${line#*=}"
    case "$v" in
      \"*\") v="${v:1:${#v}-2}" ;;
      \'*\') v="${v:1:${#v}-2}" ;;
    esac
    # Compose .env ile uyum: aynı anahtar birden çok kez geçerse son değer kazanır.
    found=1
  done < "$COMPOSE_ENV_FILE"

  [[ "$found" -eq 1 ]] || return 1
  printf '%s\n' "$v"
  return 0
}

# P9 (#37/D-P9-3): secret kaynağı — shell env → compose .env → yok.
# Sonucu RESOLVED_SECRET / RESOLVED_SECRET_SOURCE taşır; değer hiçbir zaman yazdırılmaz.
resolve_secret() {
  local name="${1:-}" env_value file_value
  env_value="${!name-}"
  file_value="$(read_env_file_value "$name" || true)"

  if [[ -n "$env_value" ]]; then
    if [[ -n "$file_value" && "$file_value" != "$env_value" ]]; then
      ok "uyarı: $name env ile compose.env'de farklı; env kullanılıyor"
    fi
    RESOLVED_SECRET="$env_value"
    RESOLVED_SECRET_SOURCE="env"
    return 0
  fi

  if [[ -n "$file_value" ]]; then
    ok "secret kaynağı: compose.env ($name)"
    RESOLVED_SECRET="$file_value"
    RESOLVED_SECRET_SOURCE="compose.env"
    return 0
  fi

  RESOLVED_SECRET=""
  RESOLVED_SECRET_SOURCE=""
  if [[ -f "$COMPOSE_ENV_FILE" ]]; then
    ok "uyarı: $name env'de yok ve compose.env içinde de yok; mevcut secret korunuyor"
  else
    ok "uyarı: $name env'de yok ve compose .env bulunamadı ($COMPOSE_ENV_FILE); mevcut secret korunuyor"
  fi
  return 0
}

# COMPOSE_ENV_FILE yoksa sessiz geçme: tek satır uyarı (env ile devam edilir).
if [[ ! -f "$COMPOSE_ENV_FILE" ]]; then
  ok "uyarı: compose .env bulunamadı: $COMPOSE_ENV_FILE — secret kaynağı yalnız env"
elif [[ ! -r "$COMPOSE_ENV_FILE" ]]; then
  ok "uyarı: compose .env okunamıyor: $COMPOSE_ENV_FILE — secret kaynağı yalnız env"
fi

last_error() {
  jq -r '.errorMessage // .error_description // .error // empty' "$tmp/body" 2>/dev/null || true
}

# JWT payload'ını (base64url) çözer; token ekrana yazılmaz.
decode_jwt_payload() {
  local token="$1" payload_b64
  payload_b64="$(cut -d. -f2 <<<"$token")"
  payload_b64="${payload_b64//-/+}"
  payload_b64="${payload_b64//_//}"
  case $(( ${#payload_b64} % 4 )) in
    2) payload_b64+="==" ;;
    3) payload_b64+="=" ;;
  esac
  base64 -d <<<"$payload_b64" 2>/dev/null
}

# req METHOD PATH [JSON] — yanıt gövdesi $tmp/body, HTTP kodu $status.
status=""
req() {
  local method="$1" path="$2" data="${3:-}"
  local curl_args=(-sS -X "$method" -H "Authorization: Bearer $admin_token" -o "$tmp/body" -w '%{http_code}')
  if [[ -n "$data" ]]; then
    curl_args+=(-H 'Content-Type: application/json' --data-binary "$data")
  fi
  status="$(kc_curl "${curl_args[@]}" "$BASE$path")" || die "Keycloak'a erişilemedi: $method $path"
}

ok "hedef: $BASE (realm: $REALM)"

# 1) Admin token (master / admin-cli)
admin_resp="$(kc_curl -X POST "$BASE/realms/master/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=password' \
  --data-urlencode 'client_id=admin-cli' \
  --data-urlencode "username=$KC_ADMIN_USER" \
  --data-urlencode "password=$KC_ADMIN_PASSWORD")"
admin_token="$(jq -r '.access_token // empty' <<<"$admin_resp")"
[[ -n "$admin_token" ]] || die "admin token alınamadı (kullanıcı: $KC_ADMIN_USER): $(jq -r '.error_description // .error // "yanıt yok"' <<<"$admin_resp" 2>/dev/null || true)"
ok "admin token alındı (master/admin-cli)"

# 2) Realm: yoksa POST, varsa PUT (idempotent).
realm_json="$(cat "$REALM_FILE")"
req GET "/admin/realms/$REALM"
case "$status" in
  200)
    req PUT "/admin/realms/$REALM" "$realm_json"
    [[ "$status" == "204" ]] || die "realm güncellenemedi (HTTP $status): $(last_error)"
    ok "realm '$REALM' güncellendi (PUT)"
    ;;
  404)
    req POST "/admin/realms" "$realm_json"
    [[ "$status" == "201" ]] || die "realm oluşturulamadı (HTTP $status): $(last_error)"
    ok "realm '$REALM' oluşturuldu (POST)"
    ;;
  *)
    die "realm sorgusu beklenmeyen HTTP kodu döndü: $status"
    ;;
esac

# 2a) P20-A (D-P25-2): realm rolünü garanti et. Mevcut realm'de yeni JSON rolü (vendor) PUT ile
# oluşmaz; kullanıcı rol eşlemesi "realm rolü bulunamadı" diye durmasın diye eksikse POST edilir.
ensure_realm_roles() {
  local role body
  mapfile -t realm_roles < <(jq -r '.roles.realm[]?.name' "$REALM_FILE")
  [[ "${#realm_roles[@]}" -gt 0 ]] || die "realm JSON'da rol tanımı yok"
  for role in "${realm_roles[@]}"; do
    req GET "/admin/realms/$REALM/roles/$role"
    case "$status" in
      200) ok "realm rolü hazır: $role" ;;
      404)
        body="$(jq -c --arg r "$role" '.roles.realm[] | select(.name == $r)' "$REALM_FILE")"
        req POST "/admin/realms/$REALM/roles" "$body"
        [[ "$status" == "201" ]] || die "realm rolü oluşturulamadı: $role (HTTP $status): $(last_error)"
        ok "realm rolü oluşturuldu: $role"
        ;;
      *) die "realm rolü sorgusu başarısız: $role (HTTP $status)" ;;
    esac
  done
}

ensure_realm_roles

# 2b) P12-B/INC-52: realm PUT, MEVCUT istemcilerin alt nesnelerini (redirectUris, webOrigins,
# attributes) güncellemez; yalnız taze import'ta JSON'dan gelir. Bu yüzden `kirala-web` istemcisini
# JSON temsilinden açıkça PUT ile senkronla. Secret'ı olan istemciler burada ellenmez.
sync_realm_client() {
  local client_id="$1" body uuid
  body="$(jq -c --arg id "$client_id" '.clients[]? | select(.clientId == $id)' "$REALM_FILE")"
  if [[ -z "$body" || "$body" == "null" ]]; then
    ok "uyarı: $client_id realm JSON'da yok; senkron atlandı"
    return 0
  fi
  req GET "/admin/realms/$REALM/clients?clientId=$client_id"
  [[ "$status" == "200" ]] || die "$client_id sorgusu başarısız (HTTP $status)"
  uuid="$(jq -r '.[0].id // empty' "$tmp/body")"
  if [[ -z "$uuid" ]]; then
    ok "uyarı: $client_id mevcut değil; senkron atlandı (taze import bekleniyor)"
    return 0
  fi
  req PUT "/admin/realms/$REALM/clients/$uuid" "$body"
  [[ "$status" == "204" ]] || die "$client_id senkronu başarısız (HTTP $status): $(last_error)"
  ok "$client_id: redirect/webOrigins/attribute'lar JSON'dan senkronlandı"
}

sync_realm_client kirala-web

# 3) Kullanıcılar: eksikse oluştur, rolünü garanti et, şifreyi env'den ayarla.
mapfile -t usernames < <(jq -r '.users[]?.username' "$REALM_FILE")
[[ "${#usernames[@]}" -gt 0 ]] || die "realm JSON'da kullanıcı tanımı yok"

for username in "${usernames[@]}"; do
  role="$(jq -r --arg u "$username" '.users[] | select(.username == $u) | .realmRoles[0] // empty' "$REALM_FILE")"
  [[ -n "$role" ]] || die "kullanıcı için realm rolü tanımsız: $username"
  enc="$(jq -rn --arg v "$username" '$v | @uri')"

  req GET "/admin/realms/$REALM/users?username=$enc&exact=true"
  [[ "$status" == "200" ]] || die "kullanıcı sorgusu başarısız ($username, HTTP $status)"
  user_id="$(jq -r '.[0].id // empty' "$tmp/body")"

  if [[ -z "$user_id" ]]; then
    user_body="$(jq -c --arg u "$username" '.users[] | select(.username == $u) | del(.realmRoles)' "$REALM_FILE")"
    req POST "/admin/realms/$REALM/users" "$user_body"
    [[ "$status" == "201" ]] || die "kullanıcı oluşturulamadı ($username, HTTP $status): $(last_error)"
    req GET "/admin/realms/$REALM/users?username=$enc&exact=true"
    user_id="$(jq -r '.[0].id // empty' "$tmp/body")"
    [[ -n "$user_id" ]] || die "oluşturulan kullanıcı bulunamadı: $username"
    ok "kullanıcı oluşturuldu: $username"
  fi

  # Rol eşlemesini garanti et (import sırası/var olan realm fark etmez).
  req GET "/admin/realms/$REALM/roles/$role"
  [[ "$status" == "200" ]] || die "realm rolü bulunamadı: $role"
  role_json="$(jq -c . "$tmp/body")"
  req GET "/admin/realms/$REALM/users/$user_id/role-mappings/realm"
  [[ "$status" == "200" ]] || die "rol eşlemesi okunamadı ($username, HTTP $status)"
  if ! jq -e --arg r "$role" 'map(.name) | index($r)' "$tmp/body" >/dev/null; then
    req POST "/admin/realms/$REALM/users/$user_id/role-mappings/realm" "[$role_json]"
    [[ "$status" == "204" ]] || die "rol atanamadı ($username/$role, HTTP $status): $(last_error)"
  fi

  pw_body="$(jq -cn --arg v "$KC_DEMO_PASSWORD" '{type: "password", value: $v, temporary: false}')"
  req PUT "/admin/realms/$REALM/users/$user_id/reset-password" "$pw_body"
  [[ "$status" == "204" ]] || die "şifre ayarlanamadı ($username, HTTP $status): $(last_error)"
  ok "kullanıcı hazır: $username (rol: $role, şifre env'den)"
done

# 4) kirala-smoke secret'ını çalışma anında oku (repoda secret yok).
req GET "/admin/realms/$REALM/clients?clientId=kirala-smoke"
[[ "$status" == "200" ]] || die "istemci sorgusu başarısız (HTTP $status)"
smoke_client_id="$(jq -r '.[0].id // empty' "$tmp/body")"
[[ -n "$smoke_client_id" ]] || die "istemci bulunamadı: kirala-smoke"

req GET "/admin/realms/$REALM/clients/$smoke_client_id/client-secret"
if [[ "$status" == "200" ]]; then
  smoke_secret="$(jq -r '.value // empty' "$tmp/body")"
else
  smoke_secret=""
fi
if [[ -z "$smoke_secret" ]]; then
  req POST "/admin/realms/$REALM/clients/$smoke_client_id/client-secret"
  [[ "$status" == "200" ]] || die "istemci secret'ı üretilemedi (HTTP $status): $(last_error)"
  smoke_secret="$(jq -r '.value // empty' "$tmp/body")"
fi
[[ -n "$smoke_secret" ]] || die "kirala-smoke secret boş"
ok "istemci secret okundu: kirala-smoke"

# 4b) P6-C1/C2: `service` realm rolü + servis istemcileri (idempotent).
req GET "/admin/realms/$REALM/roles/service"
if [[ "$status" == "200" ]]; then
  ok "realm rolü hazır: service"
elif [[ "$status" == "404" ]]; then
  req POST "/admin/realms/$REALM/roles" \
    '{"name":"service","description":"Servis hesabı (client-credentials); iç API çağrıları"}'
  [[ "$status" == "201" ]] || die "service rolü oluşturulamadı (HTTP $status): $(last_error)"
  ok "realm rolü oluşturuldu: service"
else
  die "service rolü sorgusu beklenmeyen HTTP kodu: $status"
fi

# ensure_service_client CLIENT_ID AUDIENCE SECRET_VAR — istemciyi yoksa oluşturur, varsa günceller;
# secret'ı shell env veya compose .env'den yazar (ikisi de yoksa mevcut korunur), service rolünü
# atar ve client_credentials token'ında aud + service rolünü doğrular. Secret ekrana yazılmaz.
# INC-48: Keycloak'ta `PUT /clients/{id}/client-secret` diye bir uç YOKTUR (404 döner).
# Belirli bir secret'ı yazmanın yolu client temsilini kısmi güncellemektir (`PUT /clients/{id}` + `secret`).
ensure_service_client() {
  local client_id="$1"
  local audience="$2"
  local secret_var="$3"
  local client_json client_uuid secret_value secret_body service_account_id service_role_json
  local client_token_resp client_token client_payload

  client_json="$(jq -c --arg c "$client_id" '.clients[] | select(.clientId == $c)' "$REALM_FILE")"
  [[ -n "$client_json" && "$client_json" != "null" ]] \
    || die "realm JSON'da $client_id istemcisi yok"

  req GET "/admin/realms/$REALM/clients?clientId=$client_id"
  [[ "$status" == "200" ]] || die "$client_id sorgusu başarısız (HTTP $status)"
  client_uuid="$(jq -r '.[0].id // empty' "$tmp/body")"

  if [[ -z "$client_uuid" ]]; then
    req POST "/admin/realms/$REALM/clients" "$client_json"
    [[ "$status" == "201" ]] || die "$client_id oluşturulamadı (HTTP $status): $(last_error)"
    req GET "/admin/realms/$REALM/clients?clientId=$client_id"
    client_uuid="$(jq -r '.[0].id // empty' "$tmp/body")"
    [[ -n "$client_uuid" ]] || die "$client_id oluşturuldu ama bulunamadı"
    ok "istemci oluşturuldu: $client_id"
  else
    req PUT "/admin/realms/$REALM/clients/$client_uuid" "$client_json"
    [[ "$status" == "204" ]] || die "$client_id güncellenemedi (HTTP $status): $(last_error)"
    ok "istemci güncellendi: $client_id"
  fi

  # P9 (#37): secret kaynağı shell env → compose .env; ikisi de yoksa mevcut secret korunur.
  # resolve_secret kaynağı/uyarıyı yazar, değeri yalnız RESOLVED_SECRET'e bırakır.
  resolve_secret "$secret_var"
  secret_value="$RESOLVED_SECRET"
  if [[ -n "$secret_value" ]]; then
    secret_body="$(jq -cn --arg v "$secret_value" '{secret: $v}')"
    req PUT "/admin/realms/$REALM/clients/$client_uuid" "$secret_body"
    [[ "$status" == "204" ]] || die "$client_id secret ayarlanamadı (HTTP $status): $(last_error)"
    ok "istemci secret'ı ayarlandı: $client_id (kaynak: $RESOLVED_SECRET_SOURCE)"
  fi

  req GET "/admin/realms/$REALM/clients/$client_uuid/client-secret"
  if [[ "$status" == "200" ]]; then
    secret_value="$(jq -r '.value // empty' "$tmp/body")"
  else
    secret_value=""
  fi
  if [[ -z "$secret_value" ]]; then
    req POST "/admin/realms/$REALM/clients/$client_uuid/client-secret"
    [[ "$status" == "200" ]] || die "$client_id secret'ı üretilemedi (HTTP $status): $(last_error)"
    secret_value="$(jq -r '.value // empty' "$tmp/body")"
  fi
  [[ -n "$secret_value" ]] || die "$client_id secret boş"

  # Service account'a `service` rolünü garanti et.
  req GET "/admin/realms/$REALM/clients/$client_uuid/service-account-user"
  [[ "$status" == "200" ]] || die "$client_id service account bulunamadı (HTTP $status)"
  service_account_id="$(jq -r '.id // empty' "$tmp/body")"
  [[ -n "$service_account_id" ]] || die "$client_id service account id boş"

  req GET "/admin/realms/$REALM/roles/service"
  service_role_json="$(jq -c . "$tmp/body")"
  req GET "/admin/realms/$REALM/users/$service_account_id/role-mappings/realm"
  [[ "$status" == "200" ]] || die "service account rol eşlemesi okunamadı ($client_id, HTTP $status)"
  if ! jq -e 'map(.name) | index("service")' "$tmp/body" >/dev/null; then
    req POST "/admin/realms/$REALM/users/$service_account_id/role-mappings/realm" "[$service_role_json]"
    [[ "$status" == "204" ]] || die "service rolü atanamadı ($client_id, HTTP $status): $(last_error)"
  fi
  ok "service hesabına 'service' rolü verildi: $client_id"

  # İstemci ayarlarını doğrula.
  req GET "/admin/realms/$REALM/clients?clientId=$client_id"
  jq -e '.[0] | (.publicClient == false) and (.serviceAccountsEnabled == true)
    and (.standardFlowEnabled == false) and (.directAccessGrantsEnabled == false)' "$tmp/body" >/dev/null \
    || die "$client_id ayarları hatalı: confidential + service account, standart/direct flow kapalı bekleniyor"
  ok "$client_id: confidential, service account açık, standart/direct flow kapalı"

  # Client-credentials + JWT: aud ⊇ <audience>, roles ⊇ service.
  client_token_resp="$(kc_curl -X POST "$BASE/realms/$REALM/protocol/openid-connect/token" \
    -H 'Content-Type: application/x-www-form-urlencoded' \
    --data-urlencode 'grant_type=client_credentials' \
    --data-urlencode "client_id=$client_id" \
    --data-urlencode "client_secret=$secret_value")"
  client_token="$(jq -r '.access_token // empty' <<<"$client_token_resp")"
  [[ -n "$client_token" ]] \
    || die "$client_id client_credentials başarısız: $(jq -r '.error_description // .error // "yanıt yok"' <<<"$client_token_resp" 2>/dev/null || true)"
  client_payload="$(decode_jwt_payload "$client_token")"
  [[ -n "$client_payload" ]] || die "$client_id token payload çözülemedi"

  jq -e --arg a "$audience" '(.aud // []) | if type == "array" then index($a) else . == $a end' \
    >/dev/null <<<"$client_payload" || die "$client_id token'ında aud $audience yok"
  ok "$client_id token aud içinde '$audience' var"

  jq -e '(.realm_access.roles // []) | index("service")' >/dev/null <<<"$client_payload" \
    || die "$client_id token'ında service rolü yok"
  ok "$client_id token realm_access.roles içinde 'service' var"
}

# P6-C1: Booking -> Payment; P6-C2: Booking -> Availability (D-P6C-15).
ensure_service_client booking-payment payment-api KEYCLOAK_BOOKING_PAYMENT_SECRET
ensure_service_client booking-availability availability-api KEYCLOAK_BOOKING_AVAILABILITY_SECRET

# 5) Password grant + JWT payload.
demo_user="$(jq -r '.users[] | select((.realmRoles // []) | index("customer")) | .username' "$REALM_FILE" | head -1)"
[[ -n "$demo_user" ]] || die "customer rolüne sahip kullanıcı JSON'da yok"

token_resp="$(kc_curl -X POST "$BASE/realms/$REALM/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=password' \
  --data-urlencode 'client_id=kirala-smoke' \
  --data-urlencode "client_secret=$smoke_secret" \
  --data-urlencode "username=$demo_user" \
  --data-urlencode "password=$KC_DEMO_PASSWORD" \
  --data-urlencode 'scope=openid')"
access_token="$(jq -r '.access_token // empty' <<<"$token_resp")"
[[ -n "$access_token" ]] || die "password grant başarısız ($demo_user): $(jq -r '.error_description // .error // "yanıt yok"' <<<"$token_resp" 2>/dev/null || true)"
ok "password grant başarılı: $demo_user (kirala-smoke)"

payload="$(decode_jwt_payload "$access_token")" || die "JWT payload çözülemedi"
[[ -n "$payload" ]] || die "JWT payload çözülemedi"

# 6) Assert: realm_access.roles ⊇ customer, aud ⊇ kirala-api.
jq -e --arg r "customer" '(.realm_access.roles // []) | index($r)' >/dev/null <<<"$payload" \
  || die "realm_access.roles içinde 'customer' yok"
ok "realm_access.roles içinde 'customer' var"

jq -e '(.aud // []) | if type == "array" then index("kirala-api") else . == "kirala-api" end' >/dev/null <<<"$payload" \
  || die "aud içinde 'kirala-api' yok"
ok "aud içinde 'kirala-api' var"

# 7) İstemci ayarlarının gerçekten uygulandığını doğrula.
req GET "/admin/realms/$REALM/clients?clientId=kirala-web"
[[ "$status" == "200" ]] || die "kirala-web sorgusu başarısız (HTTP $status)"
jq -e '.[0] | (.directAccessGrantsEnabled == false) and (.attributes["pkce.code.challenge.method"] == "S256")' "$tmp/body" >/dev/null \
  || die "kirala-web ayarları hatalı: direct grant kapalı + PKCE S256 bekleniyor"
ok "kirala-web: direct grant kapalı, PKCE S256"

req GET "/admin/realms/$REALM/clients?clientId=kirala-api"
[[ "$status" == "200" ]] || die "kirala-api sorgusu başarısız (HTTP $status)"
jq -e '.[0].bearerOnly == true' "$tmp/body" >/dev/null \
  || die "kirala-api bearer-only değil"
ok "kirala-api: bearer-only"

printf '\n✓ smoke tamam: realm=%s, kullanıcı=%s\n' "$REALM" "$demo_user"
