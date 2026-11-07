using Kirala.Messaging.Consumer;

namespace Kirala.Messaging.Tests;

/// <summary>
/// D-P26-7: çoklu routing key desteği. <c>RoutingKey</c> tek değer olarak geriye uyumludur;
/// <c>RoutingKeys</c> doluysa ondan türetilir (Search/Booking kullanımı değişmez).
/// </summary>
public class RabbitMqConsumerOptionsTests
{
    [Fact]
    public void RoutingKeys_bos_RoutingKey_tek_anahtar_olarak_kullanilir()
    {
        var options = new RabbitMqConsumerOptions { RoutingKey = "item.*" };

        Assert.Equal(["item.*"], options.EffectiveRoutingKeys);
    }

    [Fact]
    public void RoutingKeys_doluysa_coklu_anahtar_kullanilir()
    {
        var options = new RabbitMqConsumerOptions
        {
            RoutingKey = "ignored",
            RoutingKeys = ["booking.confirmed", "payment.refunded"],
        };

        Assert.Equal(
            ["booking.confirmed", "payment.refunded"],
            options.EffectiveRoutingKeys);
    }

    [Fact]
    public void RoutingKeys_bosluk_ve_tekrarlari_temizler()
    {
        var options = new RabbitMqConsumerOptions
        {
            RoutingKeys = [" booking.confirmed ", "", "payment.refunded", "booking.confirmed"],
        };

        Assert.Equal(
            ["booking.confirmed", "payment.refunded"],
            options.EffectiveRoutingKeys);
    }

    [Fact]
    public void RoutingKey_ve_RoutingKeys_bos_ise_bos_liste()
    {
        var options = new RabbitMqConsumerOptions();

        Assert.Empty(options.EffectiveRoutingKeys);
    }
}
