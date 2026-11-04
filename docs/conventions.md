# Kod Kuralları

## Genel
- Kod İngilizce; doküman/commit Türkçe olabilir.
- Bir dosya tek sorumluluk; 300 satırı geçen sınıf bölünür.
- Erken soyutlama yok (YAGNI); her soyutlama ADR veya spec gerekçeli.

## Katmanlar
`Api → Application → Domain → Infrastructure`. Bağımlılık içe doğru.
- `Domain`: iş kuralları, durum makineleri; altyapı paketi yok.
- `Application`: use-case, port arayüzleri.
- `Infrastructure`: EF, HTTP, mesajlaşma.
- `Api`: minimal API endpoint'leri; iş kuralı yok.

## API
- Minimal API; endpoint'ler `Endpoints/` altında statik sınıflar.
- DTO `record`; API'de entity dönmez.
- Hata: `Results.Problem` + `code` + `errors`; `application/problem+json`.
- Kullanıcı metni API'de yok; istemci `code`'u çevirir.
- Sayfalama: `page` (≥1), `pageSize` (1–100); varsayılan 1/20.
- `Idempotency-Key` zorunlu: booking create, capture, refund.
- `X-Request-Id` kabul edilir, yoksa üretilir.

## Para
- Her alan `{ amount: decimal, currency: ISO4217 }`.
- `double`/`float` yasak; JSON'da number.
- Yuvarlama: satır toplamı half-up; FX half-even; tek yardımcıda.

## Zaman
- `TimeProvider` enjekte edilir; `DateTime.UtcNow`/`Now` yasak.
- Saklama UTC (`timestamptz`); gün sınırı ekipmanın saat diliminde.
- DST sınır testleri zorunlu.

## Test
- xUnit; test adı `AC_<no>_<davranış>`.
- Sınır değer: 0, 1, max, max+1, `int.MaxValue`.
- `Task.Delay`/sleep yok; `FakeTimeProvider`.
- Kırmızı testte önce karar: kod/test/spec (AP-02).

## Git
- Branch: `feature/<spec-no>-<ad>`; spec'siz branch yok.
- Commit: Conventional Commits + plan atfı: `feat(catalog): items endpoint [plan 0001/2]`.
- `main` korumalı; force push/history silme yasak; geri alma `revert`.
- PR: şablon + yeşil CI + kriter↔test + kanıt.
