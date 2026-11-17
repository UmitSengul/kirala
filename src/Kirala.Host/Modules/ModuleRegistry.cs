using Availability.Api;
using Booking.Api;
using Catalog.Api;
using Payment.Api;
using Settlement.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Search.Api;

namespace Kirala.Host.Modules;

/// <summary>Bir modülün host'a bağlanma sözleşmesi: DI kayıtları + build sonrası uçlar.</summary>
/// <param name="Name">Modül adı; <see cref="ModuleRegistry.Loaded"/> ve <c>Modules:Enabled</c> bu adı kullanır.</param>
/// <param name="RequiresAuthentication">
/// Modül JWT gerektiren bir yüzey sunuyorsa <c>true</c>: host auth ara katmanını yalnız bu durumda ekler.
/// </param>
/// <param name="Audiences">
/// Modülün kabul ettiği token audience'ları (sözleşme sabitleri). Host, JWT doğrulamasında
/// <c>ValidAudiences</c> kümesini **tek yerden** bu listeden kurar (K2: auth konsolidasyonu).
/// </param>
public sealed record KiralaModuleDescriptor(
    string Name,
    bool RequiresAuthentication,
    IReadOnlyList<string> Audiences,
    Action<IServiceCollection, IConfiguration> Add,
    Action<WebApplication> Map);

/// <summary>
/// K2 modül kaydı: Catalog + Search + Availability. Sıra sabittir: kompozisyon (kayıt) sırası.
/// <para>
/// Etkin modüller <c>Modules:Enabled</c> listesinden seçilir; anahtar yok/boşsa **tümü** etkindir
/// (üretim varsayılanı). Liste yalnız test izolasyonu için kullanılır: her test host'u tek modül açar.
/// </para>
/// <para>
/// <see cref="Loaded"/> ve <see cref="Audiences"/> instance üyeleridir (statik değil): aynı test
/// sürecinde birden çok host kurulur ve statik liste sızardı.
/// </para>
/// </summary>
public sealed class ModuleRegistry
{
    /// <summary>Testlerin modül seçtiği yapılandırma anahtarı (dizi): <c>Modules:Enabled:0</c>, ...</summary>
    public const string EnabledSectionName = "Modules:Enabled";

    /// <summary>
    /// Host'un token katmanında kabul ettiği servis audience'ları (K2 sözleşmesi: üçü birlikte).
    /// Etkin modül kümesinden bağımsızdır: Catalog test host'u da <c>availability-api</c> token'ını
    /// "geçerli imzalı ama yanlış yüzey" olarak görebilsin ki audience izolasyonu 401 değil 403 ile
    /// politika katmanında kanıtlansın (K2 auth konsolidasyonu). K4'te Payment modülü kendi audience
    /// sabitini verince <c>payment-api</c> buradan çıkar.
    /// </summary>
    private static readonly string[] KnownHostAudiences = ["kirala-api", "availability-api", "payment-api"];

    private static readonly KiralaModuleDescriptor[] All =
    [
        new(
            CatalogModule.Name,
            RequiresAuthentication: true,
            Audiences: [CatalogModule.Audience],
            Add: static (services, configuration) => services.AddCatalog(configuration),
            Map: static app => app.MapCatalog()),
        new(
            SearchModule.Name,
            RequiresAuthentication: false,
            Audiences: [],
            Add: static (services, configuration) => services.AddSearch(configuration),
            Map: static app => app.MapSearch()),
        new(
            AvailabilityModule.Name,
            RequiresAuthentication: true,
            Audiences: [AvailabilityModule.Audience],
            Add: static (services, configuration) => services.AddAvailability(configuration),
            Map: static app => app.MapAvailability()),
        new(
            BookingModule.Name,
            RequiresAuthentication: true,
            Audiences: [BookingModule.Audience],
            Add: static (services, configuration) => services.AddBooking(configuration),
            Map: static app => app.MapBooking()),
        new(
            PaymentModule.Name,
            RequiresAuthentication: true,
            Audiences: [PaymentModule.Audience],
            Add: static (services, configuration) => services.AddPayment(configuration),
            Map: static app => app.MapPayment()),
        new(
            SettlementModule.Name,
            RequiresAuthentication: true,
            Audiences: [SettlementModule.Audience],
            Add: static (services, configuration) => services.AddSettlement(configuration),
            Map: static app => app.MapSettlement()),
    ];

