using Pizza.Builder;
using Pizza.Pricing;

namespace Pizza.Tests.Builder;

public class BuilderCommandTests
{
    private readonly BuilderSession _session = new(Menu.Default, new OrderServiceClient(new HttpClient(), RetryPolicy.Default));

    private Task<string> Run(string command) => _session.ExecuteAsync(command);

    /// <summary>A breakdown row: the label, then the amount, with any column padding between.</summary>
    private static void AssertRow(string output, string label, string amount) =>
        Assert.Matches($@"(?m)^\s*{label}\s+{System.Text.RegularExpressions.Regex.Escape(amount)}", output);

    [Fact]
    public async Task EveryCommand_ShowsTheRecalculatedBreakdown()
    {
        string afterAdd = await Run("add 1 large pepperoni");
        AssertRow(afterAdd, "Subtotal", "$12.96");
        AssertRow(afterAdd, "Tax", "$0.84");
        AssertRow(afterAdd, "Total", "$13.80");

        string afterPromo = await Run("promo ilovepizza");
        AssertRow(afterPromo, "Discount", "-$1.30  (ILOVEPIZZA)");
        AssertRow(afterPromo, "Total", "$12.42");

        string afterTip = await Run("tip 15%");
        AssertRow(afterTip, "Tip", "$1.86");
        AssertRow(afterTip, "Total", "$14.28");
    }

    [Fact]
    public async Task GoldenCase4_ThroughCommands()
    {
        await Run("add 2 large pepperoni, bacon");
        await Run("promo ILOVEPIZZA");
        string output = await Run("tip 15%");

        Assert.Equal(3148, PriceCalculator.Calculate(Menu.Default, _session.Draft).TotalCents);
        AssertRow(output, "Total", "$31.48");
    }

    [Fact]
    public async Task ToppingsWithSpaces_AreCommaSeparated()
    {
        await Run("add 1 medium extra cheese, sun-dried tomatoes");
        Assert.Equal(["extra cheese", "sun-dried tomatoes"], _session.Draft.Lines[0].Toppings);
    }

    [Theory]
    [InlineData("add 1.5 large", "Quantity must be a whole number of at least 1, not '1.5'.")]
    [InlineData("add 0 large", "Line 1: quantity must be a whole number of at least 1.")]
    [InlineData("add 21 small", "An order can have at most 20 pizzas. This one has 21.")]
    [InlineData("add 1 large pepperoni, Pepperoni", "Line 1: 'Pepperoni' is listed twice. A pizza can have each topping once.")]
    [InlineData("add 1 huge", "Line 1: unknown size 'huge'. Choose Small, Medium, Large.")]
    [InlineData("tip 5", "Add a pizza before adding a tip.")]
    [InlineData("promo FREEPIZZA", "'FREEPIZZA' isn't a valid promo code.")]
    public async Task InvalidChanges_ShowTheRuleMessage_AndLeaveTheDraftUnchanged(string command, string expected)
    {
        string output = await Run(command);

        Assert.Contains($"! {expected}", output);
        Assert.Empty(_session.Draft.Lines);
        Assert.Equal(Tip.None, _session.Draft.Tip);
        AssertRow(output, "Total", "$0.00");
    }

    [Fact]
    public async Task ConflictingPromo_IsRefused_UntilTheOtherIsRemoved()
    {
        await Run("add 2 large pepperoni, bacon");
        await Run("promo ILOVEPIZZA");

        string refused = await Run("promo save5");
        Assert.Contains("! SAVE5 can't be combined with ILOVEPIZZA. Remove ILOVEPIZZA first.", refused);
        Assert.Equal(["ILOVEPIZZA"], _session.Draft.PromoCodes);

        await Run("promo remove ilovepizza");
        string accepted = await Run("promo save5");
        AssertRow(accepted, "Total", "$25.09"); // golden case 5
    }

    [Fact]
    public async Task IneligiblePromo_StaysOnTheOrder_WithAMessage()
    {
        await Run("add 1 large pepperoni");
        string output = await Run("promo SAVE5");

        Assert.Equal(["SAVE5"], _session.Draft.PromoCodes);
        Assert.Contains("SAVE5 needs an order over $20.00.", output);
    }

    [Fact]
    public async Task Modify_ReplacesALine()
    {
        await Run("add 1 small");
        string output = await Run("modify 1 2 large bacon");

        Assert.Contains("Line 1 is now: 2 x Large, bacon.", output);
        var line = Assert.Single(_session.Draft.Lines);
        Assert.Equal(("Large", 2), (line.Size, line.Quantity));
        Assert.Equal(["bacon"], line.Toppings);
    }

    [Fact]
    public async Task ModifyPlusMinus_AddsAndRemovesToppings_KeepingSizeAndQuantity()
    {
        await Run("add 2 large pepperoni, bacon");
        string output = await Run("modify 1 +chicken -bacon +extra cheese");

        Assert.Contains("Line 1 is now: 2 x Large, chicken, extra cheese, pepperoni.", output);
        var line = Assert.Single(_session.Draft.Lines);
        Assert.Equal(("Large", 2), (line.Size, line.Quantity));
        Assert.Equal(["pepperoni", "chicken", "extra cheese"], line.Toppings);
        // 2 x (12.00 + 0.96 + 1.32 + 0.96) = 30.48
        AssertRow(output, "Subtotal", "$30.48");
    }

    [Fact]
    public async Task ModifyPlusMinus_HandlesHyphenatedNames_CaseAndCommas()
    {
        await Run("add 1 small");
        await Run("modify 1 +Sun-Dried Tomatoes, +garlic");
        string output = await Run("modify 1 -SUN-DRIED TOMATOES");

        Assert.Equal(["garlic"], _session.Draft.Lines[0].Toppings);
        Assert.Contains("Line 1 is now: 1 x Small, garlic.", output);
    }

