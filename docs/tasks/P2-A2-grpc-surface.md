# Paket P2-A2 — gRPC yüzeyi (sözleşme → sunucu)

> **Durum: ONAY BEKLİYOR.** Yeni NuGet paketi gerektirir (Kural 7). A1 bitmeden başlamaz.

## 1. Rol ve kapsam
- **Rol:** Developer.
- **Görev:** `docs/contracts/availability.proto` sözleşmesini A1 çekirdeğine bağla; AC-10.
- **Yazma izni:** `src/Contracts/`, `src/Services/Availability/Availability.Api/` (gRPC dosyaları), `tests/Availability.Tests/`, `Directory.Packages.props`, `Kirala.slnx`.
- **Yazma YASAK:** `docs/`, `specs/`, `docs/contracts/availability.proto` (sözleşme insan sahipli; değişiklik gerekiyorsa dur ve sor).

## 2. Onay istenen paketler
| Paket | Sürüm | Nerede |
|---|---|---|
| `Grpc.AspNetCore` | 2.85.0 | Availability.Api |
| `Grpc.Tools` (PrivateAssets=all) | 2.85.0 | Contracts + Availability.Api (proto derleme) |
| `Google.Protobuf` | 3.36.2 | Contracts |
| `Grpc.Net.Client` | 2.85.0 | Availability.Tests |

## 3. Tasarım
- `src/Contracts/Kirala.Contracts.Availability/` — **protoyu kopyalamaz**, `docs/contracts/availability.proto` dosyasını `Link` ile derler (`GrpcServices="Both"`).
- `AvailabilityGrpcService : AvailabilityService.AvailabilityServiceBase` — iş kuralı içermez, `HoldService`'e delege eder; `Result<T>.Error` → `RpcException`:
  | Hata kodu | gRPC |
  |---|---|
  | `already_exists` | `AlreadyExists` |
  | `invalid_period`, `invalid_ttl`, `invalid_idempotency_key` | `InvalidArgument` |
  | `item_not_found`, `hold_not_found` | `NotFound` |
- **AC-10 deadline:** interceptor; `context.Deadline == DateTime.MaxValue` → `InvalidArgument("deadline required")`. Tüm çağrılar deadline zorunlu.
- `app.MapGrpcService<AvailabilityGrpcService>()`; `Program.cs`'te `AddGrpc`.
- Zaman dönüşümü: `DateTimeOffset` ↔ `Timestamp` tek yardımcıda.

## 4. Kapılar
```bash
export DOTNET_CLI_HOME=$PWD/.dotnet-home NUGET_PACKAGES=$PWD/.nuget-packages
export KIRALA_TEST_DB='Host=10.200.0.2;Port=5432;Database=postgres;Username=kirala;Password=change_me'
dotnet build src/Services/Availability/Availability.Api/Availability.Api.csproj
dotnet test tests/Availability.Tests/Availability.Tests.csproj -v q --nologo
```
- Deadline testi: deadline'sız çağrı → `InvalidArgument`.
- Eşleme testleri: `already_exists`, `invalid_argument`, `not_found`.
- En az bir test **gerçek gRPC kanalı** üzerinden (`GrpcChannel` + `WebApplicationFactory.Server.CreateHandler()`).

## 5. Durma koşulları
Proto değişikliği ihtiyacı, yeni paket, A1'in `Result` kodlarıyla uyuşmazlık → dur, en fazla 3 soru.
