# ADR-0005 — Pazar, dil ve para çözümlemesi

**Durum:** Kabul · **Tarih:** 2026-11-04

## Bağlam
Kullanıcı Almanya'da Türkçe gezinebilir; Rusya'da İngilizce gezinebilir. Dil, pazar ve para birimi farklı eksenlerdir.

## Karar
- **Pazar = alt alan adı** (`us`, `de`, `tr`, `ru`); **dil = yol** (`/en`, `/de`, `/tr`, `/ru`).
- Dil sırası: yol → çerez → profil → `Accept-Language` → pazar varsayılanı.
- Pazar sırası: alt alan adı → çerez → profil → geo-IP **önerisi** → `us`.
- **IP dili belirlemez**; yalnızca pazar önerir. Açık seçim her zaman kazanır.
- İlk istekte 302 ile açık URL'ye yönlendirme; `Vary` karmaşası yok.
- Para pazarın birimidir; çevrim gösterimi yok. Raporlama bazı USD, `fx_rate_to_usd` snapshot.
- Vergi modu pazar bazlı: US hariç (%8,25 demo), DE/TR/RU dahil.
- Yasal metinler pazarın resmî dilinde.

## Sonuçlar
+ Dil ve pazar bağımsız; gerçek kullanıcı davranışı modellenir.
+ SEO ve önbellek için URL nettir.
− 4 alt alan adı, 4 dil, 16 kombinasyon; test matrisi gerekir.
− Geo-IP yanılabilir; manuel geçiş şart.

## Alternatifler
- Tek alan adı + çerez: paylaşılan link pazarı taşımaz.
- IP'den dil tahmini: güvenilmez (VPN, çok dilli ülkeler).
