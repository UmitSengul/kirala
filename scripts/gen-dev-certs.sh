#!/usr/bin/env bash
# P8-A (borç #39): yerel geliştirme için iç gRPC TLS sertifikaları.
#
# Üretir (deploy/certs/ altında, repoya girmez):
#   ca.key / ca.crt                  — yerel CA (10 yıl)
#   availability.key / .crt          — sunucu sertifikası (397 gün, SAN DNS:availability,DNS:localhost)
#   availability.pfx                 — Kestrel için PFX (parola GRPC_CERT_PASSWORD)
#
# Kullanım:
#   GRPC_CERT_PASSWORD='...' scripts/gen-dev-certs.sh
#   GRPC_CERT_PASSWORD='...' scripts/gen-dev-certs.sh --force   # mevcutları yeniden üret
#
# Idempotent: tüm çıktılar varsa hiçbir dosyaya dokunmaz. Anahtar içeriği ekrana yazılmaz;
# parola yalnız ortam değişkeninden okunur (komut satırına yazılmaz).
set -euo pipefail

cd "$(dirname "$0")/.."

certs_dir="deploy/certs"
force=0

usage() {
  sed -n '2,16p' "$0" | sed 's/^# \{0,1\}//'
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
server_key="$certs_dir/availability.key"
server_crt="$certs_dir/availability.crt"
server_pfx="$certs_dir/availability.pfx"
outputs=("$ca_key" "$ca_crt" "$server_key" "$server_crt" "$server_pfx")

all_present=1
for file in "${outputs[@]}"; do
  [[ -s "$file" ]] || all_present=0
done

if [[ "$all_present" -eq 1 && "$force" -eq 0 ]]; then
  echo "gen-dev-certs: sertifikalar zaten var; --force ile yeniden üretilebilir."
  printf '  %s\n' "${outputs[@]}"
  exit 0
fi

tmpdir="$(mktemp -d)"
trap 'rm -rf "$tmpdir"' EXIT

cat > "$tmpdir/availability.ext" <<'EXT'
basicConstraints = critical, CA:FALSE
keyUsage = critical, digitalSignature, keyEncipherment
extendedKeyUsage = serverAuth
subjectAltName = DNS:availability, DNS:localhost
subjectKeyIdentifier = hash
authorityKeyIdentifier = keyid, issuer
EXT

# 1) Yerel CA (10 yıl). SKI, sunucu sertifikasının AKID'i için gerekir.
openssl req -x509 -new -nodes -newkey rsa:2048 -sha256 \
  -keyout "$ca_key" -out "$ca_crt" -days 3650 \
  -subj "/CN=kirala-dev-ca" \
  -addext "basicConstraints=critical,CA:TRUE" \
  -addext "keyUsage=critical,keyCertSign,cRLSign" \
  -addext "subjectKeyIdentifier=hash" \
  >/dev/null 2>&1

# 2) Sunucu anahtarı + CSR (SAN istemde de taşınır; imzada extfile kesin kaynaktır).
openssl req -new -nodes -newkey rsa:2048 -sha256 \
  -keyout "$server_key" -out "$tmpdir/availability.csr" \
  -subj "/CN=availability" \
  -addext "subjectAltName=DNS:availability,DNS:localhost" \
  >/dev/null 2>&1

# 3) Sunucu sertifikası (397 gün, CA ile imzalı).
openssl x509 -req -sha256 -days 397 \
  -in "$tmpdir/availability.csr" \
  -CA "$ca_crt" -CAkey "$ca_key" \
  -CAserial "$tmpdir/ca.srl" -CAcreateserial \
  -extfile "$tmpdir/availability.ext" \
  -out "$server_crt" \
  >/dev/null 2>&1

# 4) Kestrel için PFX (CA zinciri dahil). Parola yalnız env'den okunur.
openssl pkcs12 -export \
  -out "$server_pfx" \
  -inkey "$server_key" -in "$server_crt" \
  -certfile "$ca_crt" \
  -name availability \
  -passout env:GRPC_CERT_PASSWORD

# Parola/anahtar içeriği yazdırılmaz; yalnız dosya adları.
chmod 600 "$ca_key" "$server_key" "$server_pfx"
chmod 644 "$ca_crt" "$server_crt"

echo "gen-dev-certs: sertifikalar hazır (deploy/certs/):"
printf '  %s\n' "${outputs[@]}"
echo "Not: PFX parolasını .env içindeki GRPC_CERT_PASSWORD ile aynı tutun."
