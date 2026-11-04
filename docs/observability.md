# Gözlemlenebilirlik

## Trace
OpenTelemetry; HTTP, gRPC, EF Core, MassTransit enstrümantasyonu. W3C `traceparent` tüm sınırlarda taşınır.

## Correlation
Nginx `X-Request-Id` üretir (yoksa); servisler log ve event'e taşır. Aynı kimlik HTTP → gRPC → RabbitMQ boyunca korunur.

## Log
Yapılandırılmış JSON: `ts`, `level`, `service`, `traceId`, `spanId`, `route`, `status`, `duration`, `code`. PII maskeli; kart verisi yok.

## Metrikler
`http_server_duration` (p95), `booking_created_total`, `hold_conflict_total`, `payment_failure_total`, `outbox_pending_age_seconds`, `consumer_lag`.

## Sağlık
`/health/live` (süreç ayakta), `/health/ready` (DB/Redis/Rabbit erişimi). Graceful shutdown.

## Alarm (P6)
outbox yaşı > 60 sn · ödeme hata oranı > %5 · p95 > 500 ms · consumer lag > 100.

## Kural
Yeni dış çağrı veya consumer eklendiğinde **trace + metrik aynı PR'da** gelir.
