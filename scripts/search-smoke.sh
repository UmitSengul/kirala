#!/usr/bin/env bash
# P4-C Search smoke (paket §2.6, spec 0008 AC-11/12/13/14). Compose "search" servisi ayaktayken
# host'tan koşulur; tekrar koşuya dayanıklıdır (yalnız okuma, seed verisi sabit).
#
#   docker compose -f deploy/compose/compose.yaml --profile single up -d
#   docker compose -f deploy/compose/compose.yaml ps          # search healthy olmalı
#   scripts/search-smoke.sh
#
# Beklenen: health 200 → DE indeksi dolar (backfill) → q=kamera DE'de sonuç var →
#           aynı sorgu US'te DE ürünü döndürmez → q= pazarın tümünü döner →
#           page=0 400 request.invalid → bilinmeyen pazar 400 market.invalid →
#           DE detay 200 / US'te aynı detay 404 item.not_found.
#
# NOT: docker sandbox'ta yok; bu betik lead tarafından desktop'ta koşulacak.
set -euo pipefail

BASE_URL="${BASE_URL:-http://localhost:5086}"

# DE pazarındaki sabit seed ürün (CatalogSeed: "Kamera", 45.00 EUR).
DE_CAMERA_ID="${DE_CAMERA_ID:-11111111-1111-1111-1111-111111111101}"

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

fail() {
  echo "FAIL: $*" >&2
  exit 1
}

assert_status() {
  local expected="$1" actual="$2" step="$3" body_file="${4:-}"
  if [[ "$actual" != "$expected" ]]; then
    if [[ -n "$body_file" && -f "$body_file" ]]; then
      fail "$step: beklenen HTTP $expected, gelen $actual (gövde: $(cat "$body_file"))"
    fi
    fail "$step: beklenen HTTP $expected, gelen $actual"
  fi
}

# call <ad> <curl argümanları...> → HTTP durum kodunu yazar, gövdeyi $TMP_DIR/<ad>.json'a bırakır.
call() {
  local name="$1"
  shift
  curl -sS -o "$TMP_DIR/$name.json" -w '%{http_code}' "$@"
}

json_total_count() {
  local value
  value="$(grep -o '"totalCount":[0-9]*' "$1" | head -n 1 | cut -d ':' -f 2 || true)"
  echo "${value:-0}"
}

json_code() {
  grep -o '"code":"[^"]*"' "$1" | head -n 1 | cut -d '"' -f 4 || true
}

health_status="$(call health "$BASE_URL/health")"
assert_status 200 "$health_status" "health" "$TMP_DIR/health.json"
echo "ok  health                 200"

# Backfill/consumer asenkron: indeks dolana kadar kısa aralıklarla bekle (en fazla 60 sn).
DE_TOTAL=0
for ((attempt = 1; attempt <= 60; attempt++)); do
  status="$(call de-index "$BASE_URL/api/search/items?page=1&pageSize=1" -H 'X-Market: DE')"
  if [[ "$status" == "200" ]]; then
    DE_TOTAL="$(json_total_count "$TMP_DIR/de-index.json")"
    if [[ "$DE_TOTAL" -ge 1 ]]; then
      break
    fi
  fi
  sleep 1
done
[[ "$DE_TOTAL" -ge 1 ]] || fail "DE indeksi 60 sn içinde dolmadı (backfill/consumer çalışıyor mu?)"
echo "ok  DE indeksi            totalCount=$DE_TOTAL"

camera_status="$(call de-camera "$BASE_URL/api/search/items?q=kamera&page=1&pageSize=20" -H 'X-Market: DE')"
assert_status 200 "$camera_status" "q=kamera (DE)" "$TMP_DIR/de-camera.json"
DE_CAMERA_TOTAL="$(json_total_count "$TMP_DIR/de-camera.json")"
[[ "$DE_CAMERA_TOTAL" -ge 1 ]] \
  || fail "q=kamera (DE): sonuç yok: $(cat "$TMP_DIR/de-camera.json")"
grep -q "\"id\":\"$DE_CAMERA_ID\"" "$TMP_DIR/de-camera.json" \
  || fail "q=kamera (DE): seed kamera ($DE_CAMERA_ID) sonuçta yok: $(cat "$TMP_DIR/de-camera.json")"
