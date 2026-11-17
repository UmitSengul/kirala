# syntax=docker/dockerfile:1
# K5: tek imaj — 6 modül tek süreç (edge arkasında, yalnız 8080).
# Bağlam: depo kökü (Directory.*.props ve docs/contracts gerekli).
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY Directory.Build.props Directory.Packages.props ./
COPY src/ src/
# Sözleşme projesi proto'yu docs/contracts altından derler: bağlamda olmalı.
COPY docs/contracts/ docs/contracts/

RUN dotnet publish src/Kirala.Host/Kirala.Host.csproj \
    -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app ./
# Kaynak çalışma kopyasındaki 600 izinleri publish çıktısına taşınabilir; root olmayan
# app kullanıcısı appsettings/assembly'leri okuyabilsin.
RUN chmod -R a+rX /app

ENV DOTNET_NOLOGO=1 \
    ASPNETCORE_ENVIRONMENT=Production

# Kestrel Program.cs'te 8080 (HTTP/1.1 + h2c); dışarıya yalnız edge bağlanır.
EXPOSE 8080

# .NET 10 imajlarında tanımlı; root yerine app kullanıcısı.
USER $APP_UID

ENTRYPOINT ["dotnet", "Kirala.Host.dll"]
