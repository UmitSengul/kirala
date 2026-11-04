# ADR-0002 — Senkron ve asenkron iletişim

**Durum:** Kabul · **Tarih:** 2026-11-04

## Bağlam
Bazı akışlar anında yanıt ister (müsaitlik, hold), bazıları yan etkidir (arama indeksi, bildirim).

## Karar
| Durum | Yöntem |
|---|---|
| Anında tutarlılık, iç çağrı | **gRPC** (deadline zorunlu) |
| Kullanıcıya veri | **REST** (RFC 7807) |
| Yan etki, fan-out, yavaş iş | **Event + outbox** |
| Uzun iş akışı | **Saga** (Booking orkestrasyonu) |

Yasaklar: A→B→C senkron zinciri; event'i request/response gibi kullanmak; aynı veriyi iki servisin yazması.

## Sonuçlar
+ Hata ve gecikme izole edilir; tüketici eklemek üreticiyi değiştirmez.
− Eventual consistency: kullanıcıya "işleniyor" durumu anlatılmalı.
− Outbox/inbox ve idempotency zorunlu hale gelir.

## Alternatifler
- Her şey REST: kırılgan zincir, yük altında katlanan gecikme.
- Her şey event: anında yanıt gereken yerde karmaşa.
