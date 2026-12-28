namespace Pizza.Pricing;

/// <summary>The restaurant's menu. This file is the only place prices and promos are written down.</summary>
public static class DefaultMenu
{
    public const int TaxRateBasisPoints = 650; // 6.5%

    public static Menu Create() => new(
        sizes:
        [
            new Size("Small", 500),
            new Size("Medium", 700),
            new Size("Large", 1200),
        ],
        categories:
        [
            new ToppingCategory("Basic", 800),    // 8% of the base price
            new ToppingCategory("Premium", 1100), // 11% of the base price
        ],
        toppings:
        [
            new Topping("pepperoni", "Basic"),
            new Topping("sausage", "Basic"),
            new Topping("extra cheese", "Basic"),
            new Topping("onions", "Basic"),
            new Topping("black olives", "Basic"),
            new Topping("green peppers", "Basic"),
            new Topping("bacon", "Premium"),
            new Topping("chicken", "Premium"),
            new Topping("garlic", "Premium"),
            new Topping("artichoke hearts", "Premium"),
            new Topping("sun-dried tomatoes", "Premium"),
            new Topping("pineapple", "Premium"),
        ],
        promos:
        [
            new Promo("ILOVEPIZZA", new PercentOff(1000), new AlwaysEligible(), ConflictsWith: ["SAVE5"]),
            new Promo("SAVE5", new AmountOff(500), new SubtotalOver(2000), ConflictsWith: ["ILOVEPIZZA"]),
        ],
        taxRateBasisPoints: TaxRateBasisPoints);
}
