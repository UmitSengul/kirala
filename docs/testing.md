# Test Stratejisi

| Katman | Araç | Kapsam |
|---|---|---|
| Birim | xUnit + yerleşik `Assert` (FluentAssertions **yok**) | Domain, durum makinesi |
| Entegrasyon | Testcontainers | Repository, endpoint, consumer |
| Sözleşme | OpenAPI + event şema | Üretici/tüketici |
| Mimari | IL/analizör | Controller yok, `double` yok, `UtcNow` yok |
| E2E | Playwright | Giriş → arama → hold → ödeme |
| Yük | k6 | 100 VU, hold yarışı |
| Mutasyon | Manuel (P6'da Stryker) | Para, yetki, eşzamanlılık |

## Kurallar
- Her AC'nin en az bir testi; ad `AC_<no>_...`.
- Sınır değer analizi zorunlu: 0, 1, max, max+1, `int.MaxValue`.
- Kırmızı testte önce karar: kod mu, test mi, spec mi (AP-02).
- Assert zayıflatma, silme, skip **yasak**.
- Zaman `FakeTimeProvider`; gerçek ağ yok (WireMock).
- Test sayısı kalite değildir; kapsam ve sınır matrisi esastır.
- **Altyapı değişikliği stub'la doğrulanmaz.** Compose/nginx/realm gibi konfigürasyonlar gerçek çalıştırmayla sınanır: `docker compose up` sonrası `docker compose ps` **healthy** olmalı, uç nokta 200 dönmeli. (P2 dersi: stub'ı geçen healthcheck, compose değişken interpolasyonu yüzünden canlıda hiç geçmiyordu.)
