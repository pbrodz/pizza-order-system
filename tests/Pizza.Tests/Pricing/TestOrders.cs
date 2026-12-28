using Pizza.Pricing;

namespace Pizza.Tests.Pricing;

internal static class TestOrders
{
    public static readonly Menu Menu = Pizza.Pricing.Menu.Default;

    public static OrderLine Line(int quantity, string size, params string[] toppings) => new(size, quantity, toppings);

    public static OrderDraft Order(params OrderLine[] lines) => new(lines, [], Tip.None);

    public static OrderDraft WithPromo(this OrderDraft draft, params string[] codes) => draft with { PromoCodes = codes };

    public static OrderDraft WithTip(this OrderDraft draft, Tip tip) => draft with { Tip = tip };

    public static PriceBreakdown Price(this OrderDraft draft) => PriceCalculator.Calculate(Menu, draft);
}
