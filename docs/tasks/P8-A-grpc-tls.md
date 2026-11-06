# Paket P8-A — gRPC iç TLS (borç #39)

> Şablon: `docs/agent-brief.md`. Spec: `specs/0012-internal-tls.md` (AC-1…AC-8).
> Plan: `specs/plans/0012-plan.md` (D-P8-1…D-P8-7). **P7 merge edilmiş olmalı** (main `p7`).
> Yeni NuGet **yok**; backend dışında değişiklik yok.

## 1. Rol ve kapsam
- **Rol:** Backend/altyapı developer.
- **Görev:** dev CA + sunucu sertifikası üretimi, Availability gRPC'yi TLS'e alma, Booking kanalını
  `SslCredentials` ile bağlama ve `UnsafeUseInsecureChannelCallCredentials`'ı üretimden kaldırma,
  compose/env, test kanalı ayrımı.
- **Yazma izni:** `scripts/gen-dev-certs.sh`, `.gitignore` (yalnız `deploy/certs/`), `deploy/certs/.gitkeep`,
  `deploy/compose/compose.yaml`, `deploy/compose/.env.example`, `src/Services/Availability/**`,
  `src/Services/Booking/**` (yalnız kanal/Program/csproj), `tests/Booking.Tests/**` (yalnız kanal kuran dosyalar).
- **Yazma YASAK:** `docs/`, `specs/`, frontend, Payment, Catalog, Search, `scripts/*-smoke.sh`.
- **Okuma:** `AGENTS.md`, `docs/conventions.md`, `docs/testing.md`, spec/plan 0012,
  `src/Services/Booking/Booking.Api/Booking/Clients/AvailabilityGrpcChannel.cs`,
  `src/Services/Booking/Booking.Api/Program.cs`, `src/Services/Availability/Availability.Api/{Program.cs,Availability.Api.csproj,Dockerfile}`,
  `tests/Booking.Tests/Infrastructure/AvailabilityTestHost.cs`, `tests/Booking.Tests/AvailabilityTokenTests.cs`,
  `tests/Booking.Tests/{BookingIntegrationTests,BookingPaymentTests}.cs`, `deploy/compose/compose.yaml`.

## 2. Deliverable

### 2.1 `scripts/gen-dev-certs.sh` (yeni, çalıştırılabilir)
- `set -euo pipefail`; `openssl` varlığını kontrol eder; `deploy/certs/` yoksa oluşturur.
- Üretir: `ca.key` (0600) + `ca.crt` (10 yıl), `availability.key` + `availability.crt`
  (`subjectAltName=DNS:availability,DNS:localhost`, 397 gün, CA ile imzalı), `availability.pfx`
  (parola `GRPC_CERT_PASSWORD`, verilmezse **hata** — varsayılan parola yok).
- Idempotent: dosyalar varsa atlar; `--force` ile yeniden üretir. Özel anahtarlar ekrana **yazılmaz**.
- Sonda üretilen dosyaların adlarını listeler.

### 2.2 `.gitignore` + `deploy/certs/.gitkeep`
- `deploy/certs/` girişi eklenir; `.gitkeep` boş dosya (dizin repoda görünsün).

### 2.3 Availability (TLS listener)
- Compose:
  ```yaml
  Kestrel__Endpoints__Grpc__Url: https://+:8081
  Kestrel__Endpoints__Grpc__Protocols: Http2
  Kestrel__Endpoints__Grpc__Certificate__Path: /certs/availability.pfx
  Kestrel__Endpoints__Grpc__Certificate__Password: ${GRPC_CERT_PASSWORD:-change_me_cert}
  volumes:
    - ../../deploy/certs:/certs:ro,Z
  ```
  `Http` uç noktası (8080, HTTP/1.1) **değişmez** (`/health` için). Availability compose'da host'a port
  **publish etmez**; sağlık/negatif probe'lar web konteynerinden yapılır (aşağıda).
- `Availability.Api.csproj`/`Dockerfile` değişikliği gerekmiyorsa dokunma (sertifikalar mount ile gelir).

### 2.4 Booking (TLS istemci)
- `AvailabilityGrpcChannel.cs`:
  - `Create(string address, IServiceTokenProvider provider, string caPath, HttpMessageHandler? handler = null)`
    → `SslCredentials(File.ReadAllBytes(caPath))` + `CallCredentials`; **`UnsafeUseInsecureChannelCallCredentials` yok**.
    CA dosyası yoksa: `Create` içinde erken hata **verme** (kanal lazy); `CallCredentials` interceptor'ında
    değil, ilk çağrıda TLS el sıkışması başarısız olur → mevcut `Unavailable` eşlemesi (D-P8-4). Log:
    `availability.tls.ca_missing` (yalnız bir kez).
  - `internal static GrpcChannel CreateInsecureForTests(string address, IServiceTokenProvider provider,
    HttpMessageHandler handler)` → mevcut davranış (insecure + unsafe bayrak), adı ve XML yorumu
    "yalnız in-process TestServer" der.
