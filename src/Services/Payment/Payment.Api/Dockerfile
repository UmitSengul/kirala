# syntax=docker/dockerfile:1
# Bağlam: depo kökü (Directory.Build.props / Directory.Packages.props gerekli).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY src/Shared/Kirala.Auth/Kirala.Auth.csproj src/Shared/Kirala.Auth/
COPY src/Shared/Kirala.Messaging/Kirala.Messaging.csproj src/Shared/Kirala.Messaging/
COPY src/Services/Payment/Payment.Api/Payment.Api.csproj src/Services/Payment/Payment.Api/
RUN dotnet restore src/Services/Payment/Payment.Api/Payment.Api.csproj

COPY src/ src/
RUN dotnet publish src/Services/Payment/Payment.Api/Payment.Api.csproj \
    -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./

# P8-B (D-P8B-2): iç API yalnız HTTPS dinler; PFX yolu/parolası compose'dan env ile gelir.
# Sertifika verilmezse Kestrel başlamaz (fail-closed), cleartext'e düşmez.
ENV ASPNETCORE_URLS=https://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_NOLOGO=1

EXPOSE 8080

HEALTHCHECK --interval=10s --timeout=3s --start-period=15s --retries=6 \
    CMD bash -c 'exec 3<>/dev/tcp/127.0.0.1/8080'

ENTRYPOINT ["dotnet", "Payment.Api.dll"]
