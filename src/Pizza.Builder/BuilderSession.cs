using System.Globalization;
using System.Text;
using Pizza.Pricing;

namespace Pizza.Builder;

/// <summary>
/// Holds the draft order and runs one command at a time. A change is applied only if the
/// resulting order passes <see cref="OrderRules"/>; otherwise the draft is left as it was and
/// the rule's message is shown. After every command the total is recalculated with the shared
/// <see cref="PriceCalculator"/>, the same function the service uses.
/// </summary>
public sealed class BuilderSession(Menu menu)
{
    private List<OrderLine> _lines = [];
    private List<string> _promoCodes = [];
    private Tip _tip = Tip.None;

    public OrderDraft Draft => new(_lines.ToList(), _promoCodes.ToList(), _tip);

    public async Task<string> ExecuteAsync(string input)
    {
        var output = new StringBuilder();
        string trimmed = input.Trim();
        if (trimmed.Length == 0)
            return "";

        string[] parts = trimmed.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string command = parts[0].ToLowerInvariant();
        string rest = parts.Length > 1 ? parts[1] : "";
        bool showBreakdown = true;

        switch (command)
        {
            case "add": Add(rest, output); break;
            case "remove": Remove(rest, output); break;
            case "modify": Modify(rest, output); break;
            case "tip": SetTip(rest, output); break;
            case "promo": Promo(rest, output); break;
            case "describe":
                output.Append(OrderDescriber.Describe(menu, Draft));
                showBreakdown = false; // the description already ends with the breakdown
                break;
            default:
                output.AppendLine($"Unknown command '{parts[0]}'. Type help for the list of commands.");
                break;
        }

        await Task.CompletedTask;
        if (showBreakdown)
            output.Append(Breakdown());
        return output.ToString();
    }

    // ---- Editing the draft ---------------------------------------------------------------

    // add <quantity> <size> [topping, topping, ...]
    private void Add(string args, StringBuilder output)
    {
        if (ParseLine(args, output) is not { } line)
            return;
        var lines = _lines.Append(line).ToList();
        if (TryApply(Draft with { Lines = lines }, output))
            output.AppendLine($"Added line {_lines.Count}: {LineText(_lines[^1])}.");
    }

    // remove <line number>
    private void Remove(string args, StringBuilder output)
    {
        if (ParseLineNumber(args, output) is not { } index)
            return;
        var removed = _lines[index];
        var lines = _lines.Where((_, i) => i != index).ToList();
        var tip = _tip;
        if (lines.Count == 0 && tip.Amount != 0)
        {
            tip = Tip.None; // a tip on an empty order is not allowed
            output.AppendLine("The order is now empty, so the tip is reset to $0.00.");
        }
        if (TryApply(Draft with { Lines = lines, Tip = tip }, output))
            output.AppendLine($"Removed line {index + 1}: {LineText(removed)}.");
    }

