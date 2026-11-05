# Paket P3-C — Catalog `vendor_id` (bağımsız, paralel)

> Şablon: `docs/agent-brief.md`. Gerekçe: plan D-P3-8 — `booking-confirmed.v1` olayı `vendorId` zorunlu kılıyor, Catalog'da satıcı yok.
> Bu paket **Booking'e dokunmaz**; A1 ile paralel çalışabilir.

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0002-catalog-items.md` rev 4 — AC-13, AC-14.
- **Yazma izni:** `src/Services/Catalog/`, `tests/Catalog.Tests/`.
- **Okuma:** spec 0002 (rev 4), `specs/plans/0005-plan.md` (D-P3-8), `docs/contracts/openapi/catalog.yaml` (rev 0.2.0), `src/Services/Catalog/Catalog.Api/Data/CatalogSeed.cs`, `tests/Catalog.Tests/`.

## 2. Ortam
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=$PWD/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
```

## 3. Yapılacak
1. `Item` entity + `ItemDto` + yanıtlar: `VendorId` (`Guid`). Liste ve detay aynı değeri döndürür.
2. `CatalogSeed`: pazar başına **tek** demo satıcı (sabit GUID, tüm 9 üründe aynı):

| Pazar | `vendorId` |
|---|---|
| DE | `aaaaaaaa-0000-0000-0000-000000000001` |
| US | `aaaaaaaa-0000-0000-0000-000000000002` |
| TR | `aaaaaaaa-0000-0000-0000-000000000003` |
| RU | `aaaaaaaa-0000-0000-0000-000000000004` |

3. Migration `AddVendorId`: kolonu **nullable** ekle → pazar bazlı `UPDATE items SET vendor_id = '<guid>' WHERE market = 'XX'` → `NOT NULL` yap. Mevcut 36 satır backfill edilir (yalnız insert değil). `dotnet ef migrations add` sonrası SQL'i elle ekle; `Down` kolonu düşürür.
4. Testler (`VendorTests.cs`): AC-13 — liste (`pageSize=9`) ve detayda `vendorId` dolu, aynı, `Guid.Empty` değil; AC-14 — DE/US farklı satıcı, her pazarın tüm ürünleri kendi satıcısında. Mevcut testleri zayıflatma; kırılan varsa gerekçesiyle güncelle.
5. Mevcut 36 ürün sayısı ve `totalCount=9` beklentileri **değişmez**.

## 4. Kapılar
```bash
dotnet build src/Services/Catalog/Catalog.Api/Catalog.Api.csproj
dotnet test tests/Catalog.Tests/Catalog.Tests.csproj -v q --nologo
```
Migration gerçek Postgres'te uygulanmış olmalı (testler migrate eder; ayrıca `\d items` çıktısını rapora yapıştır).

## 5. Durma koşulları (Kural 0)
Satıcı kimliği/çoklu satıcı ihtiyacı belirsizliği, `ItemDto` tüketicilerinde kırılma (web), yeni paket ihtiyacı → **dur ve sor** (en fazla 3 soru).

## 6. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Migration:
Açık sorular/riskler:
```
