extern alias availabilityapi;

using Booking.Api.Auth.Client;
using Booking.Api.Booking.Clients;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Booking.Tests.Infrastructure;

/// <summary>
/// AC-15 için **gerçek** Availability servisi: in-process
/// <see cref="WebApplicationFactory{TEntryPoint}"/> + kendi geçici veritabanı
/// (<c>availability_test_*</c>). gRPC çağrıları <see cref="Server"/> üzerinden gerçek kanalla yapılır.
/// <para>
/// P6-C2: servis kimliği açıktır; host test imza anahtarıyla kurulur ve <see cref="CreateChannel()"/>
/// her çağrıda geçerli <c>aud=availability-api</c> + <c>role=service</c> token'ı taşır (AC-15/AC-33).
/// </para>
/// </summary>
public sealed class AvailabilityTestHost : IAsyncDisposable
{
    /// <summary>Availability'nin kabul ettiği audience (AC-30).</summary>
    public const string Audience = "availability-api";

    private readonly TempDatabase _database;
    private readonly WebApplicationFactory<availabilityapi::Program> _factory;

    private AvailabilityTestHost(TempDatabase database)
    {
        _database = database;
        _factory = new WebApplicationFactory<availabilityapi::Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:Availability"] = database.ConnectionString,
                    // P6-C2: testler gerçek RS256 doğrulama yolundan geçer; anahtar yalnız testte.
                    ["Auth:Issuer"] = TestTokens.Issuer,
                    ["Auth:Audience"] = Audience,
                    ["Auth:TestSigningKeyPem"] = TestTokens.PublicKeyPem,
                }));
        });
    }

    /// <summary>Gerçek gRPC sunucusunun TestServer'ı; <c>CreateHandler()</c> kanal için kullanılır.</summary>
    public TestServer Server => _factory.Server;

    public string ConnectionString => _database.ConnectionString;

    /// <summary>AC-15 için Booking'in gerçek istemcisinin kabul ettiği servis token'ı.</summary>
    public static string CreateServiceToken()
        => TestTokens.CreateWithAudience(Audience, "booking-availability", "service");

    /// <summary>
    /// P8-A: test kanalı in-process TestServer'a bağlanır (TLS yok); üretim TLS yolu
    /// <c>AvailabilityGrpcChannel.Create</c>'tir ve testler onu kullanmaz.
    /// </summary>
    public GrpcChannel CreateChannel()
        => CreateChannel(new BookingApiFactoryPaymentExtensions.FixedServiceTokenProvider(CreateServiceToken()));

    /// <summary>AC-33: test, token sağlayıcısını ve handler'ı gözlemlemek için kendi bileşenlerini verir.</summary>
    public GrpcChannel CreateChannel(IServiceTokenProvider tokenProvider, HttpMessageHandler? httpHandler = null)
        => AvailabilityGrpcChannel.CreateInsecureForTests(
            Server.BaseAddress.ToString(),
            tokenProvider,
            httpHandler ?? Server.CreateHandler());

    public static async Task<AvailabilityTestHost> StartAsync(CancellationToken cancellationToken = default)
    {
        var database = await TempDatabase.CreateAsync("availability", cancellationToken);
        await MigrateAsync(database.ConnectionString, cancellationToken);

        return new AvailabilityTestHost(database);
    }

    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await _database.DisposeAsync();
    }

    private static async Task MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var options = new DbContextOptionsBuilder<availabilityapi::Availability.Api.Data.AvailabilityDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        await using var db = new availabilityapi::Availability.Api.Data.AvailabilityDbContext(options);
        await db.Database.MigrateAsync(cancellationToken);
    }
}
