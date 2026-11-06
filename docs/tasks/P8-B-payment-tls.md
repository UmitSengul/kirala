# Paket P8-B — Payment HTTP TLS (borç #41)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0013-payment-tls.md` (AC-1…AC-8).
> Plan: `specs/plans/0013-plan.md` (D-P8B-1…D-P8B-6). **P8-A merge edilmiş olmalı** (main `p8a`).
> Yeni NuGet **yok**.

## 1. Rol ve kapsam
- **Görev:** `payment` sertifikası üretimi, Payment'ı HTTPS'e alma, Booking'in HTTP istemcisine özel CA
  doğrulaması, `payment-smoke` HTTPS + `CA_FILE`, compose/env.
- **Yazma izni:** `scripts/gen-dev-certs.sh`, `scripts/payment-smoke.sh`, `deploy/compose/compose.yaml`,
  `deploy/compose/.env.example`, `src/Services/Payment/**` (yalnız Dockerfile/Kestrel config),
  `src/Services/Booking/**` (yalnız Payment istemcisi/Program/Transport), `tests/Booking.Tests/**` (yalnız
  Payment test handler dosyaları — gerekmiyorsa dokunma).
- **Yazma YASAK:** `docs/`, `specs/`, diğer smoke'lar, frontend, Catalog, Search, Availability.
- **Okuma:** `AGENTS.md`, `docs/conventions.md`, spec/plan 0013, `src/Services/Booking/Booking.Api/{Program.cs,
  Booking/Clients/PaymentHttpClient.cs, Booking/Clients/AvailabilityGrpcChannel.cs}`,
  `src/Services/Payment/Payment.Api/Dockerfile`, `deploy/compose/compose.yaml`,
  `scripts/{gen-dev-certs,payment-smoke}.sh`, `tests/Booking.Tests/Infrastructure/BookingApiFactoryPaymentExtensions.cs`.

## 2. Deliverable

### 2.1 `scripts/gen-dev-certs.sh` (genişletme)
- `payment` sunucu sertifikası + PFX: SAN `DNS:payment, DNS:localhost, IP:10.200.0.2`, 397 gün, aynı CA.
- Mevcut `availability` üretimi **bozulmaz**; idempotency her iki set için geçerli (`--force`).
- Çıktı listesine `payment.*` eklenir; parola/anahtar yazdırılmaz.

### 2.2 Payment (Kestrel TLS)
- Compose `payment`: `ASPNETCORE_URLS: https://+:8080`, `Kestrel__Certificates__Default__Path: /certs/payment.pfx`,
  `Kestrel__Certificates__Default__Password: ${GRPC_CERT_PASSWORD:-change_me_cert}`,
  volume `../../deploy/certs:/certs:ro,Z`. `ports: ["5083:8080"]` **değişmez**.
- Dockerfile `ASPNETCORE_URLS` varsayılanı `http://+:8080` kalabilir (compose ezer) veya https yapılabilir;
  healthcheck (`bash /dev/tcp`) **değişmez**.
- `appsettings.json` değişikliği gerekmiyorsa dokunma.

### 2.3 Booking (HTTP istemci TLS)
- `Booking.Api/Transport/CustomCaTrust.cs` (yeni): P8-A'daki zincir doğrulamasını ortak yardımcıya çıkar
  (`LoadRootCa` + `ValidateCertificate`); `AvailabilityGrpcChannel` bunu kullanacak şekilde **sadeleşir**
  (davranış aynı, log/event adları korunur; gRPC tarafında regresyon olmamalı).
- `Program.cs` Payment HttpClient kaydına:
  `.ConfigurePrimaryHttpMessageHandler(services => new SocketsHttpHandler { SslOptions = { RemoteCertificateValidationCallback = ... } })`
  — CA yolu `Payment:CaPath` (varsayılan `/certs/ca.crt`).
- CA yok/boş/bozuk: `Create`/kayıt patlamaz; ilk çağrı `payment.unavailable` (503) + `payment.tls.ca_missing`/
  `payment.tls.ca_invalid` bir kez loglanır.
- Testler: `WithRealPayment` handler'ı son kayıt olarak kaldığı için değişiklik **gerekmez**; gerekirse
  yalnız o dosyada sıra doğrulanır. 297 test korunur.

### 2.4 `scripts/payment-smoke.sh`
- `BASE_URL` şeması `https` ise `CA_FILE` **zorunlu**; yoksa `CA_FILE gerekli: https` ile çık.
- Tüm curl çağrılarına `--cacert "$CA_FILE"` (yalnız https'te).
- Akış/token/iş senaryosu değişmez; tokensız 401 kontrolü korunur.

### 2.5 `.env.example`
- `GRPC_CERT_PASSWORD` açıklaması "iki PFX (availability + payment)" olarak güncellenir.

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | canlı: `gen-dev-certs.sh`; `openssl x509 -text \| grep -A1 SAN` → payment/localhost/10.200.0.2; idempotency sha256 |
| AC-2 | canlı: `https://10.200.0.2:5083/health` 200; container healthy; `ports` değişmedi |
| AC-3 | canlı: `booking-smoke` PASS (ödeme TLS) |
| AC-4 | canlı: yanlış CA override → `create` 503 `payment.unavailable`; doğru CA ile PASS |
| AC-5 | canlı: `curl http://10.200.0.2:5083/health` → TLS/bağlantı hatası (200 değil) |
| AC-6 | canlı: `CA_FILE=... BASE_URL=https://10.200.0.2:5083 ./scripts/payment-smoke.sh` PASS |
| AC-7 | `dotnet test Kirala.slnx` → 297/297 |
| AC-8 | canlı: keycloak/booking/auth smoke PASS; `git ls-files deploy/certs` → `.gitkeep` |

## 4. Kapılar
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home
export NUGET_PACKAGES=/home/umit/Belgeler/deepseek-harness/default-workspace/kirala/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
export KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/'
export KIRALA_TEST_MONGO='mongodb://10.200.0.2:27017'
dotnet build Kirala.slnx
dotnet test Kirala.slnx
bash -n scripts/gen-dev-certs.sh scripts/payment-smoke.sh
python3 -c "import yaml;yaml.safe_load(open('deploy/compose/compose.yaml'))"
```
Beklenen: 297/297; script sözdizimi OK; compose geçerli.

## 5. Durma koşulları (Kural 0)
- Testlerde TLS handler'ın devreye girmesi (primary handler sırası) 1'den fazla test dosyasını etkiliyorsa
  **dur, sor**; çözüm handler sırası ise uygula, test gövdelerini değiştirme.
- Payment Kestrel PFX'i yükleyemiyorsa (env/parola/PEM farkı) **dur, ölçümü raporla**; doğrulamayı gevşetme.
- `CA_FILE` yaklaşımı smoke akışını bozuyorsa (ör. curl sürümü) **dur, sor**; `-k` **yasak**.
- Sertifika SAN'ına IP eklemek yerine smoke'u desktop'ta koşturmak gerekiyorsa **dur, sor** (kapsam değişir).

## 6. Rapor
Build/test sayıları, `git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0013/P8-B]`),
AC↔kanıt tablosu, lead'in canlı komutları (sertifika üretimi, imaj, smoke, yanlış-CA ve cleartext negatifleri),
sapmalar/riskler. Sertifika parolası/anahtarı yazma.
