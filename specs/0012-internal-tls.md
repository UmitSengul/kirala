# 0012 — İç TLS: gRPC hattı (P8-A, borç #39)

> Durum: **UYGULANDI** (2026-11-06; merge `e277b63`, tag `p8a`). Plan: `specs/plans/0012-plan.md` (D-P8-*).
> Bu dilim, P6-C2'de bilerek bırakılan **cleartext gRPC** borcunu (#39) kapatır.

## Intent
P6-C2'de Booking → Availability gRPC hattı kimlik kazandı ama taşıma **h2c**: servis token'ı iç ağda
cleartext akıyor ve gRPC istemcisi `CallCredentials`'ı gönderebilmek için
`UnsafeUseInsecureChannelCallCredentials = true` taşıyor. Ağa girebilen bir gözlemci token'ı okuyup
süresi dolana kadar Availability adına çağrı yapabilir. P8-A bu hattı TLS'e alır, "unsafe" bayrağını
**üretim kodundan** kaldırır ve sertifika doğrulamasının gerçekten yapıldığını kanıtlar.

## Requirements (davranış)
1. **Dev sertifika üretimi:** `scripts/gen-dev-certs.sh` yerel bir CA ve `availability` + `localhost`
   SAN'lı sunucu sertifikası üretir (PFX + CA PEM). Tekrar koşu idempotenttir; çıktı `deploy/certs/`
   altındadır ve **repoya girmez** (gitignore).
2. **Availability gRPC TLS:** 8081 uç noktası `https` + HTTP/2 olur; `/health` 8080'de HTTP/1.1 kalır
   (compose healthcheck değişmez).
3. **Booking istemcisi TLS:** kanal `https://availability:8081` adresine TLS ile bağlanır. Dev CA'ya güven
   **`SocketsHttpHandler.SslOptions` üzerindeki özel kök güveniyle** (`X509Chain` + `CustomRootTrust`,
   SAN/name-mismatch reddi) yapılır — ölçüldü: `GrpcChannel`, `SslCredentials(ca)`'yı desteklemez
   (`SslCredentials with non-null arguments is not supported by GrpcChannel`). `SslCredentials()` boş +
   `ChannelCredentials.Create(ssl, callCredentials)` kullanılır; **`UnsafeUseInsecureChannelCallCredentials`
   üretim yolundan kalkar** (test yolunda, in-process TestServer için kalabilir ve açıkça işaretlenir).
4. **Sertifika doğrulaması gerçek:** yanlış/eksik CA ile bağlantı **kurulmaz**; insecure'e sessiz düşüş yok.
   Hata mevcut sözleşmeye uyar: `availability.unavailable` → Booking 503.
5. **h2c kapanır:** 8081'e cleartext HTTP/2 isteği ile gRPC çağrısı yapılamaz (TLS el sıkışması beklenir).
6. **Kanıt:** `booking-smoke` PASS (hold TLS üzerinden oluşur), testler 297 korunur, canlı probe'lar
   (TLS ile 401, cleartext ile başarısız) raporlanır.
7. Kapsam dışı (bilinçli): Booking → Payment HTTP TLS'i (P8-B), tarayıcı edge TLS'i/nginx 443 ve Keycloak
   HTTPS (P8-C), mTLS istemci sertifikası (P8-D). Her biri ayrı borç.

## Constraints
- Yeni NuGet yok (`Grpc.Net.Client` + `SslCredentials` yeterli).
- Sertifika/parola **repoda yok**; dev PFX parolası env'den (`GRPC_CERT_PASSWORD`), `.env.example` yer tutucu.
- Testler gerçek doğrulama yolundan geçmeye devam eder; auth testleri (AC-29…AC-33) zayıflatılmaz.
- Mevcut 297 .NET testi korunur; `next`/frontend değişmez.

