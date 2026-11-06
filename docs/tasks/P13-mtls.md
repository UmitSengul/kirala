# Paket P13 — İç hatlarda mTLS (#43)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0019-mtls.md` (AC-1…AC-6).
> Plan: `specs/plans/0019-plan.md` (D-P13-*). **P12-B merge edilmiş olmalı** (main `p12b`).
> Yeni bağımlılık **yok**.

## 1. Rol ve kapsam
- **Görev:** Booking→Availability ve Booking→Payment hatlarında istemci sertifikası zorunlu kıl; `booking-client`
  setini üret; smoke'u güncelle. JWT kimliği **korunur**.
- **Yazma izni:** `scripts/gen-dev-certs.sh`, `deploy/compose/compose.yaml`, `src/Shared/Kirala.Auth/*.cs`,
  `src/Services/Availability/Availability.Api/Program.cs`, `src/Services/Payment/Payment.Api/Program.cs`,
  `src/Services/Booking/Booking.Api/Booking/Clients/AvailabilityGrpcChannel.cs`,
  `src/Services/Booking/Booking.Api/Transport/PaymentTls.cs`, `scripts/payment-smoke.sh`.
- **Yazma YASAK:** `docs/`, `specs/`, `frontend/`, testler, diğer `src/`, `infra/`, diğer script'ler.
- **Okuma:** `AGENTS.md`, spec/plan 0019, yukarıdaki dosyalar, `src/Services/Booking/Booking.Api/Transport/CustomCaTrust.cs`,
  `src/Shared/Kirala.Auth/DevCaTrust.cs`, `scripts/auth-smoke.sh`, `scripts/booking-smoke.sh`.

## 2. Deliverable
### 2.1 `scripts/gen-dev-certs.sh`
- Yeni **istemci** seti: `booking-client.key/.crt/.pfx`; EKU `clientAuth` (`1.3.6.1.5.5.7.3.2`), CN `booking`,
  SAN yok; PFX `GRPC_CERT_PASSWORD`. `--status` altı satır; `--renew-before`/`--force` kapsar; CA sabitliği korunur.
  Restart satırı: booking-client yenilendiğinde `booking`; `--force` geniş liste (`booking payment availability keycloak web nginx`).

### 2.2 `src/Shared/Kirala.Auth` (yeni `Mtls.cs` veya `DevCaTrust`'a ek)
- `MtlsClientCertificate.Load(path, password, logger)`: PFX (parola) veya PEM; yok/bozuk/yanlış parola → `null`
  + tek seferlik `booking.mtls.client_cert_missing|invalid` logu (yalnız yol). İnsecure fallback yok.
- `MtlsServer.ValidateClientCertificate(caPath, cert, errors, logger)` (veya eşdeğeri): dev CA zinciri
  (`CustomRootTrust`, `NoCheck`) + `clientAuth` EKU zorunlu; CA yok/bozuk → `false` + log.

### 2.3 Availability ve Payment
- `Mtls:Enabled=true` ise HTTPS endpoint'lerinde `ClientCertificateMode=RequireCertificate` +
  `ClientCertificateValidation` (2.2). Yalnız HTTPS endpoint; Availability HTTP 8080 ve Payment healthcheck etkilenmez.
