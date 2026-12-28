using Pizza.Pricing;
using static Pizza.Tests.Pricing.TestOrders;

namespace Pizza.Tests.Pricing;

/// <summary>
/// Invariant 7: a new size, topping category, topping or promo (with a new kind of
/// condition) is data only. Nothing in the calculator changes.
/// </summary>
public class ExtensibilityTests
{
    // A promo condition the library has never seen, defined here in the test project.
    private sealed record AtLeastPizzas(int Count) : IEligibilityRule
    {
        public bool IsEligible(PromoContext context) => context.Order.Lines.Sum(l => l.Quantity) >= Count;
        public string Requirement => $"at least {Count} pizzas";
    }

    private static readonly Menu Extended = new(
        sizes: [.. Menu.Default.Sizes, new Size("Party", 2000)],
        categories: [new ToppingCategory("Basic", 800), new ToppingCategory("Premium", 1100), new ToppingCategory("Gourmet", 1500)],
        toppings: [.. Menu.Default.Toppings, new Topping("truffle", "Gourmet")],
        promos: [.. Menu.Default.Promos, new Promo("PARTY3", new AmountOff(300), new AtLeastPizzas(3), ConflictsWith: [])],
        taxRateBasisPoints: DefaultMenu.TaxRateBasisPoints);

    [Fact]
    public void NewSizeCategoryToppingAndPromo_PriceWithoutCalculatorChanges()
    {
        var draft = Order(Line(3, "Party", "truffle")).WithPromo("PARTY3");

        var price = PriceCalculator.Calculate(Extended, draft);

        Assert.Equal(300, Extended.ToppingPriceCents(Extended.FindSize("Party")!, Extended.FindTopping("truffle")!));
        Assert.Equal(6900, price.SubtotalCents);   // 3 x (2000 + 300)
        Assert.Equal(300, price.DiscountCents);
        Assert.Equal(429, price.TaxCents);         // 6600 x 6.5%
        Assert.Equal(7029, price.TotalCents);
    }

    [Fact]
    public void NewPromoCondition_ExplainsWhenNotMet()
    {
        var price = PriceCalculator.Calculate(Extended, Order(Line(2, "Party")).WithPromo("PARTY3"));

        Assert.Equal(0, price.DiscountCents);
        Assert.Equal(["PARTY3 needs at least 3 pizzas."], price.Messages);
    }

    [Fact]
    public void ExistingOrders_PriceTheSameOnTheExtendedMenu()
    {
        var draft = Order(Line(2, "Large", "pepperoni", "bacon")).WithPromo("ILOVEPIZZA").WithTip(Tip.Percent(1500));
        Assert.Equal(draft.Price(), PriceCalculator.Calculate(Extended, draft), new BreakdownComparer());
    }

    private sealed class BreakdownComparer : IEqualityComparer<PriceBreakdown>
    {
        public bool Equals(PriceBreakdown? a, PriceBreakdown? b) =>
            a!.TotalCents == b!.TotalCents && a.SubtotalCents == b.SubtotalCents && a.DiscountCents == b.DiscountCents &&
            a.TaxCents == b.TaxCents && a.TipCents == b.TipCents;
        public int GetHashCode(PriceBreakdown obj) => obj.TotalCents.GetHashCode();
    }
}
