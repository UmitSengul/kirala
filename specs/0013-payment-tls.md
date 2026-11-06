# 0013 — İç TLS: Payment HTTP hattı (P8-B, borç #41)

> Durum: **TASLAK — onay bekliyor** (2026-11-06). Plan: `specs/plans/0013-plan.md` (D-P8B-*).
> P8-A'nın (gRPC TLS) devamı: aynı desen, HTTP hattı.

## Intent
P8-A'da Booking → Availability gRPC TLS'e alındı; ama Booking → Payment hâlâ `http://payment:8080`.
Servis token'ı (`aud=payment-api`, rol `service`) iç ağda cleartext akıyor; ağa girebilen bir gözlemci
token'ı alıp süresi dolana kadar Payment'ta `capture`/`refund` çağırabilir. P8-B Payment'ı TLS'e alır ve
Booking'in HTTP istemcisine aynı özel-CA doğrulamasını uygular.

## Requirements (davranış)
1. **Sertifika:** `scripts/gen-dev-certs.sh` ek olarak `payment` sunucu sertifikası üretir
   (SAN `DNS:payment, DNS:localhost, IP:10.200.0.2` — son IP, smoke'un laptop'tan `10.200.0.2:5083`'e
   gitmesi için dev kolaylığıdır) + PFX (`GRPC_CERT_PASSWORD` ile aynı parola; tek parola iki servis).
2. **Payment TLS:** Kestrel 8080 **https**; compose port eşlemesi `5083:8080` değişmez; healthcheck
   `bash /dev/tcp` (TCP) olduğu için TLS'ten etkilenmez.
3. **Booking istemcisi TLS:** Payment HttpClient'ının primary handler'ı özel CA güveniyle kurulur
   (`SocketsHttpHandler.SslOptions` + `X509Chain` `CustomRootTrust`, SAN/name-mismatch reddi); CA yolu
   `Payment:CaPath` (varsayılan `/certs/ca.crt`). **Sistem köklerine güven yok, insecure'e düşüş yok.**
4. **Hata davranışı:** CA yok/yanlış → ilk çağrı TLS hatası → mevcut `payment.unavailable` (503);
   log `payment.tls.ca_missing` / TLS hatası bir kez. Startup çökmez.
5. **Smoke:** `payment-smoke.sh` HTTPS'e geçer; `CA_FILE` verilmezse net hata verir (`-k` yok).
   Token akışı ve iş senaryosu değişmez (tokensız 401 → tam akış).
6. **Kapsam dışı:** Payment'ın Keycloak'a giden JWKS/token çağrıları (HTTP) ve tarayıcı edge'i (nginx 8080,
   Keycloak 8081) **P8-C**'de TLS'e alınacak; mTLS P8-D. Catalog/Search HTTP okuma ayrı borç.

## Constraints
- Yeni NuGet yok; `System.Net.Security`/`X509Chain` yeterli.
- Testler: `WithRealPayment` primary handler'ı zaten override ediyor → TLS handler testte devreye girmez;
  mevcut testler değişmez, 297 korunur.
- Sertifika/parola repoda yok; `deploy/certs/` gitignore ve sync dışı.
- Mevcut sözleşmeler değişmez: Payment hata kodları, `Idempotency-Key`, 5 sn bütçe.

## Context (ölçülen)
- `deploy/compose/compose.yaml` payment: `ports: ["5083:8080"]`, healthcheck Dockerfile'da `bash /dev/tcp`.
- `Payment.Api/Dockerfile`: `ASPNETCORE_URLS=http://+:8080` (TLS için override gerekir).
- `Booking.Api/Program.cs`: Payment HttpClient 5 sn timeout + `ServiceTokenHandler`; testler
  `BookingApiFactoryPaymentExtensions.WithRealPayment` içinde `ConfigurePrimaryHttpMessageHandler` ile
  kendi handler'ını veriyor.
- P8-A'da CA doğrulama kodu `AvailabilityGrpcChannel` içinde; P8-B'de ortak yardımcıya çıkarılacak.

## Acceptance Criteria
- **AC-1** `scripts/gen-dev-certs.sh` `payment` sertifikası + PFX üretir; SAN'da `DNS:payment`,
  `DNS:localhost`, `IP:10.200.0.2` vardır; ikinci koşu idempotent; `.env` parolası PFX ile uyumlu.
- **AC-2** Payment 8080 **yalnız HTTPS**; `https://10.200.0.2:5083/health` **200**; container healthcheck
  **healthy** kalır; port eşlemesi değişmez.
- **AC-3** Booking → Payment TLS: `booking-smoke` **değişmeden PASS** (ödeme gerçek Payment'a TLS ile gider,
  201 `Confirmed`).
- **AC-4** **Yanlış CA** ile Booking yeniden başlatıldığında ödeme çağrısı **503 `payment.unavailable`**
  (insecure'e düşüş yok); doğru CA ile PASS.
- **AC-5** Payment'a cleartext HTTP isteği (`http://10.200.0.2:5083/health`) **TLS hatası/bağlantı reddi**
  alır; HTTP 200 dönmez.
- **AC-6** `payment-smoke.sh` (HTTPS + `CA_FILE`) **PASS** — tokensız 401 `auth.unauthenticated` +
  `WWW-Authenticate`, authorize 201 → replay 200 → decline 402 → capture/refund 200 → aşan iade 400 →
  GET 200. `CA_FILE` yoksa script net hata verir.
- **AC-7** `dotnet test Kirala.slnx` → **297/297**; Booking testleri TLS handler'ı devreye almaz.
- **AC-8** Regresyon: `keycloak-smoke`, `booking-smoke`, `auth-smoke` PASS; repoda sertifika/anahtar yok
  (`git ls-files deploy/certs` → `.gitkeep`).

### Sınır değerleri (kanıtta ayrıca)
- `Payment:CaPath` boş/boş dosya → 503 + tek log satırı (çağrı başına gürültü yok).
- Sertifika SAN'ı `payment` yerine yalnız `localhost` → `payment.unavailable` (name mismatch reddi).
- PFX parolası yanlış → Payment unhealthy (Kestrel sertifika yükleyemez); `.env` ile script parolası aynı olmalı.

## Revizyonlar
- rev 1 (2026-11-06): ilk taslak.

## Definition of Done
- [ ] AC-1…AC-8 kanıtlı; 297 test korunur; yeni NuGet yok
- [ ] `payment-smoke.sh` HTTPS + `CA_FILE`; `-k`/insecure yok
- [ ] Sertifika/anahtar repoda yok; sync dışı; `.env.example` parola yer tutucusu
- [ ] Canlı: payment-smoke PASS + yanlış-CA 503 + cleartext ret kanıtı
- [ ] `docs/security.md`, `docs/runbook.md` (Payment TLS, CA_FILE) güncel

## Verification Evidence
- (P8-B tamamlanınca doldurulacak)

## Scorecard
| Metrik | Değer |
|---|---|
| Spec revizyon sayısı | |
| Düzeltme turu sayısı | |
| Bulgu gerçek/gürültü | |
| Regresyon | |
| Kaçan hata | |
