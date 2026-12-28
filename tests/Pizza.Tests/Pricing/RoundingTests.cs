using Pizza.Pricing;
using static Pizza.Tests.Pricing.TestOrders;

namespace Pizza.Tests.Pricing;

/// <summary>Half-up rounding at exact half-cent boundaries, in the helper and through the calculator.</summary>
public class RoundingTests
{
    [Theory]
    [InlineData(100, 650, 7)]     // 6.5 cents tax -> 7
    [InlineData(1295, 1000, 130)] // 129.5 cents discount -> 130
    [InlineData(1598, 2500, 400)] // 399.5 cents tip -> 400
    [InlineData(1294, 1000, 129)] // 129.4 -> 129
    [InlineData(1296, 1000, 130)] // 129.6 -> 130
    [InlineData(-100, 650, -7)]   // away from zero, never used by pricing but defined
    [InlineData(0, 650, 0)]
    public void ApplyRate_RoundsHalfAwayFromZero(long cents, long basisPoints, long expected) =>
        Assert.Equal(expected, Money.ApplyRate(cents, basisPoints));

    [Fact]
    public void Discount_AtExactHalfCent_RoundsUp()
    {
        // 1 Small pepperoni+bacon ($5.95) + 1 Medium plain ($7.00) = $12.95. 10% = 129.5 cents.
        var price = Order(Line(1, "Small", "pepperoni", "bacon"), Line(1, "Medium"))
            .WithPromo("ILOVEPIZZA").Price();

        Assert.Equal(1295, price.SubtotalCents);
        Assert.Equal(130, price.DiscountCents);
    }

    [Fact]
    public void Tax_AtExactHalfCent_RoundsUp()
    {
        // 3 Small plain = $15.00. 6.5% = 97.5 cents.
        var price = Order(Line(3, "Small")).Price();

        Assert.Equal(1500, price.SubtotalCents);
        Assert.Equal(98, price.TaxCents);
        Assert.Equal(1598, price.TotalCents);
    }

    [Fact]
    public void PercentTip_AtExactHalfCent_RoundsUp()
    {
        // Bill $15.98 (from above). 25% = 399.5 cents.
        var price = Order(Line(3, "Small")).WithTip(Tip.Percent(2500)).Price();

        Assert.Equal(400, price.TipCents);
        Assert.Equal(1998, price.TotalCents);
    }

    [Theory]
    [InlineData("Small", "pepperoni", 40)]
    [InlineData("Medium", "pepperoni", 56)]
    [InlineData("Large", "pepperoni", 96)]
    [InlineData("Small", "bacon", 55)]
    [InlineData("Medium", "bacon", 77)]
    [InlineData("Large", "bacon", 132)]
    public void ToppingPrices_AreDerivedFromSize(string size, string topping, long expectedCents) =>
        Assert.Equal(expectedCents, TheMenu.ToppingPriceCents(TheMenu.FindSize(size)!, TheMenu.FindTopping(topping)!));
}
