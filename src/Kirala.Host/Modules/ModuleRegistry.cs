namespace Kirala.Host.Modules;

/// <summary>
/// Modul kayit noktasi. K0'da bos; her dilimde bir modul eklenir
/// (Catalog, Availability, Booking, Payment, Search, Settlement).
/// Kural: moduller birbirine derleme zamaninda bagli olmaz (bkz. NetArchTest).
/// </summary>
public static class ModuleRegistry
{
    public static string[] Loaded => [];

    public static IServiceCollection AddKiralaModules(
        this IServiceCollection services,
        IConfiguration configuration) => services;

    public static WebApplication MapKiralaModules(this WebApplication app) => app;
}