- `Program.cs`: `Availability:GrpcAddress` varsayılanı `https://availability:8081`;
  `Availability:Grpc:CaPath` (varsayılan `/certs/ca.crt`) `Create`'e geçirilir.
- Compose `booking`: `Availability__GrpcAddress: https://availability:8081`,
  `Availability__Grpc__CaPath: /certs/ca.crt`, `volumes: ../../deploy/certs:/certs:ro,Z`.
- `Booking.Api.csproj`: `InternalsVisibleTo` → `Booking.Tests`, `Booking.Api` test erişimi için
  (`<ItemGroup><InternalsVisibleTo Include="Booking.Tests" /></ItemGroup>`), testler `CreateInsecureForTests`'a geçsin.
- `appsettings.json`: `Availability:Grpc:CaPath=/certs/ca.crt` (dev değeri), `GrpcAddress=https://availability:8081`.

### 2.5 Testler
- `tests/Booking.Tests/{Infrastructure/AvailabilityTestHost.cs,AvailabilityTokenTests.cs,BookingIntegrationTests.cs,BookingPaymentTests.cs}`:
  `Create` → `CreateInsecureForTests` (in-process; TLS yok). Assertion'lar **değişmez**.
- Yeni test **gerekmiyor**; üretim TLS yolu canlı smoke ile kanıtlanır (spec AC-4/5/6).

## 3. AC ↔ kanıt
| AC | Kanıt |
|---|---|
| AC-1 | `bash -n` + script çalıştırma (lead, desktop): dosyalar + SAN (`openssl x509 -text`) |
| AC-2 | canlı: web konteynerinden `fetch('http://availability:8080/health')` → 200; gRPC 8081 TLS |
| AC-3 | `grep -rn 'UnsafeUseInsecureChannelCallCredentials' src/Services/Booking` → yalnız `CreateInsecureForTests` |
| AC-4 | canlı `booking-smoke` PASS |
| AC-5 | canlı: yanlış CA ile recreate booking → `availability.unavailable`/503; doğru CA ile PASS |
| AC-6 | canlı: web konteynerinden `http2.connect('http://availability:8081')` → hata (TLS beklenir); `tls` ile kimliksiz → 401 |
| AC-7 | `dotnet test Kirala.slnx` → 297/297 |
| AC-8 | canlı `payment-smoke`, `auth-smoke`, `keycloak-smoke` PASS |

## 4. Kapılar
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home
export NUGET_PACKAGES=/home/umit/Belgeler/deepseek-harness/default-workspace/kirala/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
export KIRALA_TEST_RABBIT='amqp://kirala:change_me@10.200.0.2:5672/'
export KIRALA_TEST_MONGO='mongodb://10.200.0.2:27017'
dotnet build Kirala.slnx
dotnet test Kirala.slnx
bash -n scripts/gen-dev-certs.sh
python3 -c "import yaml;yaml.safe_load(open('deploy/compose/compose.yaml'))"
grep -n 'deploy/certs' .gitignore
```
Beklenen: 297/297, 0 kırmızı; script sözdizimi OK; compose geçerli; gitignore satırı var.

## 5. Durma koşulları (Kural 0)
- Kestrel PFX'i env ile yükleyemiyorsa (ör. parola/PEM farkı) **dur, ölçümü raporla** — sertifika
  doğrulamasını kapatmak yasak.
- `SslCredentials` ile `CallCredentials` birleşimi h2c'deki gibi bir kısıt veriyorsa **dur, sor**.
- SAN/`availability` adı çözülemiyorsa (ör. TLS SNI uyuşmazlığı) **dur, sertifika üretimini düzelt**;
  doğrulamayı gevşetme.
- Testlerde `CreateInsecureForTests` dışında (ör. üretim yolu, sahte handler) bir çözüm gerekiyorsa **dur, sor**.
- Kapsam dışı (Payment/edge TLS, mTLS, yeni bağımlılık) gerekiyorsa **dur, sor**.

## 6. Rapor
Build/test sayıları, `git diff --stat main...HEAD`, `git log --oneline main..HEAD` (`[plan 0012/P8-A]`),
AC↔kanıt tablosu, lead'in canlı komutları (sertifika üretimi + imaj + smoke + negatif testler),
sapmalar/riskler. Sertifika parolası/anahtarı rapora yazılmaz.
