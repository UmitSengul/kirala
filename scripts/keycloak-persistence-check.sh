#!/usr/bin/env bash
# P15 — Keycloak kalıcılığı doğrulaması (AC-1…AC-4; lead desktop'ta koşar, tekrarlanabilir).
#
# Kullanım (stack ayakta; Keycloak HTTPS + dev CA):
#   CA_FILE=deploy/certs/ca.crt KC_ADMIN_PASSWORD=change_me \
#     EXPECTED_BOOKINGS=7 ./scripts/keycloak-persistence-check.sh
#
# Ortam değişkenleri:
#   CA_FILE            zorunlu; tüm Keycloak çağrıları --cacert ile doğrulanır (`-k` yasak)
#   KC_URL             varsayılan https://10.200.0.2:8443 (P12-A: Keycloak HTTPS)
#   KC_ADMIN_USER      varsayılan admin
#   KC_ADMIN_PASSWORD  varsayılan change_me (canlıda env ile geçin)
#   BOOKING_URL        varsayılan http://10.200.0.2:5080
#   EXPECTED_BOOKINGS  opsiyonel; verilirse demo satır sayısıyla eşitlik aranır (örn. 7)
#
# Kontroller:
#   1) Admin API: `kirala` realm'indeki dört dev kullanıcının ID'si, realm JSON'daki sabit
#      değerlerle aynı mı? (force-recreate / down-up / DB sıfırlama sonrası aynı `sub`'lar.)
#      Uyuşmazlıkta hangi kullanıcı olduğu yazılır ve çıkış kodu 1'dir.
#   2) `kirala-smoke` secret'ı admin API'den okunur (repoda sır yok); demo@kirala.test /
#      kirala_dev ile direct grant yapılır, GET /api/bookings çağrılır ve satır sayısı yazılır.
#
# Sır politikası: token ve secret hiçbir çıktıya yazılmaz; yalnız durum kodu, kullanıcı ID'si
# ve satır sayısı raporlanır. Bağımlılık: curl + python3 (jq gerekmez).
set -euo pipefail

KC_URL="${KC_URL:-https://10.200.0.2:8443}"
KC_ADMIN_USER="${KC_ADMIN_USER:-admin}"
KC_ADMIN_PASSWORD="${KC_ADMIN_PASSWORD:-change_me}"
BOOKING_URL="${BOOKING_URL:-http://10.200.0.2:5080}"

REALM="kirala"
BOOKING_CLIENT_ID="kirala-smoke"
DEMO_USER="demo@kirala.test"
DEMO_PASSWORD="kirala_dev"

# Paket P15 §2.4: sabit dev ID'leri (canlı değerler; realm JSON ile aynı olmalı).
EXPECTED_USER_IDS=(
  "demo@kirala.test|e7d94632-f280-4d44-aaa0-3dc9513a70a4"
  "support@kirala.test|b426c399-691e-4dbb-8bce-a56e85e847a7"
  "admin@kirala.test|2ae8bdbf-fb4f-4e2a-abfe-30d0e0d0de12"
  # P20-A: satıcı kimliği DE seed ürünlerinin vendor_id'siyle aynıdır (D-P25-1).
  "vendor@kirala.test|aaaaaaaa-0000-0000-0000-000000000001"
)

BASE="${KC_URL%/}"
BOOKING_BASE="${BOOKING_URL%/}"

ok()  { printf 'PASS: %s\n' "$*"; }
die() { printf 'FAIL: %s\n' "$*" >&2; exit 1; }

# P12-A (D-P12A-5): CA zorunlu; eksik/okunamayan CA'da sessiz düşüş ve `-k` yok.
[[ -n "${CA_FILE-}" ]] || die "CA_FILE zorunlu (örn. CA_FILE=deploy/certs/ca.crt); -k/insecure kullanılmaz"
[[ -r "$CA_FILE" ]] || die "CA dosyası okunamıyor: $CA_FILE"

command -v curl >/dev/null 2>&1 || die "curl gerekli"
command -v python3 >/dev/null 2>&1 || die "python3 gerekli"

if [[ -n "${EXPECTED_BOOKINGS-}" && ! "$EXPECTED_BOOKINGS" =~ ^[0-9]+$ ]]; then
  die "EXPECTED_BOOKINGS negatif olmayan tam sayı olmalı: '$EXPECTED_BOOKINGS'"
