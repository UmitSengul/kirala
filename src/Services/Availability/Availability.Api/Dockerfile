# syntax=docker/dockerfile:1
# Bağlam: depo kökü (Directory.Build.props / Directory.Packages.props gerekli).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY src/Contracts/Kirala.Contracts.Availability/Kirala.Contracts.Availability.csproj src/Contracts/Kirala.Contracts.Availability/
COPY src/Shared/Kirala.Auth/Kirala.Auth.csproj src/Shared/Kirala.Auth/
COPY src/Services/Availability/Availability.Api/Availability.Api.csproj src/Services/Availability/Availability.Api/
RUN dotnet restore src/Services/Availability/Availability.Api/Availability.Api.csproj

COPY src/ src/
# Sözleşme projesi proto'yu docs/contracts altından derler: o dosya bağlamda olmalı.
COPY docs/contracts/ docs/contracts/
RUN dotnet publish src/Services/Availability/Availability.Api/Availability.Api.csproj \
    -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_NOLOGO=1

# 8081: gRPC (TLS + HTTP/2). Kestrel uç noktaları ve PFX mount'u compose'da tanımlı
# (Kestrel__Endpoints__*); sertifika imaja gömülmez.
EXPOSE 8080 8081

HEALTHCHECK --interval=10s --timeout=3s --start-period=15s --retries=6 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080'

ENTRYPOINT ["dotnet", "Availability.Api.dll"]