    private readonly List<KiralaModuleDescriptor> _enabled = [];
    private readonly List<string> _loaded = [];
    private readonly List<string> _audiences = [];

    private ModuleRegistry()
    {
    }

    /// <summary>Etkin modül adları, kayıt (kompozisyon) sırasıyla. <c>/health/ready</c> bunu döndürür.</summary>
    public IReadOnlyList<string> Loaded => _loaded;

    /// <summary>
    /// Host'un kabul ettiği token audience'ları: bilinen servis audience'ları + etkin modül sabitleri.
    /// JWT doğrulaması bu listeyi kullanır; <c>Auth:Audience</c> (web BFF) host'ta eklenir.
    /// </summary>
    public IReadOnlyList<string> Audiences => _audiences;

    /// <summary>Auth ara katmanı gerekli mi (etkin modüllerden en az biri JWT'li yüzey sunuyorsa).</summary>
    public bool UsesAuthentication => _enabled.Exists(module => module.RequiresAuthentication);

    internal static IServiceCollection AddModules(
        IServiceCollection services,
        IConfiguration configuration)
    {
        var registry = new ModuleRegistry();
        registry.Select(configuration);

        // Registry, modül Add'lerinden önce kaydedilir; auth options, Map ve /health/ready aynı örneği okur.
        services.AddSingleton(registry);

        registry._audiences.AddRange(KnownHostAudiences);

        foreach (var module in registry._enabled)
        {
            module.Add(services, configuration);
            registry._loaded.Add(module.Name);

            foreach (var audience in module.Audiences)
            {
                if (!registry._audiences.Contains(audience, StringComparer.Ordinal))
                {
                    registry._audiences.Add(audience);
                }
            }
        }

        return services;
    }

    internal static WebApplication MapModules(WebApplication app)
    {
        var registry = app.Services.GetRequiredService<ModuleRegistry>();

        foreach (var module in registry._enabled)
        {
            module.Map(app);
        }

        return app;
    }

    /// <summary>
    /// <c>Modules:Enabled</c> listesini okur. Boş/yok ⇒ tümü; bilinmeyen ad ⇒ fail-fast (yazım hatası
    /// sessizce "modül yok"a dönüşmesin). Seçim daima <see cref="All"/> sırasındadır (deterministik).
    /// </summary>
    private void Select(IConfiguration configuration)
    {
        var requested = configuration.GetSection(EnabledSectionName).Get<string[]>();

        if (requested is null || requested.Length == 0)
        {
            _enabled.AddRange(All);
            return;
        }

        var names = requested
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!.Trim())
            .ToArray();

        foreach (var name in names)
        {
            if (!All.Any(module => string.Equals(module.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"Bilinmeyen modül: '{name}'. Geçerli modüller: {string.Join(", ", All.Select(module => module.Name))}.");
            }
        }

        foreach (var module in All)
        {
            if (names.Contains(module.Name, StringComparer.OrdinalIgnoreCase))
            {
                _enabled.Add(module);
            }
        }

        EnsureDependencies();
    }

    /// <summary>
    /// K3: Booking, Availability'yi süreç içi <c>IAvailabilityService</c> ile çağırır; modül kapalıyken
    /// Booking açmak her isteği sessizce <c>availability.unavailable</c>'a düşürürdü. Erken ve sesli hata.
    /// </summary>
    private void EnsureDependencies()
    {
        var booking = _enabled.Exists(module => module.Name == BookingModule.Name);
        var availability = _enabled.Exists(module => module.Name == AvailabilityModule.Name);

        if (booking && !availability)
        {
            throw new InvalidOperationException(
                "Booking modülü Availability modülü olmadan açılamaz: Booking → Availability süreç içi " +
                "IAvailabilityService ile çalışır (K3). Modules:Enabled listesine Availability ekleyin.");
        }
    }
}

/// <summary>Host kompozisyon uzantıları: <c>AddKiralaModules</c> / <c>MapKiralaModules</c>.</summary>
public static class ModuleRegistryExtensions
{
    public static IServiceCollection AddKiralaModules(
        this IServiceCollection services,
        IConfiguration configuration) => ModuleRegistry.AddModules(services, configuration);

    public static WebApplication MapKiralaModules(this WebApplication app) =>
        ModuleRegistry.MapModules(app);
}