fi

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

# Tüm Keycloak çağrıları aynı CA ile doğrulanır (P12-A).
kc_curl() {
  curl -sS --cacert "$CA_FILE" "$@"
}

# json_field FILE KEY — JSON nesnesinden tek alanı (metin) okur; yoksa boş basar.
# jq zorunlu değil: yalnız python3 standart kütüphanesi (paket §2.4).
json_field() {
  python3 - "$1" "$2" <<'PY'
import json, sys
try:
    with open(sys.argv[1], encoding="utf-8") as fh:
        data = json.load(fh)
except (OSError, ValueError):
    print("")
    sys.exit(0)
value = data.get(sys.argv[2]) if isinstance(data, dict) else None
print("" if value is None else value)
PY
}

# json_first_id FILE — liste yanıtındaki ilk elemanın `id` alanı (kullanıcı/istemci araması).
json_first_id() {
  python3 - "$1" <<'PY'
import json, sys
try:
    with open(sys.argv[1], encoding="utf-8") as fh:
        data = json.load(fh)
except (OSError, ValueError):
    print("")
    sys.exit(0)
items = data if isinstance(data, list) else []
first = items[0] if items and isinstance(items[0], dict) else {}
print(first.get("id", "") or "")
PY
}

# json_row_count FILE — düz dizi (GET /api/bookings: BookingResponse[]) satır sayısı.
json_row_count() {
  python3 - "$1" <<'PY'
import json, sys
try:
    with open(sys.argv[1], encoding="utf-8") as fh:
        data = json.load(fh)
except (OSError, ValueError):
    sys.exit(2)
if isinstance(data, list):
    print(len(data))
    sys.exit(0)
sys.exit(3)
PY
}

# urlencode VALUE — kullanıcı adı sorgu parametresi için yüzde kodlama.
urlencode() {
  python3 -c 'import sys, urllib.parse; print(urllib.parse.quote(sys.argv[1], safe=""))' "$1"
}

ok "hedef: Keycloak $BASE (realm: $REALM), Booking $BOOKING_BASE"

# 1) Admin token (master / admin-cli); token değeri yazdırılmaz.
admin_status="$(kc_curl -o "$tmp/admin-token.json" -w '%{http_code}' \
  -X POST "$BASE/realms/master/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=password' \
  --data-urlencode 'client_id=admin-cli' \
  --data-urlencode "username=$KC_ADMIN_USER" \
  --data-urlencode "password=$KC_ADMIN_PASSWORD")" \
  || die "Keycloak'a erişilemedi: $BASE"
if [[ "$admin_status" != "200" ]]; then
  err="$(json_field "$tmp/admin-token.json" error_description)"
  [[ -n "$err" ]] || err="$(json_field "$tmp/admin-token.json" error)"
  die "admin token alınamadı (HTTP $admin_status, kullanıcı: $KC_ADMIN_USER): ${err:-yanıt yok}"
fi
admin_token="$(json_field "$tmp/admin-token.json" access_token)"
[[ -n "$admin_token" ]] || die "admin token yanıtında access_token yok"
ok "admin token alındı (master/admin-cli)"

# 2) Sabit kullanıcı ID'leri: force-recreate/down-up/DB reset sonrası aynı `sub`'lar (AC-1…AC-3).
for entry in "${EXPECTED_USER_IDS[@]}"; do
  username="${entry%%|*}"
  expected_id="${entry#*|}"
  enc="$(urlencode "$username")"

  user_status="$(kc_curl -o "$tmp/user.json" -w '%{http_code}' \
    -H "Authorization: Bearer $admin_token" \
    "$BASE/admin/realms/$REALM/users?username=$enc&exact=true")" \
    || die "kullanıcı sorgusuna erişilemedi: $username"
  [[ "$user_status" == "200" ]] || die "kullanıcı sorgusu başarısız ($username, HTTP $user_status)"

  actual_id="$(json_first_id "$tmp/user.json")"
  if [[ -z "$actual_id" ]]; then
    die "kullanıcı bulunamadı: $username (beklenen id: $expected_id)"
  fi
  if [[ "$actual_id" != "$expected_id" ]]; then
    die "kullanıcı ID uyuşmuyor: $username (beklenen $expected_id, gelen $actual_id)"
  fi
  ok "kullanıcı ID sabit: $username ($actual_id)"
