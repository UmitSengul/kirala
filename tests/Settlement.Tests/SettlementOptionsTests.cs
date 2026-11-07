using Microsoft.Extensions.Configuration;
using Settlement.Api.Configuration;
using Settlement.Tests.Infrastructure;

namespace Settlement.Tests;

/// <summary>AC-2: pazar bazlı oran, varsayılan 0.15, sınırlar ve geçersiz oranda startup hatası.</summary>
public class SettlementOptionsTests
{
    [Fact]
    public void AC_2_varsayilan_oran_0_15()
    {
        var options = new SettlementOptions();

        options.Validate();

        Assert.Equal(0.15m, options.DefaultCommissionRate);
        Assert.Equal(0.15m, options.GetCommissionRate("US"));
        Assert.Equal(0.15m, options.GetCommissionRate("DE"));
        Assert.Equal(0.15m, options.GetCommissionRate("TR"));
        Assert.Equal(0.15m, options.GetCommissionRate("RU"));
        Assert.Equal(0.15m, options.GetCommissionRate("XX"));
        Assert.Equal(0.15m, options.GetCommissionRate(null));
    }

    [Fact]
    public void AC_2_pazar_oranlari_configten_okunur()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Settlement:DefaultCommissionRate"] = "0.15",
                ["Settlement:CommissionRates:US"] = "0.10",
                ["Settlement:CommissionRates:DE"] = "0.12",
                ["Settlement:CommissionRates:TR"] = "0.20",
                ["Settlement:CommissionRates:RU"] = "0.05",
            })
            .Build();

        var options = SettlementOptions.Read(configuration);

        Assert.Equal(0.10m, options.GetCommissionRate("US"));
        Assert.Equal(0.12m, options.GetCommissionRate("DE"));
        Assert.Equal(0.20m, options.GetCommissionRate("TR"));
        Assert.Equal(0.05m, options.GetCommissionRate("RU"));
        Assert.Equal(0.15m, options.GetCommissionRate("XX"));
        // Pazar kodu büyük/küçük harf duyarsız eşleşir.
        Assert.Equal(0.12m, options.GetCommissionRate("de"));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("0.99")]
    public void AC_2_sinir_oranlari_gecerli(string rate)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Settlement:CommissionRates:DE"] = rate,
            })
            .Build();

        var options = SettlementOptions.Read(configuration);

        Assert.Equal(decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture),
            options.GetCommissionRate("DE"));
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("1")]
    [InlineData("1.5")]
    public void AC_2_gecersiz_pazar_orani_startup_hatasi(string rate)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Settlement:CommissionRates:DE"] = rate,
            })
            .Build();

        var exception = Assert.Throws<InvalidOperationException>(
            () => SettlementOptions.Read(configuration));

        Assert.Contains("CommissionRates:DE", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("1")]
    public void AC_2_gecersiz_varsayilan_oran_startup_hatasi(string rate)
    {
        var options = new SettlementOptions
        {
            DefaultCommissionRate = decimal.Parse(rate, System.Globalization.CultureInfo.InvariantCulture),
        };

        var exception = Assert.Throws<InvalidOperationException>(options.Validate);

        Assert.Contains("DefaultCommissionRate", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AC_2_gecersiz_oran_hostu_durdurur()
    {
        var factory = new SettlementApiFactory(
            "Host=localhost;Port=5432;Database=settlement;Username=settlement;Password=settlement_dev",
            settings: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Settlement:CommissionRates:DE"] = "1.5",
            });

        try
        {
            var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
            Assert.Contains("CommissionRates:DE", exception.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            await factory.DisposeAsync();
        }
    }
}
