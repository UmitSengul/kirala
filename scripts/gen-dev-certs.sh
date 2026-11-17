#!/usr/bin/env bash
# P8-A/P8-B/P10/P12-A/P12-B (borç #39/#40/#41/#42): yerel geliştirme için iç TLS sertifikaları.
#
# Üretir (CERTS_DIR altında, varsayılan deploy/certs; repoya girmez):
#   ca.key / ca.crt                — yerel CA (varsayılan 10 yıl; CERT_DAYS verilirse o gün sayısı)
#   availability.key / .crt        — sunucu sertifikası (CERT_DAYS gün, SAN DNS:availability,DNS:localhost)
#   availability.pfx               — Kestrel için PFX (parola GRPC_CERT_PASSWORD)
#   payment.key / .crt             — sunucu sertifikası (CERT_DAYS gün, SAN DNS:payment,DNS:localhost,IP:10.200.0.2)
#   payment.pfx                    — Kestrel için PFX (aynı parola: tek parola iki servis)
#   keycloak.key / .crt            — Keycloak HTTPS PEM seti (PFX **yok**; sertifika dosyası yalnız leaf)
#                                    SAN: DNS:keycloak,DNS:localhost,IP:10.200.0.2
#   web.key / .crt                 — nginx edge TLS PEM seti (PFX **yok**; sertifika dosyası yalnız leaf)
#                                    SAN: DNS:web,DNS:localhost,IP:10.200.0.2
#   booking-client.key / .crt/.pfx — iç hat mTLS **istemci** seti (P13): Booking → Availability/Payment.
#                                    EKU clientAuth (1.3.6.1.5.5.7.3.2), CN booking, SAN yok; PFX parolası
#                                    GRPC_CERT_PASSWORD (sunucu sertifikası değildir, serverAuth yok).
#
# Kullanım:
#   GRPC_CERT_PASSWORD='...' scripts/gen-dev-certs.sh
#   GRPC_CERT_PASSWORD='...' scripts/gen-dev-certs.sh --force
#   GRPC_CERT_PASSWORD='...' scripts/gen-dev-certs.sh --status
#   GRPC_CERT_PASSWORD='...' scripts/gen-dev-certs.sh --renew-before 30
#
# Dev/test ortam değişkenleri (üretimde kullanılmaz):
#   CERTS_DIR   sertifika dizini (varsayılan deploy/certs)
#   CERT_DAYS   sunucu sertifikası gün sayısı (varsayılan 397; verilirse CA da aynı gün sayısıyla
#               üretilir; verilmezse CA 3650 gün). Eşik/rotasyon testleri için.
#
# Davranış:
#   - Argümansız: eksik setleri aynı CA ile tamamlar; hepsi varsa dokunmaz (idempotent).
#   - --status: salt okunur; CA + dört sunucu seti (availability, payment, keycloak, web) + istemci
#     seti (booking-client) için CN, notAfter, kalan gün yazar (altı satır). Eksik dosya →
#     yok/eksik, bozuk dosya → bozuk; çıkış kodu 0. Keycloak ve web setlerinde PFX aranmaz
#     (key + crt yeterli); booking-client'ta PFX aranır (Booking PFX okur).
#   - --renew-before DAYS (varsayılan 30): yalnız kalan günü eşiğe eşit/altındaki setleri
#     yeniler (atomik key+crt[+pfx], SAN/EKU korunur). CA'ya dokunmaz; CA da eşiğin altındaysa
#     uyarır ve --force önerir. Yenileme yoksa "yenileme gerekmiyor" der, çıkış 0. Yenileme olduysa
#     son satır restart komutudur (Kestrel PFX'i, Booking istemci PFX'ini, Keycloak PEM'ini,
#     nginx TLS'ini açılışta yükler).
#   - --force: CA + dört sunucu seti + booking-client setini yeniden üretir; CA da değiştiği için
#     tüm taraflar (booking/payment/availability/keycloak/web + nginx) için restart hatırlatması basar.
#
# Kalan gün `openssl x509 -checkend <saniye>` ile hesaplanır (date -d yok; BSD/macOS uyumlu).
# Anahtar/parola/PFX içeriği ekrana yazılmaz; yalnız dosya adı, CN, tarih ve gün yazılır.
# GRPC_CERT_PASSWORD PFX parolasıdır ve zorunludur (--status dahil).
set -euo pipefail