    [Theory]
    [InlineData("modify 1 +pepperoni", "Line 1 already has pepperoni.")]
    [InlineData("modify 1 -bacon", "Line 1 doesn't have bacon.")]
    [InlineData("modify 1 +truffle", "Line 1: unknown topping 'truffle'.")]
    [InlineData("modify 1 +", "Put a topping name right after + or -, for example +chicken.")]
    [InlineData("modify 1 +chicken -bacon", "Line 1 doesn't have bacon.")]
    [InlineData("modify 2 +chicken", "Line number must be between 1 and 1.")]
    public async Task ModifyPlusMinus_Refused_LeavesTheLineUnchanged(string command, string expected)
    {
        await Run("add 1 medium pepperoni");
        string output = await Run(command);

        Assert.Contains($"! {expected}", output);
        Assert.Equal(["pepperoni"], Assert.Single(_session.Draft.Lines).Toppings);
    }

    [Fact]
    public async Task Menu_ShowsEveryToppingPricePerSize_ByCategory()
    {
        string output = await Run("menu");

        AssertMenuRow(output, "Small", "$5.00", "$0.40", "$0.55");
        AssertMenuRow(output, "Medium", "$7.00", "$0.56", "$0.77");
        AssertMenuRow(output, "Large", "$12.00", "$0.96", "$1.32");
        Assert.Contains("Basic:    black olives, extra cheese, green peppers, onions, pepperoni, sausage", output);
        Assert.Contains("Premium:  artichoke hearts, bacon, chicken, garlic, pineapple, sun-dried tomatoes", output);
        Assert.DoesNotContain("Total", output); // menu changes nothing, so no breakdown
    }

    [Fact]
    public void Menu_ShowsANewSizeAndCategory_WithoutCodeChanges()
    {
        var extended = new Menu(
            sizes: [.. Menu.Default.Sizes, new Size("Party", 2000)],
            categories: [.. Menu.Default.Categories, new ToppingCategory("Gourmet", 1500)],
            toppings: [.. Menu.Default.Toppings, new Topping("truffle", "Gourmet")],
            promos: Menu.Default.Promos,
            taxRateBasisPoints: DefaultMenu.TaxRateBasisPoints);

        string output = MenuText.Text(extended);

        Assert.Contains("Gourmet topping", output);
        AssertMenuRow(output, "Party", "$20.00", "$1.60", "$2.20", "$3.00");
        Assert.Contains("Gourmet:  truffle", output);
    }

    [Fact]
    public async Task Menu_ListsPromoCodes_WithDiscountConditionAndConflicts()
    {
        string output = await Run("menu");

        Assert.Contains("  ILOVEPIZZA  10% off the subtotal. Can't be combined with SAVE5.", output);
        Assert.Contains("  SAVE5       $5.00 off. Needs an order over $20.00. Can't be combined with ILOVEPIZZA.", output);
    }

    [Fact]
    public void Menu_ListsANewPromo_AndAOneSidedConflictOnBothLines()
    {
        // PARTY3 declares the conflict with SAVE5; SAVE5's own data doesn't mention PARTY3.
        var extended = new Menu(
            Menu.Default.Sizes, Menu.Default.Categories, Menu.Default.Toppings,
            promos: [.. Menu.Default.Promos, new Promo("PARTY3", new AmountOff(300), new SubtotalOver(3000), ConflictsWith: ["SAVE5"])],
            taxRateBasisPoints: DefaultMenu.TaxRateBasisPoints);

        string output = MenuText.Promos(extended);

        Assert.Contains("  PARTY3      $3.00 off. Needs an order over $30.00. Can't be combined with SAVE5.", output);
        Assert.Contains("  SAVE5       $5.00 off. Needs an order over $20.00. Can't be combined with ILOVEPIZZA, PARTY3.", output);
    }

    [Fact]
    public async Task UnknownToppingOrPromo_PointsToTheMenu()
    {
        await Run("add 1 large");

        string topping = await Run("modify 1 +topping black olives");
        Assert.Contains("! Line 1: unknown topping 'topping black olives'.", topping);
        Assert.Contains("Type menu to see the toppings.", topping);

        string promo = await Run("promo FREEPIZZA");
        Assert.Contains("Type menu to see the promo codes.", promo);

        string conflict = await Run("promo ILOVEPIZZA");
        Assert.DoesNotContain("Type menu", conflict); // a known code gets no hint
    }

    [Fact]
    public async Task PromoWithNoCode_ShowsUsageAndTheCodes()
    {
        string output = await Run("promo");

        Assert.Contains("Usage: promo <code> or promo remove <code>", output);
        Assert.Contains("ILOVEPIZZA  10% off the subtotal.", output);
    }

    /// <summary>A whole menu table row: the cells in order, with only column padding between.</summary>
    private static void AssertMenuRow(string output, params string[] cells) =>
        Assert.Matches(@"(?m)^" + string.Join(@"\s+", cells.Select(System.Text.RegularExpressions.Regex.Escape)) + @"\s*$", output);

    [Fact]
    public async Task RemovingTheLastLine_ResetsTheTip()
    {
        await Run("add 1 small");
        await Run("tip 2");

        string output = await Run("remove 1");

        Assert.Contains("the tip is reset to $0.00", output);
        Assert.Empty(_session.Draft.Lines);
        Assert.Equal(Tip.None, _session.Draft.Tip);
    }

    [Fact]
    public async Task Describe_ListsLinesWithSortedToppings_AndTheTotal()
    {
        await Run("add 2 large pepperoni, bacon");

        string output = await Run("describe");

        Assert.Contains("2 x Large, bacon, pepperoni  $28.56", output);
        AssertRow(output, "Total", "$30.42");
    }
}
