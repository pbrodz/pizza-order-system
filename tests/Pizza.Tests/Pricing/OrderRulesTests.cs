using Pizza.Pricing;
using static Pizza.Tests.Pricing.TestOrders;

namespace Pizza.Tests.Pricing;

public class OrderRulesTests
{
    [Fact]
    public void EmptyOrder_CannotBeSubmitted_ButPricesAsZeroWhileBuilding()
    {
        Assert.Contains("An order needs at least one pizza.", OrderRules.ValidateForSubmit(TheMenu, OrderDraft.Empty));
        Assert.Equal(0, OrderDraft.Empty.Price().TotalCents);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Quantity_MustBeAtLeastOne(int quantity)
    {
        var errors = OrderRules.Validate(TheMenu, Order(Line(quantity, "Large")));
        Assert.Equal(["Line 1: quantity must be a whole number of at least 1."], errors);
    }

    [Fact]
    public void TwentyPizzas_IsAllowed_TwentyOneIsNot()
    {
        Assert.Empty(OrderRules.Validate(TheMenu, Order(Line(15, "Small"), Line(5, "Large"))));

        var errors = OrderRules.Validate(TheMenu, Order(Line(15, "Small"), Line(6, "Large")));
        Assert.Equal(["An order can have at most 20 pizzas. This one has 21."], errors);
    }

    [Fact]
    public void DuplicateTopping_OnOnePizza_IsRejected()
    {
        var errors = OrderRules.Validate(TheMenu, Order(Line(1, "Large", "pepperoni", "Pepperoni")));
        Assert.Equal(["Line 1: 'Pepperoni' is listed twice. A pizza can have each topping once."], errors);
    }

    [Fact]
    public void UnknownSizeAndTopping_AreRejected()
    {
        var errors = OrderRules.Validate(TheMenu, Order(Line(1, "Huge", "anchovies")));

        Assert.Contains(errors, e => e.StartsWith("Line 1: unknown size 'Huge'"));
        Assert.Contains("Line 1: unknown topping 'anchovies'.", errors);
    }

    [Fact]
    public void Calculate_RefusesAnInvalidOrder()
    {
        Assert.Throws<OrderValidationException>(() => Order(Line(0, "Large")).Price());
    }

    [Fact]
    public void Describe_ListsQuantitySizeSortedToppingsAndTotals()
    {
        var draft = Order(Line(2, "Large", "pepperoni", "bacon"), Line(1, "Small"))
            .WithPromo("ILOVEPIZZA");

        string text = OrderDescriber.Describe(TheMenu, draft);

        Assert.Contains("2 x Large, bacon, pepperoni  $28.56", text);
        Assert.Contains("1 x Small, no toppings  $5.00", text);
        Assert.Contains($"Total  {Money.Format(draft.Price().TotalCents)}", text);
    }
}