cd "$(dirname "$0")/.."

certs_dir="${CERTS_DIR:-deploy/certs}"
cert_days="${CERT_DAYS:-397}"
ca_days="${CERT_DAYS:-3650}"
mode=generate
force=0
renew_before=30

usage() {
  awk 'NR > 1 && /^set -euo pipefail$/ { exit } NR > 1 { sub(/^# ?/, ""); print }' "$0"
}

usage_error() {
  echo "gen-dev-certs: $1" >&2
  echo "kullanım: GRPC_CERT_PASSWORD='...' $0 [--force | --status | --renew-before DAYS]" >&2
  exit 2
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --force)
      [[ "$mode" == generate ]] || usage_error "--force ile --status/--renew-before birlikte kullanılamaz."
      force=1
      ;;
    --status)
      [[ "$mode" == generate || "$mode" == status ]] || usage_error "--status ile --renew-before birlikte kullanılamaz."
      [[ "$force" -eq 0 ]] || usage_error "--force ile --status birlikte kullanılamaz."
      mode=status
      ;;
    --renew-before)
      if [[ $# -lt 2 ]]; then
        usage_error "--renew-before için gün değeri eksik."
      fi
      [[ "$mode" == generate || "$mode" == renew ]] || usage_error "--status ile --renew-before birlikte kullanılamaz."
      [[ "$force" -eq 0 ]] || usage_error "--force ile --renew-before birlikte kullanılamaz."
      mode=renew
      renew_before="$2"
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      usage_error "bilinmeyen argüman: $1"
      ;;
  esac
  shift
done

if [[ ! "$renew_before" =~ ^[0-9]{1,9}$ ]]; then
  usage_error "--renew-before geçersiz gün: '$renew_before' (0 veya pozitif tam sayı)."
fi
# Baştaki sıfırları temizle; aritmetikte sekizlik yorumunu önle.
renew_before=$((10#$renew_before))

if ! command -v openssl >/dev/null 2>&1; then
  echo "gen-dev-certs: openssl bulunamadı; kurun ve PATH'e ekleyin." >&2
  exit 1
fi

if [[ -z "${GRPC_CERT_PASSWORD:-}" ]]; then
  echo "gen-dev-certs: GRPC_CERT_PASSWORD zorunlu (PFX parolası); varsayılan parola yok." >&2
  exit 1
fi

ca_key="$certs_dir/ca.key"
ca_crt="$certs_dir/ca.crt"

# Her sunucu seti birlikte değerlendirilir: availability/payment key+crt+pfx; keycloak/web key+crt
# (P12-A: Keycloak PEM okur, P12-B: nginx PEM okur; PFX üretilmez).
availability_outputs=("$certs_dir/availability.key" "$certs_dir/availability.crt" "$certs_dir/availability.pfx")
payment_outputs=("$certs_dir/payment.key" "$certs_dir/payment.crt" "$certs_dir/payment.pfx")
keycloak_outputs=("$certs_dir/keycloak.key" "$certs_dir/keycloak.crt")
web_outputs=("$certs_dir/web.key" "$certs_dir/web.crt")
# P13: iç hat mTLS istemcisi (Booking). Sunucu seti değil; kendi üretim fonksiyonu vardır.
booking_client_outputs=("$certs_dir/booking-client.key" "$certs_dir/booking-client.crt" "$certs_dir/booking-client.pfx")
outputs=("$ca_key" "$ca_crt" "${availability_outputs[@]}" "${payment_outputs[@]}" "${keycloak_outputs[@]}" "${web_outputs[@]}" "${booking_client_outputs[@]}")

all_present() {
  local file
  for file in "$@"; do
    [[ -s "$file" ]] || return 1
  done
}

crt_ok() {
  [[ -s "$1" ]] && openssl x509 -in "$1" -noout >/dev/null 2>&1
}

key_ok() {
  [[ -s "$1" ]] && openssl pkey -in "$1" -noout >/dev/null 2>&1
}

pfx_ok() {
  [[ -s "$1" ]] && openssl pkcs12 -in "$1" -noout -passin env:GRPC_CERT_PASSWORD >/dev/null 2>&1
}

cert_cn() {
  openssl x509 -in "$1" -noout -subject -nameopt RFC2253 2>/dev/null \
    | sed -n 's/^subject=//p' \
    | sed -e 's/^CN=//' -e 's/,.*$//'
}

cert_not_after() {
  openssl x509 -in "$1" -noout -enddate 2>/dev/null | sed -n 's/^notAfter=//p'
}

# Kalan gün (yukarı yuvarlanmış, 1 sn toleranslı): sertifika `gün*86400+1`
# saniye içinde doluyorsa değer o gündür. 0 = süresi geçmiş. Tolerans, `-days N`
# ile yeni üretilen sertifikanın notAfter'ındaki kesirli saniyenin N+1 gün
# göstermesini önler. `kalan_gün <= eşik` yenileme kararıyla aynıdır.
days_left() {
  local crt="$1" lo=0 hi=1 mid max=3650000
  if ! openssl x509 -in "$crt" -checkend 1 >/dev/null 2>&1; then
    printf '0'
    return 0
  fi
  while (( hi <= max )) && openssl x509 -in "$crt" -checkend $((hi * 86400 + 1)) >/dev/null 2>&1; do
    lo=$hi
    hi=$((hi * 2))
  done
  if (( hi > max )); then hi=$max; fi
  while (( hi - lo > 1 )); do
    mid=$(((lo + hi) / 2))
    if openssl x509 -in "$crt" -checkend $((mid * 86400 + 1)) >/dev/null 2>&1; then
      lo=$mid
    else
      hi=$mid
    fi
  done
  printf '%s' "$hi"
}

# Bir sunucu setinin durumu: yok | eksik | bozuk | ok.
# İkinci argüman "nopfx" ise set yalnız key + crt'den oluşur (Keycloak, P12-A; web, P12-B); PFX aranmaz.
set_state() {
  local name="$1" with_pfx="${2:-pfx}"
  local key="$certs_dir/$name.key" crt="$certs_dir/$name.crt" pfx="$certs_dir/$name.pfx"
  local expected=2 present=0 file
  local files=("$key" "$crt")
  if [[ "$with_pfx" != "nopfx" ]]; then
    expected=3
    files+=("$pfx")
  fi
  for file in "${files[@]}"; do
    [[ -s "$file" ]] && present=$((present + 1))
  done
  if (( present == 0 )); then
    printf 'yok'
    return 0
  fi
  if (( present < expected )); then
    printf 'eksik'
    return 0
  fi
  if ! crt_ok "$crt" || ! key_ok "$key"; then
    printf 'bozuk'
    return 0
  fi
  if [[ "$with_pfx" != "nopfx" ]] && ! pfx_ok "$pfx"; then
    printf 'bozuk'
    return 0
  fi
  printf 'ok'
}

status_line() {
  local label="$1" state="$2" crt="$3"
  if [[ "$state" != ok ]]; then
    printf '%-14s %s\n' "$label" "$state"
    return 0
  fi
  printf '%-14s CN=%s notAfter=%s kalan=%s gün\n' \
    "$label" "$(cert_cn "$crt")" "$(cert_not_after "$crt")" "$(days_left "$crt")"
}

print_status() {
  local ca_state availability_state payment_state keycloak_state web_state booking_client_state
  ca_state=ok
  if [[ ! -s "$ca_key" && ! -s "$ca_crt" ]]; then
    ca_state=yok
  elif [[ ! -s "$ca_key" || ! -s "$ca_crt" ]]; then
    ca_state=eksik
  elif ! crt_ok "$ca_crt" || ! key_ok "$ca_key"; then
    ca_state=bozuk
  fi
  availability_state="$(set_state availability)"
  payment_state="$(set_state payment)"
  keycloak_state="$(set_state keycloak nopfx)"
  web_state="$(set_state web nopfx)"
  booking_client_state="$(set_state booking-client)"

  echo "gen-dev-certs: durum (CERTS_DIR=$certs_dir)"
  status_line CA "$ca_state" "$ca_crt"
  status_line availability "$availability_state" "$certs_dir/availability.crt"
  status_line payment "$payment_state" "$certs_dir/payment.crt"
  status_line keycloak "$keycloak_state" "$certs_dir/keycloak.crt"
  status_line web "$web_state" "$certs_dir/web.crt"
  status_line booking-client "$booking_client_state" "$certs_dir/booking-client.crt"
}

ca_warning() {
  local ca_days
  ca_days="$(days_left "$ca_crt")"
  if (( ca_days == 0 )); then
    echo "UYARI: CA sertifikasının süresi geçmiş (kalan 0 gün); CA otomatik yenilenmez."
  else
    echo "UYARI: CA sertifikasının kalan günü ($ca_days) eşiğe ($renew_before gün) eşit/altında; CA otomatik yenilenmez."
  fi
  echo "       Bilinçli CA yenilemesi için --force kullanın (CA + sunucu ve istemci setleri yeniden üretilir)."
}

run_quiet() {
  local log="$tmpdir/openssl.log"
  if ! "$@" >"$log" 2>&1; then
    echo "gen-dev-certs: openssl komutu başarısız:" >&2
    sed 's/^/  /' "$log" >&2
    exit 1
  fi
}

write_ca_config() {
  cat > "$tmpdir/ca.cnf" <<'CNF'
[req]
distinguished_name = ca_dn
prompt = no
x509_extensions = ca_ext

[ca_dn]
CN = kirala-dev-ca

[ca_ext]
basicConstraints = critical, CA:TRUE
keyUsage = critical, keyCertSign, cRLSign
subjectKeyIdentifier = hash
authorityKeyIdentifier = keyid:always, issuer:always
CNF
}

# Sunucu sertifikası üretimi (key + CSR + CA imzası + PFX). SAN, hem CSR'da hem imza
# extfile'ında taşınır; sertifikada kesin kaynak extfile'dır. Çıktılar $stage'e yazılır;
# çağıran `install_server_set` ile aynı dosya sisteminde atomik taşır.
# Üçüncü argüman "nopfx" ise PFX üretilmez (Keycloak PEM seti, P12-A).
issue_server_cert() {
  local name="$1"
  local san="$2"
  local with_pfx="${3:-pfx}"
  local key="$stage/$name.key"
  local crt="$stage/$name.crt"
  local pfx="$stage/$name.pfx"

  cat > "$tmpdir/$name.ext" <<EXT
basicConstraints = critical, CA:FALSE
keyUsage = critical, digitalSignature, keyEncipherment
extendedKeyUsage = serverAuth
subjectAltName = $san
subjectKeyIdentifier = hash
authorityKeyIdentifier = keyid, issuer
EXT

  # Sistem openssl.cnf'undaki varsayılan uzantılar (v3_ca) ile çakışmamak için kendi
  # konfigürasyonumuzu kullanırız; -addext ile v3_ca birleşimi "duplicate extension" verebilir.
  cat > "$tmpdir/$name.cnf" <<CNF
[req]
distinguished_name = server_dn
prompt = no
req_extensions = server_ext

[server_dn]
CN = $name

[server_ext]
subjectAltName = $san
CNF

  run_quiet openssl req -new -nodes -newkey rsa:2048 -sha256 \
    -keyout "$key" -out "$tmpdir/$name.csr" \
    -config "$tmpdir/$name.cnf" -extensions server_ext

  run_quiet openssl x509 -req -sha256 -days "$cert_days" \
    -in "$tmpdir/$name.csr" \
    -CA "$ca_crt" -CAkey "$ca_key" \
    -CAserial "$tmpdir/ca.srl" -CAcreateserial \
    -extfile "$tmpdir/$name.ext" \
    -out "$crt"

  if [[ "$with_pfx" != "nopfx" ]]; then
    # Kestrel için PFX (CA zinciri dahil). Parola yalnız env'den okunur; tek parola üç PFX.
    run_quiet openssl pkcs12 -export \
      -out "$pfx" \
      -inkey "$key" -in "$crt" \
      -certfile "$ca_crt" \
      -name "$name" \
      -passout env:GRPC_CERT_PASSWORD

    chmod 600 "$key" "$pfx"
  else
    # P12-A: Keycloak PEM anahtarı (PKCS#8) ve leaf sertifika; PFX yok.
    chmod 600 "$key"
  fi
  chmod 644 "$crt"
}

# P13 (D-P13-3): iç hat mTLS **istemci** sertifikası. Sunucu setinden farkı: EKU yalnız
# clientAuth (1.3.6.1.5.5.7.3.2), SAN yok ve CN sabittir (`booking`); PFX parolası yine
# GRPC_CERT_PASSWORD. Çıktılar $stage'e yazılır; `install_server_set` atomik taşır.
issue_client_cert() {
  local name="$1"
  local cn="$2"
  local key="$stage/$name.key"
  local crt="$stage/$name.crt"
  local pfx="$stage/$name.pfx"

  cat > "$tmpdir/$name.ext" <<EXT
basicConstraints = critical, CA:FALSE
keyUsage = critical, digitalSignature, keyEncipherment
extendedKeyUsage = clientAuth
subjectKeyIdentifier = hash
authorityKeyIdentifier = keyid, issuer
EXT

  # CN `booking`; SAN **yok** (istemci kimliği EKU + CA zinciriyle doğrulanır, host adıyla değil).
  # CSR'ye uzantı konmaz; nihai uzantılar imza adımındaki extfile'dan gelir.
  cat > "$tmpdir/$name.cnf" <<CNF
[req]
distinguished_name = client_dn
prompt = no

[client_dn]
CN = $cn
CNF

  run_quiet openssl req -new -nodes -newkey rsa:2048 -sha256 \
    -keyout "$key" -out "$tmpdir/$name.csr" \
    -config "$tmpdir/$name.cnf"

  run_quiet openssl x509 -req -sha256 -days "$cert_days" \
    -in "$tmpdir/$name.csr" \
    -CA "$ca_crt" -CAkey "$ca_key" \
    -CAserial "$tmpdir/ca.srl" -CAcreateserial \
    -extfile "$tmpdir/$name.ext" \
    -out "$crt"

  # PFX: istemci sertifikası + anahtar + CA zinciri (sunucu tarafı CustomRootTrust için).
  run_quiet openssl pkcs12 -export \
    -out "$pfx" \
    -inkey "$key" -in "$crt" \
    -certfile "$ca_crt" \
    -name "$name" \
    -passout env:GRPC_CERT_PASSWORD

  chmod 600 "$key" "$pfx"
  chmod 644 "$crt"
}

install_server_set() {
  local name="$1" with_pfx="${2:-pfx}" ext
  local exts=(key crt)
  if [[ "$with_pfx" != "nopfx" ]]; then
    exts+=(pfx)
  fi
  for ext in "${exts[@]}"; do
    mv -f "$stage/$name.$ext" "$certs_dir/$name.$ext"
  done
}

if [[ "$mode" == status ]]; then
  print_status
  exit 0
fi

# Anahtarlar ve PFX yalnız sahibi tarafından okunabilsin; dizin de dar olsun.
umask 077

if [[ "$mode" == renew ]]; then
  if [[ ! -s "$ca_key" || ! -s "$ca_crt" ]]; then
    echo "gen-dev-certs: CA eksik ($ca_key / $ca_crt); önce argümansız çalıştırın (CA üretir)." >&2
    exit 1
  fi
  if ! crt_ok "$ca_crt" || ! key_ok "$ca_key"; then
    echo "gen-dev-certs: CA bozuk; --force ile yeniden üretin." >&2
    exit 1
  fi

  ca_short=0
  if (( $(days_left "$ca_crt") <= renew_before )); then ca_short=1; fi

  renew_availability=0
  renew_payment=0
  renew_keycloak=0
  renew_web=0
  renew_booking_client=0
  if [[ "$(set_state availability)" != ok ]]; then
    renew_availability=1
  elif (( $(days_left "$certs_dir/availability.crt") <= renew_before )); then
    renew_availability=1
  fi
  if [[ "$(set_state payment)" != ok ]]; then
    renew_payment=1
  elif (( $(days_left "$certs_dir/payment.crt") <= renew_before )); then
    renew_payment=1
  fi
  if [[ "$(set_state keycloak nopfx)" != ok ]]; then
    renew_keycloak=1
  elif (( $(days_left "$certs_dir/keycloak.crt") <= renew_before )); then
    renew_keycloak=1
  fi
  if [[ "$(set_state web nopfx)" != ok ]]; then
    renew_web=1
  elif (( $(days_left "$certs_dir/web.crt") <= renew_before )); then
    renew_web=1
  fi
  if [[ "$(set_state booking-client)" != ok ]]; then
    renew_booking_client=1
  elif (( $(days_left "$certs_dir/booking-client.crt") <= renew_before )); then
    renew_booking_client=1
  fi

  if (( renew_availability == 0 && renew_payment == 0 && renew_keycloak == 0 && renew_web == 0 && renew_booking_client == 0 )); then
    if (( ca_short == 1 )); then ca_warning; fi
    echo "gen-dev-certs: yenileme gerekmiyor (eşik: $renew_before gün)."
    exit 0
  fi

  if (( ca_short == 1 )); then ca_warning; fi

  tmpdir="$(mktemp -d)"
  stage="$(mktemp -d "$certs_dir/.gen-dev-certs.XXXXXX")"
  cleanup() { rm -rf "$tmpdir" "$stage"; }
  trap cleanup EXIT

  if (( renew_availability == 1 )); then
    issue_server_cert availability "DNS:availability, DNS:localhost"
    install_server_set availability
  fi
  if (( renew_payment == 1 )); then
    issue_server_cert payment "DNS:payment, DNS:localhost, IP:10.200.0.2"
    install_server_set payment
  fi
  if (( renew_keycloak == 1 )); then
    # P12-A: Keycloak PEM seti; PFX yok (PEM anahtarını kendisi okur).
    issue_server_cert keycloak "DNS:keycloak, DNS:localhost, IP:10.200.0.2" nopfx
    install_server_set keycloak nopfx
  fi
  if (( renew_web == 1 )); then
    # P12-B: nginx edge TLS PEM seti; PFX yok (nginx PEM okur).
    issue_server_cert web "DNS:web, DNS:localhost, IP:10.200.0.2" nopfx
    install_server_set web nopfx
  fi
  if (( renew_booking_client == 1 )); then
    # P13: istemci seti; CN booking, EKU clientAuth, SAN yok. Booking PFX'i açılışta okur.
    issue_client_cert booking-client booking
    install_server_set booking-client
  fi

  echo "gen-dev-certs: yenilenen setler ($certs_dir):"
  restart_services=()
  if (( renew_availability == 1 )); then
    status_line availability ok "$certs_dir/availability.crt"
    restart_services+=(availability)
  fi
  if (( renew_payment == 1 )); then
    status_line payment ok "$certs_dir/payment.crt"
    restart_services+=(payment)
  fi
  if (( renew_keycloak == 1 )); then
    status_line keycloak ok "$certs_dir/keycloak.crt"
    restart_services+=(keycloak)
  fi
  if (( renew_web == 1 )); then
    status_line web ok "$certs_dir/web.crt"
    restart_services+=(nginx)
  fi
  if (( renew_booking_client == 1 )); then
    status_line booking-client ok "$certs_dir/booking-client.crt"
    restart_services+=(booking)
  fi
  echo "Restart gerekli (Kestrel PFX'i, Booking istemci PFX'ini, Keycloak PEM'ini, nginx TLS'i açılışta yükler):"
  echo "docker compose -f deploy/compose/compose.yaml --profile single up -d --force-recreate ${restart_services[*]}"
  exit 0
fi

# --- Üretim / --force yolu (mevcut davranış) ---------------------------------

ca_ready=0
if all_present "$ca_key" "$ca_crt"; then ca_ready=1; fi

availability_ready=0
if all_present "${availability_outputs[@]}"; then availability_ready=1; fi

payment_ready=0
if all_present "${payment_outputs[@]}"; then payment_ready=1; fi

keycloak_ready=0
if all_present "${keycloak_outputs[@]}"; then keycloak_ready=1; fi

web_ready=0
if all_present "${web_outputs[@]}"; then web_ready=1; fi

booking_client_ready=0
if all_present "${booking_client_outputs[@]}"; then booking_client_ready=1; fi

if [[ "$force" -eq 0 && "$ca_ready" -eq 1 && "$availability_ready" -eq 1 && "$payment_ready" -eq 1 && "$keycloak_ready" -eq 1 && "$web_ready" -eq 1 && "$booking_client_ready" -eq 1 ]]; then
  echo "gen-dev-certs: sertifikalar zaten var; --force ile yeniden üretilebilir."
  printf '  %s\n' "${outputs[@]}"
  exit 0
fi

mkdir -p "$certs_dir"

# CA yoksa veya --force verildiyse CA yenilenir; o zaman sunucu ve istemci setleri de yeniden
# imzalanır (eski sertifikalar yeni CA ile doğrulanamaz).
generate_ca=0
if [[ "$force" -eq 1 || "$ca_ready" -eq 0 ]]; then generate_ca=1; fi

generate_availability=0
if [[ "$force" -eq 1 || "$generate_ca" -eq 1 || "$availability_ready" -eq 0 ]]; then
  generate_availability=1
fi

generate_payment=0
if [[ "$force" -eq 1 || "$generate_ca" -eq 1 || "$payment_ready" -eq 0 ]]; then
  generate_payment=1
fi

generate_keycloak=0
if [[ "$force" -eq 1 || "$generate_ca" -eq 1 || "$keycloak_ready" -eq 0 ]]; then
  generate_keycloak=1
fi

generate_web=0
if [[ "$force" -eq 1 || "$generate_ca" -eq 1 || "$web_ready" -eq 0 ]]; then
  generate_web=1
fi

generate_booking_client=0
if [[ "$force" -eq 1 || "$generate_ca" -eq 1 || "$booking_client_ready" -eq 0 ]]; then
  generate_booking_client=1
fi

tmpdir="$(mktemp -d)"
stage="$(mktemp -d "$certs_dir/.gen-dev-certs.XXXXXX")"
cleanup() { rm -rf "$tmpdir" "$stage"; }
trap cleanup EXIT

if [[ "$generate_ca" -eq 1 ]]; then
  # Yerel CA (varsayılan 10 yıl). SKI, sunucu sertifikasının AKID'i için gerekir.
  write_ca_config
  run_quiet openssl req -x509 -new -nodes -newkey rsa:2048 -sha256 \
    -keyout "$ca_key" -out "$ca_crt" -days "$ca_days" \
    -config "$tmpdir/ca.cnf" -extensions ca_ext
fi

chmod 600 "$ca_key"
chmod 644 "$ca_crt"

if [[ "$generate_availability" -eq 1 ]]; then
  issue_server_cert availability "DNS:availability, DNS:localhost"
  install_server_set availability
fi

if [[ "$generate_payment" -eq 1 ]]; then
  # IP SAN'ı yalnız smoke'un laptop'tan 10.200.0.2:5080'e gidebilmesi için (dev kolaylığı).
  issue_server_cert payment "DNS:payment, DNS:localhost, IP:10.200.0.2"
  install_server_set payment
fi

if [[ "$generate_keycloak" -eq 1 ]]; then
  # P12-A: Keycloak kendi HTTPS'ini PEM ile sunar (KC_HTTPS_CERTIFICATE_FILE/KEY_FILE).
  # SAN'lar: konteyner içi `keycloak`, host `localhost` ve dış IP; PFX üretilmez.
  issue_server_cert keycloak "DNS:keycloak, DNS:localhost, IP:10.200.0.2" nopfx
  install_server_set keycloak nopfx
fi

if [[ "$generate_web" -eq 1 ]]; then
  # P12-B: nginx edge TLS'i PEM ile sunar (ssl_certificate/ssl_certificate_key).
  # SAN'lar: konteyner içi `web`, host `localhost` ve dış IP; PFX üretilmez.
  issue_server_cert web "DNS:web, DNS:localhost, IP:10.200.0.2" nopfx
  install_server_set web nopfx
fi

if [[ "$generate_booking_client" -eq 1 ]]; then
  # P13: iç hat mTLS istemcisi (Booking → Availability/Payment). CN booking, SAN yok,
  # EKU clientAuth; PFX parolası GRPC_CERT_PASSWORD.
  issue_client_cert booking-client booking
  install_server_set booking-client
fi

# Parola/anahtar içeriği yazdırılmaz; yalnız dosya adları.
echo "gen-dev-certs: sertifikalar hazır ($certs_dir/):"
printf '  %s\n' "${outputs[@]}"
echo "Not: PFX parolasını .env içindeki GRPC_CERT_PASSWORD ile aynı tutun (üç PFX: availability + payment + booking-client)."
if [[ "$force" -eq 1 ]]; then
  # P12-A/P12-B/P13: --force CA'yı da yeniler; PFX/PEM/CA açılışta okunduğu için tüm taraflar restart ister.
  echo "Restart gerekli (CA + sertifika/CA'yı açılışta yükleyen tüm taraflar):"
  echo "docker compose -f deploy/compose/compose.yaml --profile single up -d --force-recreate booking payment availability keycloak web nginx"
fi