- `Enabled` yok/false → bugünkü davranış **birebir** (test host'ları, laptop dev).
- `Mtls:CaPath` compose'da `/certs/ca.crt`.

### 2.4 Booking
- `Mtls:ClientCertPath`/`Mtls:ClientCertPassword` verildiğinde:
  - `AvailabilityGrpcChannel.Create`: `SocketsHttpHandler.SslOptions.ClientCertificates` ekle (mevcut CA doğrulaması korunur).
  - `PaymentTls` handler: aynı istemci sertifikası.
- Sertifika yüklenemezse: kanal/handler yine kurulur ama el sıkışma istemci tarafında başarısız olur → mevcut
  `availability.unavailable` / `payment.unavailable`; log tek seferlik, yol dışında bilgi yok.

### 2.5 `deploy/compose/compose.yaml`
- availability/payment: `Mtls__Enabled: "true"`, `Mtls__CaPath: /certs/ca.crt`.
- booking: `Mtls__ClientCertPath: /certs/booking-client.pfx`, `Mtls__ClientCertPassword: ${GRPC_CERT_PASSWORD:-change_me_cert}`.

### 2.6 `scripts/payment-smoke.sh`
- `CLIENT_CERT` (varsayılan `<repo>/deploy/certs/booking-client.crt`) ve `CLIENT_KEY` (`booking-client.key`);
  tüm Payment curl'lerine `--cert "$CLIENT_CERT" --key "$CLIENT_KEY"` (CA_FILE ile birlikte); `-k` yok.
- Eksik sertifika → net hata. Keycloak çağrıları etkilenmez (P12-A CA).

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | Geçici `CERTS_DIR`+`CERT_DAYS=2`: booking-client key/crt/pfx; EKU clientAuth; PFX env parolasıyla açılır; status 6 satır; renew CA sabit; force hepsi |
| AC-2 | `curl --cacert ca.crt https://10.200.0.2:5083/health` **sertifikasız başarısız** (exit≠0); `--cert/--key` ile **200** |
| AC-3 | Availability 8081 sertifikasız gRPC **başarısız** (booking'de sertifika env'i kaldırılınca 503 `availability.unavailable`); `booking-smoke` PASS |
| AC-4 | Sertifikalı ama tokensız istekler yine **401**; yanlış aud/rol **403** (booking-smoke + payment-smoke 401 adımları) |
| AC-5 | 4 smoke PASS (payment client cert ile); 297/297; frontend değişmedi |
| AC-6 | Doküman lead'de |

## 4. Kapılar
```bash
bash -n scripts/gen-dev-certs.sh scripts/payment-smoke.sh
TMP=$(mktemp -d); CERTS_DIR=$TMP CERT_DAYS=2 GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh
CERTS_DIR=$TMP GRPC_CERT_PASSWORD=test scripts/gen-dev-certs.sh --status
openssl x509 -in $TMP/booking-client.crt -noout -text | grep -A1 'Extended Key Usage'
openssl pkcs12 -in $TMP/booking-client.pfx -noout -passin env:GRPC_CERT_PASSWORD
rm -rf "$TMP"
# Desktop:
GRPC_CERT_PASSWORD='<.env>' ./scripts/gen-dev-certs.sh        # booking-client setini üretir
docker compose ... up -d --force-recreate booking payment availability
# negatif/pozitif: payment health sertifikasız vs --cert/--key
CA_FILE=deploy/certs/ca.crt BASE_URL=https://10.200.0.2:5083 ./scripts/payment-smoke.sh
dotnet test Kirala.slnx   # 297/297 (Mtls:Enabled yok → değişmez)
```
Not: imajlar `DOCKER_BUILDKIT=0 docker build --network=host` ile yeniden derlenir (booking/payment/availability).
Süit sırasında canlı smoke koşma (INC-51).

## 5. Durma koşulları (Kural 0)
- Kestrel `ClientCertificateValidation` özel CA ile doğrulanamıyorsa **dur, raporla**.
- gRPC kanalı istemci sertifikasını iletmiyorsa **dur, raporla** (alternatif `SslCredentials` değil).
- PFX parolası/izin sorunu çıkarsa **dur, sor** (izin gevşetmek yerine).
- JWT doğrulaması mTLS yüzünden gevşemek zorunda kalırsa **dur, sor** (kabul edilemez).
- Kapsam `frontend/`, testler veya Keycloak'a taşarsa **dur, sor**.
- 297 dışı süit (flake dışında) → **dur, raporla**.

## 6. Rapor
`git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0019/P13]`), AC↔kanıt tablosu,
komut çıktıları (status 6 satır, EKU, sertifikasız/sertifikalı 5083, booking-smoke, payment-smoke, 297/297),
sapmalar/riskler. Secret/anahtar içeriği yazma.
