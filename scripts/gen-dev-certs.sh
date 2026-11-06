#!/usr/bin/env bash
# P8-A/P8-B (borç #39/#41): yerel geliştirme için iç TLS sertifikaları.
#
# Üretir (deploy/certs/ altında, repoya girmez):
#   ca.key / ca.crt                — yerel CA (10 yıl)
#   availability.key / .crt        — sunucu sertifikası (397 gün, SAN DNS:availability,DNS:localhost)
#   availability.pfx               — Kestrel için PFX (parola GRPC_CERT_PASSWORD)
#   payment.key / .crt             — sunucu sertifikası (397 gün, SAN DNS:payment,DNS:localhost,IP:10.200.0.2)
#   payment.pfx                    — Kestrel için PFX (aynı parola: tek parola iki servis)
#
# Kullanım:
#   GRPC_CERT_PASSWORD='...' scripts/gen-dev-certs.sh
#   GRPC_CERT_PASSWORD='...' scripts/gen-dev-certs.sh --force   # CA dahil tüm seti yeniden üret
#
# Idempotent: var olan ve sağlam dosyalara dokunmaz. Eksik bir sunucu seti aynı CA ile
# tamamlanır (P8-A'dan yükseltmede yalnız payment üretilir); CA yoksa CA + iki sunucu seti
# birlikte üretilir. Anahtar içeriği ekrana yazılmaz; parola yalnız ortam değişkeninden okunur.
set -euo pipefail

cd "$(dirname "$0")/.."

certs_dir="deploy/certs"
force=0

usage() {
  awk 'NR > 1 && /^set -euo pipefail$/ { exit } NR > 1 { sub(/^# ?/, ""); print }' "$0"
}

for arg in "$@"; do
  case "$arg" in
    --force) force=1 ;;
    -h|--help) usage; exit 0 ;;
    *)
      echo "gen-dev-certs: bilinmeyen argüman: $arg" >&2
      echo "kullanım: GRPC_CERT_PASSWORD='...' $0 [--force]" >&2
      exit 2
      ;;
  esac
done

if ! command -v openssl >/dev/null 2>&1; then
  echo "gen-dev-certs: openssl bulunamadı; kurun ve PATH'e ekleyin." >&2
  exit 1
fi

if [[ -z "${GRPC_CERT_PASSWORD:-}" ]]; then
  echo "gen-dev-certs: GRPC_CERT_PASSWORD zorunlu (PFX parolası); varsayılan parola yok." >&2
  exit 1
fi

# Anahtarlar ve PFX yalnız sahibi tarafından okunabilsin; dizin de dar olsun.
umask 077
mkdir -p "$certs_dir"

ca_key="$certs_dir/ca.key"
ca_crt="$certs_dir/ca.crt"

# Her sunucu seti: anahtar + sertifika + PFX birlikte değerlendirilir.
availability_outputs=("$certs_dir/availability.key" "$certs_dir/availability.crt" "$certs_dir/availability.pfx")
payment_outputs=("$certs_dir/payment.key" "$certs_dir/payment.crt" "$certs_dir/payment.pfx")
outputs=("$ca_key" "$ca_crt" "${availability_outputs[@]}" "${payment_outputs[@]}")

all_present() {
  local file
  for file in "$@"; do
    [[ -s "$file" ]] || return 1
  done
}

ca_ready=0
if all_present "$ca_key" "$ca_crt"; then ca_ready=1; fi

availability_ready=0
if all_present "${availability_outputs[@]}"; then availability_ready=1; fi

payment_ready=0
if all_present "${payment_outputs[@]}"; then payment_ready=1; fi

if [[ "$force" -eq 0 && "$ca_ready" -eq 1 && "$availability_ready" -eq 1 && "$payment_ready" -eq 1 ]]; then
  echo "gen-dev-certs: sertifikalar zaten var; --force ile yeniden üretilebilir."
  printf '  %s\n' "${outputs[@]}"
  exit 0
fi

# CA yoksa veya --force verildiyse CA yenilenir; o zaman iki sunucu seti de yeniden imzalanır
# (eski sunucu sertifikaları yeni CA ile doğrulanamaz).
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

tmpdir="$(mktemp -d)"
trap 'rm -rf "$tmpdir"' EXIT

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

# Sunucu sertifikası üretimi (key + CSR + CA imzası + PFX). SAN, hem CSR'da hem imza
# extfile'ında taşınır; sertifikada kesin kaynak extfile'dır.
issue_server_cert() {
  local name="$1"
  local san="$2"
  local key="$certs_dir/$name.key"
  local crt="$certs_dir/$name.crt"
  local pfx="$certs_dir/$name.pfx"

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

  openssl req -new -nodes -newkey rsa:2048 -sha256 \
    -keyout "$key" -out "$tmpdir/$name.csr" \
    -config "$tmpdir/$name.cnf" -extensions server_ext

  openssl x509 -req -sha256 -days 397 \
    -in "$tmpdir/$name.csr" \
    -CA "$ca_crt" -CAkey "$ca_key" \
    -CAserial "$tmpdir/ca.srl" -CAcreateserial \
    -extfile "$tmpdir/$name.ext" \
    -out "$crt"

  # Kestrel için PFX (CA zinciri dahil). Parola yalnız env'den okunur; tek parola iki PFX.
  openssl pkcs12 -export \
    -out "$pfx" \
    -inkey "$key" -in "$crt" \
    -certfile "$ca_crt" \
    -name "$name" \
    -passout env:GRPC_CERT_PASSWORD

  chmod 600 "$key" "$pfx"
  chmod 644 "$crt"
}

if [[ "$generate_ca" -eq 1 ]]; then
  # Yerel CA (10 yıl). SKI, sunucu sertifikasının AKID'i için gerekir.
  openssl req -x509 -new -nodes -newkey rsa:2048 -sha256 \
    -keyout "$ca_key" -out "$ca_crt" -days 3650 \
    -config "$tmpdir/ca.cnf" -extensions ca_ext
fi

chmod 600 "$ca_key"
chmod 644 "$ca_crt"

if [[ "$generate_availability" -eq 1 ]]; then
  issue_server_cert availability "DNS:availability, DNS:localhost"
fi

if [[ "$generate_payment" -eq 1 ]]; then
  # IP SAN'ı yalnız smoke'un laptop'tan 10.200.0.2:5083'e gidebilmesi için (dev kolaylığı).
  issue_server_cert payment "DNS:payment, DNS:localhost, IP:10.200.0.2"
fi

# Parola/anahtar içeriği yazdırılmaz; yalnız dosya adları.
echo "gen-dev-certs: sertifikalar hazır (deploy/certs/):"
printf '  %s\n' "${outputs[@]}"
echo "Not: PFX parolasını .env içindeki GRPC_CERT_PASSWORD ile aynı tutun (iki PFX: availability + payment)."
