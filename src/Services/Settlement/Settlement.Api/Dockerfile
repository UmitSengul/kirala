# syntax=docker/dockerfile:1
# Bağlam: depo kökü (Directory.Build.props / Directory.Packages.props gerekli).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
# P20-B (INC-59): Settlement hem Kirala.Messaging hem Kirala.Auth'u referans eder; restore
# katmanına iki csproj da girmeli (yoksa publish NETSDK1004 ile düşer).
COPY src/Shared/Kirala.Messaging/Kirala.Messaging.csproj src/Shared/Kirala.Messaging/
COPY src/Shared/Kirala.Auth/Kirala.Auth.csproj src/Shared/Kirala.Auth/
COPY src/Services/Settlement/Settlement.Api/Settlement.Api.csproj src/Services/Settlement/Settlement.Api/
RUN dotnet restore src/Services/Settlement/Settlement.Api/Settlement.Api.csproj

COPY src/ src/
RUN dotnet publish src/Services/Settlement/Settlement.Api/Settlement.Api.csproj \
    -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_NOLOGO=1

EXPOSE 8080

# İmajda curl yok: TCP bağlantısı yeterli sağlık kanıtıdır.
HEALTHCHECK --interval=10s --timeout=3s --start-period=15s --retries=6 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080'

ENTRYPOINT ["dotnet", "Settlement.Api.dll"]
