# ADR-0004 — Veri sahipliği ve izolasyon

**Durum:** Kabul · **Tarih:** 2026-11-04

## Bağlam
Servisler aynı PostgreSQL kümesinde çalışabilir; ancak veri sahipliği karışırsa sınırlar çöker.

## Karar
- Her servis **yalnız kendi veritabanına** bağlanır; çapraz sorgu ve foreign key yok.
- Yerel: 5 ayrı Postgres konteyneri. VPS: tek Postgres + 5 ayrı veritabanı + ayrı roller.
- Rezervasyon anında pazar/para/vergi bilgisi **snapshot** edilir; sonradan değişmez.
- Migration'lar servis içinde, numaralı, geri alınabilir; üretimde onaylı adım.
- Okuma modeli (Search) event ile beslenir; kaynak of truth değildir.

## Sonuçlar
+ Mantıksal izolasyon korunur; tek instance maliyeti düşük.
+ Snapshot sayesinde geçmiş kayıtlar bozulmaz.
− VPS'te tek instance tek arıza noktası; yedekleme DB bazında.
− Servisler arası JOIN yok; veri tekrarı kaçınılmaz.

## Alternatifler
- Paylaşılan şema: hızlı başlangıç, hızlı çürüme.
- Servis başına fiziksel sunucu: izolasyon güçlü, maliyet yüksek.
