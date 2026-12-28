using Pizza.Pricing;
using static Pizza.Tests.Pricing.TestOrders;

namespace Pizza.Tests.Pricing;

public class TipTests
{
    [Theory]
    [InlineData("5", TipKind.Dollars, 500)]
    [InlineData("$4.50", TipKind.Dollars, 450)]
    [InlineData("4.5", TipKind.Dollars, 450)]
    [InlineData("0", TipKind.Dollars, 0)]
    [InlineData("100", TipKind.Dollars, 10_000)]
    [InlineData("15%", TipKind.Percent, 1500)]
    [InlineData("12.5%", TipKind.Percent, 1250)]
    [InlineData("0%", TipKind.Percent, 0)]
    [InlineData("100%", TipKind.Percent, 10_000)]
    public void ValidInput_Parses(string input, TipKind kind, long amount)
    {
        Assert.True(TipInput.TryParse(input, out var tip, out _));
        Assert.Equal(new Tip(kind, amount), tip);
    }

    [Theory]
    [InlineData("-1", "A tip can't be negative.")]
    [InlineData("-5%", "A tip can't be negative.")]
    [InlineData("abc", "'abc' isn't a number. Enter dollars, for example 5.00, or a percent, for example 15%.")]
    [InlineData("", "'' isn't a number. Enter dollars, for example 5.00, or a percent, for example 15%.")]
    [InlineData("4.505", "A dollar tip can have at most two decimal places.")]
    [InlineData("100.01", "A tip can't be more than $100.00.")]
    [InlineData("101%", "A tip can't be more than 100%.")]
    [InlineData("ten%", "'ten%' isn't a valid percent. Enter a number with up to two decimal places, for example 15%.")]
    public void InvalidInput_IsRejectedWithAClearMessage(string input, string expectedError)
    {
        Assert.False(TipInput.TryParse(input, out _, out string error));
        Assert.Equal(expectedError, error);
    }

    [Fact]
    public void ZeroTip_IsValid_InBothModes()
    {
        var order = Order(Line(1, "Large", "pepperoni"));

        Assert.Equal(1380, order.WithTip(Tip.Dollars(0)).Price().TotalCents);
        Assert.Equal(1380, order.WithTip(Tip.Percent(0)).Price().TotalCents);
    }

    [Fact]
    public void DollarTip_IsAddedUntaxed()
    {
        var price = Order(Line(1, "Large", "pepperoni")).WithTip(Tip.Dollars(250)).Price();

        Assert.Equal(84, price.TaxCents);
        Assert.Equal(1630, price.TotalCents);
    }

    [Fact]
    public void TipOnEmptyOrder_IsRejected()
    {
        var errors = OrderRules.Validate(TheMenu, OrderDraft.Empty with { Tip = Tip.Dollars(500) });
        Assert.Equal(["Add a pizza before adding a tip."], errors);

        Assert.Empty(OrderRules.Validate(TheMenu, OrderDraft.Empty)); // the default $0 tip is fine
    }
}
