# Paket P2-A1 — Availability çekirdeği (hold + yarış + TTL + takvim)

> Şablon: `docs/agent-brief.md`. Kararlar: `specs/plans/0001-plan.md` (D-P2-1…D-P2-8).
> Bu paket **gRPC içermez** (A2'ye ait) ve **yeni paket eklemez**.

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `specs/0001-hold-availability.md` AC-1…AC-9, gRPC dışı kısım.
- **Yazma izni:** `src/Services/Availability/`, `tests/Availability.Tests/`, `Kirala.slnx`.
- **Okuma:** `AGENTS.md`, `docs/agent-brief.md`, spec, plan 0001, `docs/conventions.md`, `docs/testing.md`, `tests/Catalog.Tests/Infrastructure/` (mevcut desen).

## 2. Ortam
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=$PWD/.nuget-packages
# Testler desktop Postgres'e bağlanır (sandbox'ta docker yok):
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
```
`tests/Catalog.Tests/Infrastructure/CatalogDatabase.cs` desenini **birebir** uyarla (geçici DB `availability_test_<12hex>`, migrate, `DROP DATABASE ... WITH (FORCE)`).
`FakeTimeProvider` için paket **yok**: test projesine ~15 satırlık yerel sınıf yaz (`TimeProvider` türevi, `SetUtcNow`).

## 3. Dosya düzeni
```
src/Services/Availability/Availability.Api/
  Availability.Api.csproj          Sdk=Microsoft.NET.Sdk.Web, net10.0
  Program.cs                       yalnız DbContext + GET /health; iş ucu YOK
  appsettings.Development.json     ConnectionStrings:Availability (localhost availability/availability_dev)
  Availability/HoldStatus.cs       Held, Confirmed, Released, Expired
  Availability/Period.cs           readonly record struct (Start, End) UTC; Validate() D-P2-4
  Availability/Hold.cs             entity
  Availability/HoldService.cs      CheckAvailability, CreateHold, ReleaseHold, ConfirmHold, ExpireOverdue
  Availability/Result.cs           Result<T>(T? Value, string? Error) — hata kodu string
  Availability/ItemCalendar.cs     GetDayStatuses(tz, from, to, holds) — saf fonksiyon
  Data/AvailabilityDbContext.cs
  Data/AvailabilityDbContextFactory.cs
  Data/Migrations/*_InitialCreate.cs   dotnet-ef ile üret, sonra kısıtı elle ekle
tests/Availability.Tests/
  Availability.Tests.csproj, Infrastructure/{FakeTimeProvider,AvailabilityDatabase,AvailabilityFixture}.cs
  HoldLifecycleTests.cs   AC-3, AC-5, AC-6, AC-7 + idempotency (D-P2-7)
  AvailabilityCoreTests.cs AC-1, AC-2
  HoldConcurrencyTests.cs  AC-4
  ValidationTests.cs       AC-8
  ItemCalendarTests.cs     AC-9
```

## 4. Tasarım (bağlayıcı)
- **Tablo** `holds`: `id uuid pk`, `item_id uuid`, `customer_id varchar(64)`, `period tstzrange` (alt dahil, üst hariç `[)`), `start_at/end_at timestamptz` (sorgu kolaylığı için ayrı kolonlar), `expires_at timestamptz`, `status text`, `idempotency_key varchar(128)`, `booking_id varchar(64) null`, `reservation_id uuid null`, `created_at timestamptz`.
- **Kısıt:** plan D-P2-6'daki SQL. Migration içinde `migrationBuilder.Sql`; `CREATE EXTENSION IF NOT EXISTS btree_gist`.
- **İndeks:** `unique (idempotency_key)`, `(item_id, status)`, `(expires_at) WHERE status='held'`.
- **Expire-on-read (D-P2-1):** `CheckAvailability` ve `CreateHold` girişinde tek `ExecuteUpdate` ile süresi geçmiş `held` satırları `expired` yap. Arka plan iş yok.
- **Yarış (AC-4):** kısıt ihlali (`PostgresException.SqlState == "23P01"`) → `ALREADY_EXISTS`; **yeniden deneme yok**. Unique ihlali (`23505`) → mevcut hold'u oku ve döndür (idempotent).
- **Idempotency:** anahtar dolu değilse `invalid_idempotency_key`; aynı anahtar + farklı period → `ALREADY_EXISTS`.
- **Result kodları:** `invalid_period`, `invalid_ttl`, `invalid_idempotency_key`, `item_not_found`, `hold_not_found`, `already_exists`.
- `DateTime.UtcNow` yok; her yerde `TimeProvider.GetUtcNow()`.

## 5. Test gereksinimleri
- `AC_<no>_<davranış>` adlandırması; xUnit `Assert` (FluentAssertions **yok**).
- AC-4: 50 görev, **farklı** idempotency key, her biri kendi DI scope'unda (ayrı `DbContext`), `SemaphoreSlim` bariyeriyle aynı anda bırakılır. Beklenen: 1 başarı, 49 `already_exists`, DB'de o aralık için 1 `held`.
- AC-5: `FakeTimeProvider` ile now = expires_at + 1 sn → `CheckAvailability` `available=true`.
- AC-9: Europe/Berlin, 2026-03-29 (23 saat) ve 2026-10-25 (25 saat); gün sınırlarının UTC karşılığı doğrulanır.
- Sınır matrisi D-P2-4 tablosundaki tüm değerler.

## 6. Kapılar
```bash
dotnet build src/Services/Availability/Availability.Api/Availability.Api.csproj
dotnet test tests/Availability.Tests/Availability.Tests.csproj -v q --nologo
```
İkisi de yeşil olmadan teslim yok. Çıktıyı rapora yapıştır.

## 7. Durma koşulları (Kural 0)
Spec/plan çelişkisi, yeni paket ihtiyacı, kapsam dışı dosya, anlaşılmaz davranış → **kod yazmayı durdur**, en fazla 3 soru sor, cevap gelene kadar bekle. Varsayımla ilerleme.

## 8. Rapor
```
Değişen dosyalar:
AC↔test:
build:
test:
Açık sorular/riskler:
```