grep -q '"marketId":"DE"' "$TMP_DIR/de-camera.json" \
  || fail "q=kamera (DE): DE ürünü yok: $(cat "$TMP_DIR/de-camera.json")"
echo "ok  q=kamera (DE)         totalCount=$DE_CAMERA_TOTAL (seed kamera var)"

us_camera_status="$(call us-camera "$BASE_URL/api/search/items?q=kamera&page=1&pageSize=20" -H 'X-Market: US')"
assert_status 200 "$us_camera_status" "q=kamera (US)" "$TMP_DIR/us-camera.json"
if grep -q '"marketId":"DE"' "$TMP_DIR/us-camera.json"; then
  fail "q=kamera (US): DE ürünü sızdı: $(cat "$TMP_DIR/us-camera.json")"
fi
if grep -q "\"id\":\"$DE_CAMERA_ID\"" "$TMP_DIR/us-camera.json"; then
  fail "q=kamera (US): DE seed kamera sızdı: $(cat "$TMP_DIR/us-camera.json")"
fi
echo "ok  q=kamera (US)         DE ürünü yok (totalCount=$(json_total_count "$TMP_DIR/us-camera.json"))"

# AC-12: q boş/verilmezse pazarın tümü döner (q= → 200 + DE toplamı).
empty_query_status="$(call de-all "$BASE_URL/api/search/items?q=&page=1&pageSize=50" -H 'X-Market: DE')"
assert_status 200 "$empty_query_status" "q= (DE)" "$TMP_DIR/de-all.json"
DE_ALL_TOTAL="$(json_total_count "$TMP_DIR/de-all.json")"
[[ "$DE_ALL_TOTAL" -eq "$DE_TOTAL" ]] \
  || fail "q= (DE): pazarın tümü beklenirdi ($DE_ALL_TOTAL != $DE_TOTAL): $(cat "$TMP_DIR/de-all.json")"
if grep -q '"items":\[\]' "$TMP_DIR/de-all.json"; then
  fail "q= (DE): boş liste döndü (pazarın tümü beklenirdi)"
fi
echo "ok  q= (DE)               totalCount=$DE_ALL_TOTAL (pazarın tümü)"

page_zero_status="$(call page-zero "$BASE_URL/api/search/items?page=0" -H 'X-Market: DE')"
assert_status 400 "$page_zero_status" "page=0" "$TMP_DIR/page-zero.json"
[[ "$(json_code "$TMP_DIR/page-zero.json")" == "request.invalid" ]] \
  || fail "page=0: code request.invalid değil: $(cat "$TMP_DIR/page-zero.json")"
echo "ok  page=0                400 request.invalid"

unknown_market_status="$(call unknown-market "$BASE_URL/api/search/items?q=kamera" -H 'X-Market: GB')"
assert_status 400 "$unknown_market_status" "X-Market: GB" "$TMP_DIR/unknown-market.json"
[[ "$(json_code "$TMP_DIR/unknown-market.json")" == "market.invalid" ]] \
  || fail "X-Market: GB: code market.invalid değil: $(cat "$TMP_DIR/unknown-market.json")"
echo "ok  X-Market: GB          400 market.invalid"

de_detail_status="$(call de-detail "$BASE_URL/api/search/items/$DE_CAMERA_ID" -H 'X-Market: DE')"
assert_status 200 "$de_detail_status" "detay (DE)" "$TMP_DIR/de-detail.json"
grep -q "\"id\":\"$DE_CAMERA_ID\"" "$TMP_DIR/de-detail.json" \
  || fail "detay (DE): kimlik yanlış: $(cat "$TMP_DIR/de-detail.json")"
echo "ok  detay (DE)            200"

us_detail_status="$(call us-detail "$BASE_URL/api/search/items/$DE_CAMERA_ID" -H 'X-Market: US')"
assert_status 404 "$us_detail_status" "detay (US)" "$TMP_DIR/us-detail.json"
[[ "$(json_code "$TMP_DIR/us-detail.json")" == "item.not_found" ]] \
  || fail "detay (US): code item.not_found değil: $(cat "$TMP_DIR/us-detail.json")"
echo "ok  detay (US)            404 item.not_found"

echo "SMOKE PASS"
