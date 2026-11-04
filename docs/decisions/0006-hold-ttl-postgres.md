# ADR-0006 — Hold süresi Postgres'te; Redis ertelendi

**Durum:** Kabul · **Tarih:** 2026-11-04 · **Karar:** D-P2-1 (`specs/plans/0001-plan.md`)

## Bağlam
Spec 0001 "Hold TTL için Redis; Redis kaybolursa Postgres'ten kurtarılabilir" diyordu. Uygulamada
hold'un süresi `holds.expires_at` alanında tutuluyor ve çakışma `EXCLUDE USING gist` kısıtıyla
DB'de korunuyor. Redis devrede olsaydı süre dolması için **ikinci bir doğruluk kaynağı** ve
ikinci bir test altyapısı (Testcontainers Redis) gerekirdi.

## Karar
- **Doğruluk kaynağı Postgres.** Hold süresi `expires_at` ile ifade edilir; Redis anahtar süresi
  karar vermez.
- **Expire-on-read:** `CheckAvailability` ve `CreateHold` girişinde süresi geçmiş `held`
  satırlar tek `UPDATE` ile `expired` yapılır. Arka plan işi yok.
- Redis, P2c'de **yalnız hızlandırıcı** olarak eklenebilir (süre dolduğunda bildirim/sweep
  aralığını kısaltmak için); kaybolduğunda sistem doğru çalışmaya devam eder.

## Sonuçlar
+ Tek doğruluk kaynağı; yarış ve TTL aynı yerden kanıtlanır (AC-4, AC-5).
+ Test altyapısı sade: Postgres yeterli, `FakeTimeProvider` ile zaman kontrol edilir.
+ Redis çökse bile envanter doğru kalır.
− Süre dolması **istek anında** fark edilir; kimse istemezse satır `held` kalır (sweep gecikir).
− Uzun süre trafik olmayan ürünlerde temizlik gecikir; raporlama `expires_at <= now()` filtresi
  kullanmalı.
− Bildirim (outbox/event) gecikir; P6'da sweep + event ile çözülecek.

## Alternatifler
- **Redis TTL tek kaynak:** hızlı ama kalıcılık garantisi zayıf; Redis restart'ında hold'lar
  kaybolur veya erken serbest kalır. Reddedildi.
- **Postgres `pg_cron` / zamanlanmış job:** süre dolmasını arka planda temizler; ek altyapı ve
  test edilebilirlik kaybı. P2c'de sweep olarak değerlendirilebilir.