    // modify <line number> <quantity> <size> [topping, topping, ...]
    private void Modify(string args, StringBuilder output)
    {
        string[] parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            output.AppendLine("Usage: modify <line number> <quantity> <size> [topping, topping, ...]");
            return;
        }
        if (ParseLineNumber(parts[0], output) is not { } index || ParseLine(parts[1], output) is not { } line)
            return;
        var lines = _lines.ToList();
        lines[index] = line;
        if (TryApply(Draft with { Lines = lines }, output))
            output.AppendLine($"Line {index + 1} is now: {LineText(_lines[index])}.");
    }

    // tip <dollars> | tip <percent>%
    private void SetTip(string args, StringBuilder output)
    {
        if (args.Length == 0)
        {
            output.AppendLine("Usage: tip <dollars> or tip <percent>%, for example tip 5.00 or tip 15%");
            return;
        }
        if (!TipInput.TryParse(args, out var tip, out string error))
        {
            output.AppendLine($"  ! {error}");
            return;
        }
        if (TryApply(Draft with { Tip = tip }, output))
            output.AppendLine(tip.Kind == TipKind.Percent
                ? $"Tip set to {tip.Amount / 100}.{tip.Amount % 100:D2}% of the bill after discount and tax."
                : $"Tip set to {Money.Format(tip.Amount)}.");
    }

    // promo <code> | promo remove <code>
    private void Promo(string args, StringBuilder output)
    {
        string[] parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            output.AppendLine("Usage: promo <code> or promo remove <code>");
            return;
        }

        if (parts[0].Equals("remove", StringComparison.OrdinalIgnoreCase) && parts.Length == 2)
        {
            string code = PromoCode.Normalize(parts[1]);
            if (_promoCodes.Remove(code))
                output.AppendLine($"Removed {code}.");
            else
                output.AppendLine($"  ! {code} isn't on the order.");
            return;
        }

        var entry = OrderRules.CheckPromoEntry(menu, _promoCodes, args);
        switch (entry.Outcome)
        {
            case PromoEntryOutcome.Accepted:
                _promoCodes.Add(entry.Code!);
                output.AppendLine(entry.Message);
                break;
            case PromoEntryOutcome.AlreadyApplied:
                output.AppendLine(entry.Message);
                break;
            default:
                output.AppendLine($"  ! {entry.Message}");
                break;
        }
    }

    /// <summary>Applies the candidate only if it passes the shared rules; otherwise shows why.</summary>
    private bool TryApply(OrderDraft candidate, StringBuilder output)
    {
        var errors = OrderRules.Validate(menu, candidate);
        if (errors.Count > 0)
        {
            foreach (string error in errors)
                output.AppendLine($"  ! {error}");
            return false;
        }
        _lines = candidate.Lines.Select(Canonical).ToList();
        _promoCodes = candidate.PromoCodes.ToList();
        _tip = candidate.Tip;
        return true;
    }

    private OrderLine Canonical(OrderLine line) => new(
        menu.FindSize(line.Size)!.Name,
        line.Quantity,
        line.Toppings.Select(t => menu.FindTopping(t)!.Name).ToList());

    private static OrderLine? ParseLine(string args, StringBuilder output)
    {
        string[] parts = args.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            output.AppendLine("Usage: <quantity> <size> [topping, topping, ...], for example: 2 large pepperoni, extra cheese");
            return null;
        }
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int quantity))
        {
            output.AppendLine($"  ! Quantity must be a whole number of at least 1, not '{parts[0]}'.");
            return null;
        }
        var toppings = parts.Length == 3
            ? parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        return new OrderLine(parts[1], quantity, toppings);
    }

    private int? ParseLineNumber(string text, StringBuilder output)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= 1 && number <= _lines.Count)
            return number - 1;
        output.AppendLine(_lines.Count == 0
            ? "  ! The order has no lines yet."
            : $"  ! Line number must be between 1 and {_lines.Count}.");
        return null;
    }

    private static string LineText(OrderLine line) =>
        $"{line.Quantity} x {line.Size}" + (line.Toppings.Count == 0 ? "" : ", " + string.Join(", ", line.Toppings.Order(StringComparer.Ordinal)));

    // ---- Display -------------------------------------------------------------------------

    public string Breakdown()
    {
        var price = PriceCalculator.Calculate(menu, Draft);
        var text = new StringBuilder();
        text.AppendLine();
        text.AppendLine(Row("Subtotal", price.SubtotalCents));
        text.AppendLine(Row("Discount", -price.DiscountCents) + (price.AppliedPromos.Count > 0 ? $"  ({string.Join(", ", price.AppliedPromos)})" : ""));
        text.AppendLine(Row("Tax", price.TaxCents));
        text.AppendLine(Row("Tip", price.TipCents));
        text.AppendLine(Row("Total", price.TotalCents));
        foreach (string message in price.Messages)
            text.AppendLine($"  {message}");
        return text.ToString();
    }

    private static string Row(string label, long cents) => $"  {label,-9}{Money.Format(cents),10}";
}
