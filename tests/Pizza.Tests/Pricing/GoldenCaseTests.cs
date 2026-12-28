using Pizza.Pricing;
using static Pizza.Tests.Pricing.TestOrders;

namespace Pizza.Tests.Pricing;

/// <summary>The worked examples from the brief, checked to the cent on every component.</summary>
public class GoldenCaseTests
{
    [Fact]
    public void OneLargePepperoni()
    {
        var price = Order(Line(1, "Large", "pepperoni")).Price();

        Assert.Equal(1296, price.SubtotalCents);
        Assert.Equal(0, price.DiscountCents);
        Assert.Equal(84, price.TaxCents);
        Assert.Equal(0, price.TipCents);
        Assert.Equal(1380, price.TotalCents);
    }

    [Fact]
    public void OneLargePepperoni_WithIlovepizza()
    {
        var price = Order(Line(1, "Large", "pepperoni")).WithPromo("ILOVEPIZZA").Price();

        Assert.Equal(1296, price.SubtotalCents);
        Assert.Equal(130, price.DiscountCents);
        Assert.Equal(76, price.TaxCents);
        Assert.Equal(1242, price.TotalCents);
    }

    [Fact]
    public void OneLargePepperoni_WithIlovepizza_And15PercentTip()
    {
        var price = Order(Line(1, "Large", "pepperoni"))
            .WithPromo("ILOVEPIZZA")
            .WithTip(Tip.Percent(1500))
            .Price();

        Assert.Equal(186, price.TipCents);
        Assert.Equal(1428, price.TotalCents);
    }

    [Fact]
    public void TwoLargePepperoniBacon_WithIlovepizza_And15PercentTip()
    {
        var price = Order(Line(2, "Large", "pepperoni", "bacon"))
            .WithPromo("ILOVEPIZZA")
            .WithTip(Tip.Percent(1500))
            .Price();

        Assert.Equal(2856, price.SubtotalCents);
        Assert.Equal(286, price.DiscountCents);
        Assert.Equal(167, price.TaxCents);
        Assert.Equal(411, price.TipCents);
        Assert.Equal(3148, price.TotalCents);
    }

    [Fact]
    public void TwoLargePepperoniBacon_WithSave5_NoTip()
    {
        var price = Order(Line(2, "Large", "pepperoni", "bacon")).WithPromo("SAVE5").Price();

        Assert.Equal(2856, price.SubtotalCents);
        Assert.Equal(500, price.DiscountCents);
        Assert.Equal(153, price.TaxCents);
        Assert.Equal(0, price.TipCents);
        Assert.Equal(2509, price.TotalCents);
    }
}
