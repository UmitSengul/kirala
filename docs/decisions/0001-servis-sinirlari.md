# ADR-0001 — Servis sınırları

**Durum:** Kabul · **Tarih:** 2026-11-04

## Bağlam
Ekipman kiralama; envanter (zaman aralığı), sipariş, ödeme, arama, bildirim ve kimlik farklı değişim hızlarına ve veri şekillerine sahip. Ekip küçük; dağıtık sistem maliyeti göze alınmalı.

## Karar
Altı servis + edge gateway + web/BFF:
Catalog (envanter tanımı), Availability (zaman aralığı + hold), Booking (yaşam döngüsü + saga), Payment (dış sağlayıcı), Search (okuma modeli), Notification (yan etki). Identity Keycloak'tır.

- **Availability ayrı:** envanterin tek sahibi; hold/çakışma kararı tek yerde. Booking ile birleşirse kural her özellikte yeniden doğar.
- **Search ayrı:** farklı teknoloji (Mongo) ve okuma/yazma oranı; eventual consistency'nin görünür olduğu yer.
- **Payment ayrı:** dış dünyaya açılan tek kapı; hata/tekrar/belirsizlik orada yaşar.
- **Notification ayrı:** yan etki; iş akışını bloklamaz, devre dışı bırakılabilir.

## Sonuçlar
+ Sınırlar testle ve sözleşmeyle korunur; bağımsız değişim mümkün.
+ Hata izolasyonu: ödeme çökse bile katalog ayakta.
− Operasyonel yük: 7 deployable, broker, dağıtık iz.
− Yerel geliştirme için compose ve testcontainers şart.

## Alternatifler
- **Modüler monolit:** daha basit; ancak bu projenin amacı servis sınırlarını ve dağıtık tutarlılığı öğrenmek. Reddedildi.
- **Tablo başına servis:** aşırı bölünme; dağıtık transaction'ı zorunlu kılar. Reddedildi.
- **3 servis (Catalog+Availability, Booking+Payment, geri kalan):** sınırlar bulanıklaşır; hold sahipliği yine tartışmalı. Reddedildi.