## Context (ölçülen)
- `deploy/compose/compose.yaml:113-127` Availability: 8080 HTTP/1.1 (`/health`), 8081 h2c (gRPC).
- `src/Services/Booking/Booking.Api/Booking/Clients/AvailabilityGrpcChannel.cs`: `ChannelCredentials.Insecure` +
  `UnsafeUseInsecureChannelCallCredentials = true` (borç #39 yorumu kodda).
- `scripts/dev-certs` dizini **boş** (yer tutucu); sertifika üretimi yok.
- Booking `Availability__GrpcAddress=http://availability:8081` (compose).
- Testler kanalı `AvailabilityGrpcChannel.Create(address, provider, handler)` ile in-process TestServer'a bağlar.

## Acceptance Criteria
- **AC-1** `scripts/gen-dev-certs.sh` çalışır: CA + sunucu sertifikası (SAN `DNS:availability`, `DNS:localhost`)
  üretir; ikinci koşu mevcut dosyaları bozmaz; `deploy/certs/` gitignore'da; script sır yazdırmaz.
- **AC-2** Availability 8081 yalnız TLS+HTTP/2 kabul eder; `/health` (8080) tokensız **200** kalır.
- **AC-3** Üretim kodunda `UnsafeUseInsecureChannelCallCredentials **yok**
  (`grep -rn 'UnsafeUseInsecureChannelCallCredentials' src/Services/Booking/Booking.Api` yalnız test yolu/`InternalsVisibleTo` dışında eşleşmez; test dosyalarında olabilir).
- **AC-4** Canlı: `booking-smoke` **değişmeden PASS** — Booking → TLS gRPC → hold → 201 `Confirmed`.
- **AC-5** Yanlış CA ile Booking yeniden başlatıldığında Availability çağrısı **başarısız** olur ve
  Booking 503 `availability.unavailable` döner (sessiz insecure düşüş yok); doğru CA ile tekrar PASS.
- **AC-6** 8081'e **cleartext** HTTP/2 gRPC isteği (node `http2.connect('http://availability:8081')`) başarısız
  olur (TLS beklenir; yanıt yok/bağlantı hatası). TLS ile aynı istek kimliksiz → **401**.
- **AC-7** Testler: `dotnet test Kirala.slnx` → **297/297**; auth testleri (AC-29…AC-33) değişmeden yeşil;
  test kanalı in-process (TLS'siz) yolu açıkça işaretli.
- **AC-8** Regresyon: `booking-smoke`, `payment-smoke`, `auth-smoke` PASS; `keycloak-smoke` PASS.

### Sınır değerleri (kanıtta ayrıca)
- CA dosyası yok/boş → Booking startup'ta mı ilk çağrıda mı hata veriyor? Karar: **ilk çağrıda**
  `availability.unavailable` + log; startup çökmez (kanal lazy).
- Yanlış SAN (`availability` yerine `localhost`) → sertifika reddi (kanıt: yanlış CA ile aynı sınıf hata).
- PFX parolası yanlış → Availability startup hatası (Kestrel sertifikayı yükleyemez; container unhealthy).

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.
- rev 2 (2026-11-06): `SslCredentials(ca)`'nın GrpcChannel'da desteklenmediği ölçüldü; özel CA doğrulaması
  `SocketsHttpHandler.SslOptions` üzerinden tanımlandı (D-P8-3 rev 2).

## Definition of Done
- [x] AC-1…AC-8 kanıtlı; 297 test korunur (bir Postgres-timeout flake'i tek başına PASS); yeni NuGet yok
- [x] Sertifika dosyaları/parola repoda yok (`git ls-files deploy/certs` → yalnız `.gitkeep`); `.env.example` yer tutucu; `deploy/certs/` gitignore
- [x] Üretim kodunda `UnsafeUseInsecureChannelCallCredentials` yalnız `CreateInsecureForTests` içinde; dangerous validator yok
- [x] Canlı: booking-smoke PASS (TLS) + yanlış-CA → 503 + cleartext istek yanıtsız kapanıyor + TLS'te kimliksiz 401
- [x] `docs/security.md`, `docs/runbook.md` (sertifika üretimi/rotasyonu) güncel

## Verification Evidence
- AC-1: desktop'ta `scripts/gen-dev-certs.sh` — SAN `DNS:availability, DNS:localhost`, 397 gün, PFX parolası
  env ile doğrulandı; ikinci koşu sha256'ları değiştirmedi (idempotent); `git ls-files deploy/certs` yalnız `.gitkeep`.
- AC-2: `https://+:8081` + HTTP/2; web konteynerinden `http://availability:8080/health` → **200**.
- AC-3: `grep -rn UnsafeUseInsecureChannelCallCredentials src/` → yalnız `AvailabilityGrpcChannel.cs` (test metodu);
  `DangerousAcceptAnyServerCertificateValidator` → yok.
- AC-4: `booking-smoke` **PASS** — Booking TLS üzerinden Availability'ye gidiyor, 201 `Confirmed`.
- AC-5: yanlış CA (`Availability__Grpc__CaPath=/wrong-ca/ca.crt`) ile recreate → `create` **503
  `availability.unavailable`**, log'da TLS el sıkışma hatası; doğru CA ile recreate → **PASS**.
- AC-6a: web konteynerinden cleartext `http2.connect('http://availability:8081')` + gRPC isteği → **yanıtsız kapandı**
  (TLS zorunlu; plaintext HTTP/2 yok). AC-6b: TLS + kimliksiz istek → **HTTP 401 + `www-authenticate: Bearer`**.
- AC-7: `dotnet test Kirala.slnx` → **297/297**; ilk koşuda `Payment.Tests.AC_12_20_paralel_tek_odeme`
  Postgres timeout ile kırmızı, tek başına **PASS** (uzak DB flake'i, kod değil).
- AC-8: `keycloak-smoke`, `payment-smoke`, `auth-smoke` **PASS**.
- Not: `SslCredentials(ca)`'nın GrpcChannel'da desteklenmediği ölçüldü (D-P8-3 rev 2); özel CA doğrulaması
  `SocketsHttpHandler.SslOptions` + `X509Chain` `CustomRootTrust` ile.

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | 2 (rev 2: GrpcChannel SslCredentials kısıtı) |
| Düzeltme turu sayısı | 1 (tasarım sapması, lead onaylı) |
| Bulgu gerçek/gürültü | 1 gerçek (GrpcChannel kısıtı) / 1 flake (Postgres timeout) |
| Regresyon | 0 |
| Kaçan hata | 0 |
