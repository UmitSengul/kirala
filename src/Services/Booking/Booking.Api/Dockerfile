# syntax=docker/dockerfile:1
# Bağlam: depo kökü (Directory.Build.props / Directory.Packages.props gerekli).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY src/Contracts/Kirala.Contracts.Availability/Kirala.Contracts.Availability.csproj src/Contracts/Kirala.Contracts.Availability/
COPY src/Shared/Kirala.Auth/Kirala.Auth.csproj src/Shared/Kirala.Auth/
COPY src/Shared/Kirala.Messaging/Kirala.Messaging.csproj src/Shared/Kirala.Messaging/
COPY src/Services/Booking/Booking.Api/Booking.Api.csproj src/Services/Booking/Booking.Api/
RUN dotnet restore src/Services/Booking/Booking.Api/Booking.Api.csproj

COPY src/ src/
# Sözleşme projesi proto'yu docs/contracts altından derler: o dosya bağlamda olmalı.
COPY docs/contracts/ docs/contracts/
RUN dotnet publish src/Services/Booking/Booking.Api/Booking.Api.csproj \
    -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_NOLOGO=1

EXPOSE 8080

HEALTHCHECK --interval=10s --timeout=3s --start-period=15s --retries=6 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080'

ENTRYPOINT ["dotnet", "Booking.Api.dll"]
