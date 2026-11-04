# Runbook

## Ayağa kaldırma
```bash
cd deploy/compose
cp .env.example .env
docker compose -f compose.yaml --profile single up -d     # tek Postgres
# veya
docker compose -f compose.yaml -f compose.db-split.yaml --profile split up -d
```

## Sağlık
- Nginx: http://localhost:8080/healthz
- RabbitMQ: http://localhost:15672 (kirala / .env)
- Keycloak: http://localhost:8081

## Sık sorunlar
| Belirti | Olası neden | Çözüm |
|---|---|---|
| Port bağlanamıyor | Başka konteyner/yerel servis | `ss -ltnp` ile kontrol, portu değiştir |
| Nginx 502 | web servisi yok (P0 normal) | P1'de `web` eklenince |
| Keycloak açılmıyor | 8081 dolu | `KEYCLOAK_PORT` ile değiştir |
| Postgres init çalışmadı | volume önceden var | `docker compose down -v` (veri kaybı!) |

## Sertifika (opsiyonel)
Yerel geliştirme **HTTP** ile yapılır; mkcert gerekmez. TLS yalnızca desktop/P8 aşamasında:
`scripts/dev-certs` → `infra/nginx/certs/`, sonra Nginx'e 443 server bloğu eklenir.

## Log / trace
P6'da Jaeger + OTel eklenecek; şimdilik `docker compose logs -f <servis>`.
