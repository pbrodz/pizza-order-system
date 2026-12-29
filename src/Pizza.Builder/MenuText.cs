using System.Text;
using Pizza.Pricing;

namespace Pizza.Builder;

/// <summary>
/// Prints the menu as a price table. Everything comes from the menu data and the same
/// <see cref="Menu.ToppingPriceCents(Size, ToppingCategory)"/> the calculator uses, so a new
/// size, category or topping shows up here without a code change.
/// </summary>
public static class MenuText
{
    public static string Text(Menu menu)
    {
        var categories = menu.Categories.ToList();
        string[] header = ["Size", "Base", .. categories.Select(c => $"{c.Name} topping")];
        var rows = menu.Sizes
            .Select(size => (string[])[size.Name, Money.Format(size.BasePriceCents),
                .. categories.Select(c => Money.Format(menu.ToppingPriceCents(size, c)))])
            .ToList();

        int[] widths = header.Select((h, i) => rows.Select(r => r[i].Length).Append(h.Length).Max()).ToArray();
        var text = new StringBuilder();
        foreach (string[] row in rows.Prepend(header))
            text.AppendLine(string.Join("  ", row.Select((cell, i) => cell.PadRight(widths[i]))).TrimEnd());

        text.AppendLine();
        int labelWidth = categories.Max(c => c.Name.Length) + 1;
        foreach (var category in categories)
        {
            var names = menu.Toppings
                .Where(t => t.Category.Equals(category.Name, StringComparison.OrdinalIgnoreCase))
                .Select(t => t.Name)
                .Order(StringComparer.Ordinal);
            text.AppendLine($"{(category.Name + ":").PadRight(labelWidth)}  {string.Join(", ", names)}");
        }
        return text.ToString();
    }
}
