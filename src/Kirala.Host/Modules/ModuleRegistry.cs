using Catalog.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Search.Api;

namespace Kirala.Host.Modules;

/// <summary>Bir modülün host'a bağlanma sözleşmesi: DI kayıtları + build sonrası uçlar.</summary>
/// <param name="Name">Modül adı; <see cref="ModuleRegistry.Loaded"/> ve <c>Modules:Enabled</c> bu adı kullanır.</param>
/// <param name="RequiresAuthentication">
/// Modül JWT doğrulaması kaydediyorsa <c>true</c>: host auth ara katmanını yalnız bu durumda ekler.
/// </param>
public sealed record KiralaModuleDescriptor(
    string Name,
    bool RequiresAuthentication,
    Action<IServiceCollection, IConfiguration> Add,
    Action<WebApplication> Map);

/// <summary>
/// K1 modül kaydı. K0'da boştu; K1'de Catalog + Search. Sıra sabittir: kompozisyon (kayıt) sırası.
/// <para>
/// Etkin modüller <c>Modules:Enabled</c> listesinden seçilir; anahtar yok/boşsa **tümü** etkindir
/// (üretim varsayılanı). Liste yalnız test izolasyonu için kullanılır: her test host'u tek modül açar.
/// </para>
/// <para>
/// <see cref="Loaded"/> instance üyesidir (statik değil): aynı test sürecinde birden çok host kurulur
/// ve statik liste sızardı.
/// </para>
/// </summary>
public sealed class ModuleRegistry
{
    /// <summary>Testlerin modül seçtiği yapılandırma anahtarı (dizi): <c>Modules:Enabled:0</c>, ...</summary>
    public const string EnabledSectionName = "Modules:Enabled";

    private static readonly KiralaModuleDescriptor[] All =
    [
        new(
            CatalogModule.Name,
            RequiresAuthentication: true,
            Add: static (services, configuration) => services.AddCatalog(configuration),
            Map: static app => app.MapCatalog()),
        new(
            SearchModule.Name,
            RequiresAuthentication: false,
            Add: static (services, configuration) => services.AddSearch(configuration),
            Map: static app => app.MapSearch()),
    ];

    private readonly List<KiralaModuleDescriptor> _enabled = [];
    private readonly List<string> _loaded = [];

    private ModuleRegistry()
    {
    }

    /// <summary>Etkin modül adları, kayıt (kompozisyon) sırasıyla. <c>/health/ready</c> bunu döndürür.</summary>
    public IReadOnlyList<string> Loaded => _loaded;

    /// <summary>Auth ara katmanı gerekli mi (etkin modüllerden en az biri JWT kaydediyorsa).</summary>
    public bool UsesAuthentication => _enabled.Exists(module => module.RequiresAuthentication);

    internal static IServiceCollection AddModules(
        IServiceCollection services,
        IConfiguration configuration)
    {
        var registry = new ModuleRegistry();
        registry.Select(configuration);

        // Registry, modül Add'lerinden önce kaydedilir; Map ve /health/ready aynı örneği okur.
        services.AddSingleton(registry);

        foreach (var module in registry._enabled)
        {
            module.Add(services, configuration);
            registry._loaded.Add(module.Name);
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
