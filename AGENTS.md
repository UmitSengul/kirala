# Kirala — Agent Guide

Çok pazarlı ekipman kiralama platformu: 6 servis + gateway + web. Monolit değil; sınırlar sözleşmeyle korunur.

## Altın kurallar
1. **Spec'siz iş yok.** `specs/<no>-*.md`; her kriterin ID'si (AC-1…) ve testi olur.
2. **Plan onaysız build yok.** Ajan planı sunar, insan onaylar.
3. **Minimal API.** Controller/MVC yasak.
4. **Para = `amount` + `currency`.** `decimal`; `double`/`float` yasak.
5. **Zaman = `TimeProvider`.** `DateTime.UtcNow`/`Now` yasak.
6. **Şüphedeysen DUR ve sor (Kural 0).** Varsayımla ilerleme; en fazla 3 soru.
7. **Kapsam dışına dokunma.** Yeni paket, migration, DB, auth: onaysız yasak.
8. **Test davranışı doğrular.** Her AC için test; sınır değerler (0/1/max/max+1) zorunlu.
9. **Kanıt:** build + test çıktısı + diff + AC↔test tablosu.
10. **Docs/spec tek kaynak.** Ajan `docs/` ve `specs/` düzenlemez; önerir.

## Nerede ne var
| İhtiyaç | Yer |
|---|---|
| Mimari, servis sınırları | `docs/architecture.md` |
| Kod kuralları | `docs/conventions.md` |
| Test stratejisi | `docs/testing.md` |
| Frontend standardı | `docs/frontend.md` |
| Git/commit/PR | `docs/git.md` |
| Roller | `docs/roles/` |
| Kurtarma (AP) | `docs/ap.md` |
| Görev paketi | `docs/agent-brief.md` |
| Bağlam haritası | `docs/context-map.md` |
| Proje durumu, olay kaydı (INC-*) | `docs/projectstatus.md` |
| Sözleşmeler | `docs/contracts/` |
| Kararlar (ADR) | `docs/decisions/` |

## Yasaklar
Controller · `double` para · `UtcNow` · onaysız paket/migration · spec dışı alan/uç · test silme/skip/zayıflatma · `docs/`+`specs/` düzenleme.
