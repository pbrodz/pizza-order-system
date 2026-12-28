namespace Pizza.Pricing;

/// <summary>
/// Shape rules for an order. The builder checks them on every command, and the service
/// checks them on every submit and update. Each failure is a message a customer can act on.
/// </summary>
public static class OrderRules
{
    public const int MaxPizzasPerOrder = 20;
    public const long MaxTipPercentBasisPoints = 100_00; // 100%
    public const long MaxTipDollarsCents = 100_00;       // $100.00

    /// <summary>Everything except "the order is empty", which only matters on submit.</summary>
    public static IReadOnlyList<string> Validate(Menu menu, OrderDraft draft)
    {
        var errors = new List<string>();

        for (int i = 0; i < draft.Lines.Count; i++)
            errors.AddRange(ValidateLine(menu, draft.Lines[i], lineNumber: i + 1));

        long totalPizzas = draft.Lines.Sum(l => (long)Math.Max(l.Quantity, 0));
        if (totalPizzas > MaxPizzasPerOrder)
            errors.Add($"An order can have at most {MaxPizzasPerOrder} pizzas. This one has {totalPizzas}.");

        errors.AddRange(ValidatePromoSet(menu, draft.PromoCodes));

        if (CheckTip(draft.Tip, orderIsEmpty: draft.Lines.Count == 0) is { } tipError)
            errors.Add(tipError);

        return errors;
    }

    public static IReadOnlyList<string> ValidateForSubmit(Menu menu, OrderDraft draft)
    {
        var errors = new List<string>();
        if (draft.Lines.Count == 0)
            errors.Add("An order needs at least one pizza.");
        errors.AddRange(Validate(menu, draft));
        return errors;
    }

    public static IReadOnlyList<string> ValidateLine(Menu menu, OrderLine line, int lineNumber)
    {
        var errors = new List<string>();
        string where = $"Line {lineNumber}";

        if (menu.FindSize(line.Size) is null)
            errors.Add($"{where}: unknown size '{line.Size}'. Choose {string.Join(", ", menu.Sizes.Select(s => s.Name))}.");

        if (line.Quantity < 1)
            errors.Add($"{where}: quantity must be a whole number of at least 1.");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in line.Toppings)
        {
            if (menu.FindTopping(name) is null)
                errors.Add($"{where}: unknown topping '{name}'.");
            else if (!seen.Add(name.Trim()))
                errors.Add($"{where}: '{name.Trim()}' is listed twice. A pizza can have each topping once.");
        }

        return errors;
    }

    public static string? CheckTip(Tip tip, bool orderIsEmpty)
    {
        if (tip.Amount < 0)
            return "A tip can't be negative.";
        if (tip.Kind == TipKind.Percent && tip.Amount > MaxTipPercentBasisPoints)
            return "A tip can't be more than 100%.";
        if (tip.Kind == TipKind.Dollars && tip.Amount > MaxTipDollarsCents)
            return $"A tip can't be more than {Money.Format(MaxTipDollarsCents)}.";
        if (orderIsEmpty && tip.Amount != 0)
            return "Add a pizza before adding a tip.";
        return null;
    }

    /// <summary>
    /// Checks a code the customer is entering against the codes already on the order.
    /// Conflicts are checked by presence, whether or not either discount would apply.
    /// Returns the outcome and, when accepted, the normalized code to store.
    /// </summary>
    public static PromoEntry CheckPromoEntry(Menu menu, IEnumerable<string> existingCodes, string code)
    {
        var promo = menu.FindPromo(code);
        if (promo is null)
            return PromoEntry.Refused($"'{code.Trim()}' isn't a valid promo code.");

        foreach (string existingCode in existingCodes)
        {
            if (PromoCode.Normalize(existingCode) == PromoCode.Normalize(promo.Code))
                return PromoEntry.AlreadyApplied(promo.Code);

            if (menu.FindPromo(existingCode) is { } existing && promo.ConflictsWithPromo(existing))
                return PromoEntry.Refused(
                    $"{promo.Code} can't be combined with {existing.Code}. Remove {existing.Code} first.");
        }

        return PromoEntry.Accepted(promo.Code);
    }

    /// <summary>Server-side check of a whole set of codes: unknown codes and any conflicting pair.</summary>
    public static IReadOnlyList<string> ValidatePromoSet(Menu menu, IReadOnlyList<string> codes)
    {
        var errors = new List<string>();
        var accepted = new List<string>();
        foreach (string code in codes)
        {
            var entry = CheckPromoEntry(menu, accepted, code);
            if (entry.Outcome == PromoEntryOutcome.Refused)
                errors.Add(entry.Message);
            else if (entry.Outcome == PromoEntryOutcome.Accepted)
                accepted.Add(entry.Code!);
        }
        return errors;
    }
}

public enum PromoEntryOutcome { Accepted, AlreadyApplied, Refused }

public sealed record PromoEntry(PromoEntryOutcome Outcome, string? Code, string Message)
{
    public static PromoEntry Accepted(string code) => new(PromoEntryOutcome.Accepted, code, $"{code} added.");
    public static PromoEntry AlreadyApplied(string code) => new(PromoEntryOutcome.AlreadyApplied, code, $"{code} is already on the order.");
    public static PromoEntry Refused(string message) => new(PromoEntryOutcome.Refused, null, message);
}
