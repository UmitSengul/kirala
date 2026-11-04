# Test Stratejisi

| Katman | Araç | Kapsam |
|---|---|---|
| Birim | xUnit + FluentAssertions | Domain, durum makinesi |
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
