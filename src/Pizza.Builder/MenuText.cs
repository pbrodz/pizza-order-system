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

        text.AppendLine();
        text.Append(Promos(menu));
        return text.ToString();
    }

    /// <summary>
    /// One line per promo, built from its rules: the discount, the condition (left out when it
    /// has none) and every code it conflicts with, whichever side declares the conflict.
    /// </summary>
    public static string Promos(Menu menu)
    {
        var promos = menu.Promos.OrderBy(p => p.Code, StringComparer.Ordinal).ToList();
        if (promos.Count == 0)
            return "";
        int codeWidth = promos.Max(p => p.Code.Length);
        var text = new StringBuilder("Promo codes:" + Environment.NewLine);
        foreach (var promo in promos)
        {
            var parts = new List<string> { $"{Capitalize(promo.Discount.Description)}." };
            if (promo.Eligibility is not AlwaysEligible)
                parts.Add($"Needs {promo.Eligibility.Requirement}.");
            var conflicts = promos.Where(o => o != promo && promo.ConflictsWithPromo(o)).Select(o => o.Code).ToList();
            if (conflicts.Count > 0)
                parts.Add($"Can't be combined with {string.Join(", ", conflicts)}.");
            text.AppendLine($"  {promo.Code.PadRight(codeWidth)}  {string.Join(" ", parts)}");
        }
        return text.ToString();
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
