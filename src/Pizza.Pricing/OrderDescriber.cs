using System.Text;

namespace Pizza.Pricing;

/// <summary>
/// Builds the order description from the current state on request. It is never stored.
/// </summary>
public static class OrderDescriber
{
    public static string Describe(Menu menu, OrderDraft draft)
    {
        var price = PriceCalculator.Calculate(menu, draft);
        var text = new StringBuilder();

        foreach (var line in draft.Lines)
        {
            var size = menu.FindSize(line.Size)!;
            var toppings = line.Toppings
                .Select(t => menu.FindTopping(t)!)
                .OrderBy(t => t.Name, StringComparer.Ordinal)
                .ToList();
            long lineTotal = PriceCalculator.LineTotalCents(menu, line);
            string toppingText = toppings.Count == 0 ? "no toppings" : string.Join(", ", toppings.Select(t => t.Name));
            text.AppendLine($"{line.Quantity} x {size.Name}, {toppingText}  {Money.Format(lineTotal)}");
        }

        text.AppendLine($"Subtotal  {Money.Format(price.SubtotalCents)}");
        if (price.AppliedPromos.Count > 0 || price.DiscountCents > 0)
            text.AppendLine($"Discount ({string.Join(", ", price.AppliedPromos)})  -{Money.Format(price.DiscountCents)}");
        text.AppendLine($"Tax  {Money.Format(price.TaxCents)}");
        text.AppendLine($"Tip  {Money.Format(price.TipCents)}");
        text.AppendLine($"Total  {Money.Format(price.TotalCents)}");
        foreach (string message in price.Messages)
            text.AppendLine(message);

        return text.ToString();
    }
}
