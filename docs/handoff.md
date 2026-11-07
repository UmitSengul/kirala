# Devam Notu — 2026-11-07 oturumu (format öncesi)

> Bu not, makineler formatlanmadan önce bırakıldı. Format sonrası **buradan devam**.
> Ayrıntılı oturum yedeği: `/mnt/yedek/kirala-oturum-2026-11-07/` (özet + konuşma dökümü +
> ham oturum kaydı + tüm dalları içeren git bundle). Uyarı: bu dizin **aynı fiziksel diskte**
> (`nvme0n1p5`); laptop formatlanacaksa harici ortama da kopyalanmalı.

## Durum

| Dilim | Durum |
|---|---|
| P20-A satıcı ürün yönetimi | ✅ kapandı — merge `aeb197d`, tag `p20a`; 403/403 + canlı `seller-smoke` + BFF + arama tutarlılığı |
| P20-B Settlement (komisyon defteri) | ✅ kapandı — merge `9f6c625`, tag `p20b`; 465/465 + canlı `settlement-smoke` + defter `drift=0.00` |
| P20-C hakediş + payout simülasyonu | ⏸️ kod hazır, **doğrulanmadı** — dal `p20c-payouts` (`1b4991e`), ajan 514/514 + frontend build; lead süiti/canlı smoke/kapanış yapılmadı |

`main` = `279760d`. Worktree: `../kirala-p20c` (dal `p20c-payouts`).

## P20-C'yi bitirmek için

1. `git checkout p20c-payouts` (veya worktree'de çalış) → bağımsız tam süit (beklenen **514/514**;
   `KIRALA_TEST_DB=10.200.0.2` — ayrıntı `docs/testing.md` / `docs/agent-brief.md`).
2. `SSH_OPTS="-F /dev/null" ./scripts/sync-desktop.sh` → desktop'ta settlement + web imajı
   (`--network=host`) → `compose up -d --no-deps settlement web`.
3. `payout-smoke.sh` + `settlement-smoke.sh` + `seller-smoke.sh` + `auth-smoke.sh` + `booking-smoke.sh`
   (komutlar `docs/runbook.md` §P20-C ve `scripts/`; INC-51: test koşusuyla aynı anda smoke yok).
4. `/[locale]/seller` Hakediş bölümü EN/TR ekran görüntüsü → `docs/screenshots.md`.
5. Kapanış: spec `0027-payouts.md` kanıt/DoD, plan durumu, `docs/projectstatus.md` §1/§4/§5,
   `docs/runbook.md` §P20-C → `git merge --no-ff p20c-payouts` + tag `p20c`.

## Sıradaki işler

1. **P19** — gözlemlenebilirlik: OTel + Jaeger trace, `/metrics`, alarm eşikleri, traceId'nin
   Problem yanıtlarında uçtan uca taşınması.
2. **#1** — docs tutarlılık kapanışı (README P9'da kalmış; borç triyajı).
3. Öne çıkan borçlar: #56 arama tombstone, #57 frontend lint, #59 settlement DLQ replay,
   #60 defter düzeltme ucu, #45 jti denylist, #29 arama kalitesi, #7 pazar alt alan adları, #3 frontend testleri.

## Format sonrası ortam hatırlatması

- Laptop'ta docker **yok**; çalıştırma desktop'ta (`umit@10.200.0.2:~/kirala`, `docker -c default`).
- `deploy/certs/` ve `deploy/compose/.env` repoda değil: `scripts/gen-dev-certs.sh --force`,
  `.env.example` kopyası + `keycloak-smoke.sh` (istemci secret senkronu).
- Repoyu bundle'dan kur: `git clone kirala-tum-dallar.bundle kirala` (tüm dallar/tag'ler içinde).
