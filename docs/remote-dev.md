# Uzak Geliştirme — Kod burada, çalıştırma desktop'ta

## Topoloji
```
Laptop (bu repo, master)                 Desktop (10.200.0.2, WireGuard)
┌─────────────────────────┐   rsync     ┌──────────────────────────────┐
│ editör + ajan + git     │ ─────────►  │ ~/kirala (çalıştırma kopyası)│
│ frontend dev (ops.)     │             │ Docker: PG, Mongo, Redis,    │
│                         │  SSH/WG     │ RabbitMQ, Keycloak, Nginx    │
└─────────────────────────┘ ◄─────────► └──────────────────────────────┘
```

**Kural:** Tek gerçek kaynak laptop’taki repo’dur. Desktop’taki kopya **türetilmiştir**; orada elle düzenleme yapılmaz, `git` geçmişi tutulmaz.

## Neden desktop?
- Docker/Podman, DB, broker, Keycloak orada; laptopta Docker yok.
- Testcontainers entegrasyon testleri desktop’ta koşar.
- Kod laptopta kalır; yalnızca çalıştırma için senkron kopya gerekir (build context olmadan imaj üretilemez).

## Erişim
- **WireGuard IP:** `10.200.0.2` (LAN IP `10.68.94.170` agent’tan erişilemiyor).
- SSH anahtar tabanlı; parola yok.
- `ssh`/`rsync` sistem konfigürasyonu bozuksa: `SSH_OPTS="-F /dev/null"`.
- SSH’ı internete açmayın; WireGuard içinde kalsın.

## Senkron
```bash
./scripts/sync-desktop.sh --dry-run   # önizleme
./scripts/sync-desktop.sh             # gönder
```
- `--delete` vardır: desktop’ta repo dışında üretilmiş dosyalar silinir.
- Hariç: `.git`, `node_modules`, `.next`, `bin`, `obj`, `.env`, `volumes`, loglar.
- `.env` **gönderilmez**; desktop’ta bir kez `cp .env.example .env` yapılır.
- Varsayılan hedef: `umit@10.200.0.2:~/kirala`. Değiştirmek için:
  ```bash
  REMOTE=umit@10.200.0.2 REMOTE_DIR=~/kirala ./scripts/sync-desktop.sh
  ```

## Compose
```bash
ssh umit@10.200.0.2
cd ~/kirala/deploy/compose
cp -n .env.example .env          # ilk sefer

# Tek Postgres (VPS benzeri)
docker compose -f compose.yaml --profile single up -d

# Servis başına Postgres (yerel geliştirme)
docker compose -f compose.yaml -f compose.db-split.yaml --profile split up -d

docker compose -f compose.yaml --profile single ps
docker compose -f compose.yaml --profile single logs -f
docker compose -f compose.yaml --profile single down      # veri korunur
# down -v: volume'ları siler (veri kaybı)
```

Portlar: `8080` Nginx · `8081` Keycloak · `15672` RabbitMQ · `5432-5436` Postgres · `27017` Mongo · `6379` Redis.

## Laptoptan erişim
1. **Doğrudan (WireGuard):** `http://10.200.0.2:8080`, `http://10.200.0.2:8081`, `http://10.200.0.2:15672`
2. **SSH tüneli (host/TLS derdi yok):**
   ```bash
   ssh -L 8080:localhost:8080 -L 8081:localhost:8081 umit@10.200.0.2
   ```
   Sonra `http://localhost:8080`.
3. **Host adları (opsiyonel):** `/etc/hosts` → `10.200.0.2 de.kirala.test us.kirala.test tr.kirala.test ru.kirala.test api.kirala.test`
   TLS/mkcert **şimdilik yok**; desktop/P8 aşamasında eklenecek.

## Testcontainers / entegrasyon testleri
- Docker desktop’ta olduğu için Testcontainers **orada** koşar:
  ```bash
  ssh umit@10.200.0.2
  cd ~/kirala
  dotnet test tests/<Servis>.Tests
  ```
- Testler host portlarına değil, Testcontainers’ın rastgele portlarına bağlanır; çalışan compose ile çakışmaz.
- Laptopta yalnızca birim testleri (`dotnet test` projeleri Docker gerektirmiyorsa) koşar.

## Sık sorunlar
| Belirti | Neden | Çözüm |
|---|---|---|
| `Bad owner or permissions on /etc/ssh/...` | sistem ssh config izinleri | `SSH_OPTS="-F /dev/null"` veya `sudo chmod 644 <dosya>` |
| `Connection timed out` (LAN IP) | agent/LAN yolu kapalı | WireGuard `10.200.0.2` kullan |
| `port is already allocated` | önceki compose ayakta | `docker compose ... down` veya portu değiştir |
| `pg_isready` başarısız | init/volume sorunu | `docker compose logs postgres`; gerekirse `down -v` |
| rsync `--delete` fazla sildi | yanlış `REMOTE_DIR` | önce `--dry-run` |

## Sınırlar
- Kod desktop’ta **çalıştırılır**, geliştirilmez.
- Sırlar repo’ya ve senkron kopyaya girmez; `.env` desktop’ta yönetilir.
- Desktop kapalıysa entegrasyon/E2E testleri koşmaz; birim testleri laptopta koşar.
