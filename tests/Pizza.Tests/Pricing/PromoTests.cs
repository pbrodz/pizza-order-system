using Pizza.Pricing;
using static Pizza.Tests.Pricing.TestOrders;

namespace Pizza.Tests.Pricing;

public class PromoTests
{
    // 4 Small plain = exactly $20.00.
    private static OrderDraft Exactly2000() => Order(Line(4, "Small"));

    // 1 Small (pepperoni, bacon, chicken, garlic) $7.05 + 1 Large pepperoni $12.96 = $20.01.
    private static OrderDraft Exactly2001() =>
        Order(Line(1, "Small", "pepperoni", "bacon", "chicken", "garlic"), Line(1, "Large", "pepperoni"));

    [Fact]
    public void Save5_AtExactly2000_DoesNotApply_AndExplainsWhy()
    {
        var price = Exactly2000().WithPromo("SAVE5").Price();

        Assert.Equal(2000, price.SubtotalCents);
        Assert.Equal(0, price.DiscountCents);
        Assert.Empty(price.AppliedPromos);
        Assert.Equal(["SAVE5 needs an order over $20.00."], price.Messages);
        Assert.Equal(2130, price.TotalCents); // 2000 + 130 tax
    }

    [Fact]
    public void Save5_At2001_Applies()
    {
        var price = Exactly2001().WithPromo("SAVE5").Price();

        Assert.Equal(2001, price.SubtotalCents);
        Assert.Equal(500, price.DiscountCents);
        Assert.Equal(["SAVE5"], price.AppliedPromos);
        Assert.Empty(price.Messages);
    }

    [Fact]
    public void Save5_EligibilityIsRecheckedOnEveryCalculation()
    {
        var draft = Exactly2001().WithPromo("SAVE5");
        Assert.Equal(500, draft.Price().DiscountCents);

        var smaller = draft with { Lines = [Line(1, "Large", "pepperoni")] };
        Assert.Equal(0, smaller.Price().DiscountCents);
        Assert.Equal(["SAVE5"], smaller.PromoCodes); // the code stays on the order
    }

    [Theory]
    [InlineData("ILOVEPIZZA", "SAVE5")]
    [InlineData("SAVE5", "ILOVEPIZZA")]
    public void ConflictingPromos_AreRefusedOnEntry_InEitherOrder(string first, string second)
    {
        var entry = OrderRules.CheckPromoEntry(TheMenu, [first], second);

        Assert.Equal(PromoEntryOutcome.Refused, entry.Outcome);
        Assert.Equal($"{second} can't be combined with {first}. Remove {first} first.", entry.Message);
    }

    [Fact]
    public void Conflict_IsCheckedByPresence_EvenWhenSave5WouldNotApply()
    {
        // SAVE5 on a $12.96 order gives $0, but it still blocks ILOVEPIZZA.
        var entry = OrderRules.CheckPromoEntry(TheMenu, ["SAVE5"], "ILOVEPIZZA");
        Assert.Equal(PromoEntryOutcome.Refused, entry.Outcome);
    }

    [Theory]
    [InlineData("ILOVEPIZZA", "SAVE5")]
    [InlineData("SAVE5", "ILOVEPIZZA")]
    public void ConflictingPromos_OnOneOrder_FailValidation_InEitherOrder(string first, string second)
    {
        var draft = Order(Line(2, "Large", "pepperoni", "bacon")).WithPromo(first, second);

        var ex = Assert.Throws<OrderValidationException>(() => draft.Price());
        Assert.Contains(ex.Errors, e => e.Contains("can't be combined"));
    }

    [Fact]
    public void ConflictDeclaredOnOneSideOnly_IsEnough()
    {
        var oneSided = new Menu(
            [new Size("Large", 1200)], [], [],
            [
                new Promo("A", new PercentOff(1000), new AlwaysEligible(), ConflictsWith: ["B"]),
                new Promo("B", new AmountOff(100), new AlwaysEligible(), ConflictsWith: []),
            ],
            taxRateBasisPoints: 0);

        Assert.Equal(PromoEntryOutcome.Refused, OrderRules.CheckPromoEntry(oneSided, ["A"], "B").Outcome);
        Assert.Equal(PromoEntryOutcome.Refused, OrderRules.CheckPromoEntry(oneSided, ["B"], "A").Outcome);
    }

    [Fact]
    public void UnknownCode_IsRefused()
    {
        var entry = OrderRules.CheckPromoEntry(TheMenu, [], "FREEPIZZA");

        Assert.Equal(PromoEntryOutcome.Refused, entry.Outcome);
        Assert.Equal("'FREEPIZZA' isn't a valid promo code.", entry.Message);
    }

    [Fact]
    public void SameCodeTwice_IsANoOp()
    {
        Assert.Equal(PromoEntryOutcome.AlreadyApplied,
            OrderRules.CheckPromoEntry(TheMenu, ["ILOVEPIZZA"], "ilovepizza").Outcome);

        var price = Order(Line(1, "Large", "pepperoni")).WithPromo("ILOVEPIZZA", " ilovepizza ").Price();
        Assert.Equal(130, price.DiscountCents); // applied once, not twice
    }

    [Fact]
    public void Codes_AreCaseInsensitiveAndTrimmed()
    {
        var entry = OrderRules.CheckPromoEntry(TheMenu, [], "  iLovePizza ");

        Assert.Equal(PromoEntryOutcome.Accepted, entry.Outcome);
        Assert.Equal("ILOVEPIZZA", entry.Code);
    }

    [Fact]
    public void AmountOff_NeverExceedsSubtotal()
    {
        var menu = new Menu(
            [new Size("Small", 500)], [], [],
            [new Promo("BIG", new AmountOff(10_000), new AlwaysEligible(), [])],
            taxRateBasisPoints: 650);

        var price = PriceCalculator.Calculate(menu, Order(Line(1, "Small")).WithPromo("BIG"));

        Assert.Equal(500, price.DiscountCents);
        Assert.Equal(0, price.TotalCents);
    }

    [Theory]
    [InlineData(1000, "10%")]
    [InlineData(650, "6.5%")]
    [InlineData(1275, "12.75%")]
    [InlineData(5, "0.05%")]
    public void PercentOff_DescribesItselfWithOnlyTheDecimalsItNeeds(int basisPoints, string percent) =>
        Assert.Equal($"{percent} off the subtotal", new PercentOff(basisPoints).Description);

    [Fact]
    public void AmountOff_DescribesItselfInDollars() =>
        Assert.Equal("$5.00 off", new AmountOff(500).Description);
}