done

# 3) `kirala-smoke` secret'ı çalışma anında admin API'den okunur; değer yazdırılmaz.
client_status="$(kc_curl -o "$tmp/clients.json" -w '%{http_code}' \
  -H "Authorization: Bearer $admin_token" \
  "$BASE/admin/realms/$REALM/clients?clientId=$BOOKING_CLIENT_ID")" \
  || die "istemci sorgusuna erişilemedi: $BOOKING_CLIENT_ID"
[[ "$client_status" == "200" ]] || die "istemci sorgusu başarısız ($BOOKING_CLIENT_ID, HTTP $client_status)"
client_uuid="$(json_first_id "$tmp/clients.json")"
[[ -n "$client_uuid" ]] || die "istemci bulunamadı: $BOOKING_CLIENT_ID (önce keycloak-smoke.sh)"
ok "istemci bulundu: $BOOKING_CLIENT_ID"

secret_status="$(kc_curl -o "$tmp/client-secret.json" -w '%{http_code}' \
  -H "Authorization: Bearer $admin_token" \
  "$BASE/admin/realms/$REALM/clients/$client_uuid/client-secret")" \
  || die "istemci secret okunamadı: $BOOKING_CLIENT_ID"
[[ "$secret_status" == "200" ]] \
  || die "istemci secret HTTP $secret_status: $BOOKING_CLIENT_ID (önce keycloak-smoke.sh koşun)"
client_secret="$(json_field "$tmp/client-secret.json" value)"
[[ -n "$client_secret" ]] \
  || die "istemci secret boş: $BOOKING_CLIENT_ID (önce keycloak-smoke.sh koşun)"
ok "istemci secret okundu: $BOOKING_CLIENT_ID (değer yazılmadı)"

# 4) demo direct grant: parola realm JSON'da sabittir (kirala_dev), smoke koşmadan da çalışmalı (AC-3).
grant_status="$(kc_curl -o "$tmp/grant.json" -w '%{http_code}' \
  -X POST "$BASE/realms/$REALM/protocol/openid-connect/token" \
  -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'grant_type=password' \
  --data-urlencode "client_id=$BOOKING_CLIENT_ID" \
  --data-urlencode "client_secret=$client_secret" \
  --data-urlencode "username=$DEMO_USER" \
  --data-urlencode "password=$DEMO_PASSWORD" \
  --data-urlencode 'scope=openid')" \
  || die "token uç noktasına erişilemedi: $BASE"
if [[ "$grant_status" != "200" ]]; then
  err="$(json_field "$tmp/grant.json" error_description)"
  [[ -n "$err" ]] || err="$(json_field "$tmp/grant.json" error)"
  die "direct grant başarısız ($DEMO_USER, HTTP $grant_status): ${err:-yanıt yok}"
fi
access_token="$(json_field "$tmp/grant.json" access_token)"
[[ -n "$access_token" ]] || die "direct grant yanıtında access_token yok ($DEMO_USER)"
ok "direct grant: $DEMO_USER (token yazılmadı)"

# 5) Demo rezervasyon listesi: satır sayısı; EXPECTED_BOOKINGS verilmişse eşitlik (AC-2).
booking_status="$(curl -sS -o "$tmp/bookings.json" -w '%{http_code}' \
  -H "Authorization: Bearer $access_token" \
  "$BOOKING_BASE/api/bookings")" \
  || die "Booking'e erişilemedi: $BOOKING_BASE"
[[ "$booking_status" == "200" ]] || die "GET /api/bookings başarısız (HTTP $booking_status, $DEMO_USER)"
rows="$(json_row_count "$tmp/bookings.json")" \
  || die "GET /api/bookings yanıtı beklenen dizi biçiminde değil"
ok "GET /api/bookings: $rows satır ($DEMO_USER)"

if [[ -n "${EXPECTED_BOOKINGS-}" ]]; then
  [[ "$rows" == "$EXPECTED_BOOKINGS" ]] \
    || die "satır sayısı beklenenden farklı: gelen $rows, beklenen $EXPECTED_BOOKINGS"
  ok "satır sayısı beklenen değere eşit: $rows"
fi

ok "kalıcılık kontrolleri tamam: realm=$REALM, kullanıcı ${#EXPECTED_USER_IDS[@]}/${#EXPECTED_USER_IDS[@]} sabit, bookings=$rows"
