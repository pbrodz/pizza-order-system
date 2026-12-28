using Pizza.Pricing;
using static Pizza.Tests.Pricing.TestOrders;

namespace Pizza.Tests.Pricing;

/// <summary>
/// Invariant 2, property-style: for many random valid orders, the total is never negative
/// and the parts add up. Whole cents holds by construction (every amount is a long of cents).
/// Seeded so a failure is reproducible.
/// </summary>
public class PricingInvariantTests
{
    private static readonly string[] Sizes = TheMenu.Sizes.Select(s => s.Name).ToArray();
    private static readonly string[] Toppings = TheMenu.Toppings.Select(t => t.Name).ToArray();
    private static readonly string[] PromoChoices = ["", "ILOVEPIZZA", "SAVE5"];

    public static OrderDraft RandomOrder(Random random)
    {
        int lineCount = random.Next(1, 5);
        var lines = Enumerable.Range(0, lineCount).Select(_ => Line(
            random.Next(1, 6),
            Sizes[random.Next(Sizes.Length)],
            Toppings.OrderBy(_ => random.Next()).Take(random.Next(0, 5)).ToArray())).ToArray();

        string promo = PromoChoices[random.Next(PromoChoices.Length)];
        var tip = random.Next(2) == 0
            ? Tip.Dollars(random.Next(0, 10_001))
            : Tip.Percent(random.Next(0, 10_001));

        return new OrderDraft(lines, promo == "" ? [] : [promo], tip);
    }

    [Fact]
    public void RandomOrders_TotalIsNeverNegative_AndPartsAddUp()
    {
        var random = new Random(20261228);
        for (int i = 0; i < 5_000; i++)
        {
            var draft = RandomOrder(random);
            var price = draft.Price();

            Assert.True(price.TotalCents >= 0, $"Negative total for {draft}");
            Assert.InRange(price.DiscountCents, 0, price.SubtotalCents);
            Assert.True(price.TaxCents >= 0 && price.TipCents >= 0);
            Assert.Equal(price.SubtotalCents - price.DiscountCents + price.TaxCents + price.TipCents, price.TotalCents);
        }
    }
}
