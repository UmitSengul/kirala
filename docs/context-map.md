# Bağlam Haritası

| İş | Oku | Yazma izni |
|---|---|---|
| Mimari karar | `docs/architecture.md` + ilgili ADR | `docs/decisions/` (öneri) |
| Servis implementasyonu | spec + sözleşme + `docs/conventions.md` | ilgili `src/Services/<X>/**` |
| Test | spec + `docs/testing.md` | ilgili `tests/<X>.Tests/**` |
| Frontend dilimi | `docs/frontend.md` + mini-spec | `frontend/**` |
| Altyapı | `deploy/` + `docs/runbook.md` | `deploy/**`, `infra/**` |

Kural: 1.300 satırlık ana planı okumaya çalışma; bu haritadaki dosyaları oku.
