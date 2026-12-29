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
public sealed class BuilderSession(Menu menu, OrderServiceClient client)
{
    private List<OrderLine> _lines = [];
    private List<string> _promoCodes = [];
    private Tip _tip = Tip.None;

    public OrderDraft Draft => new(_lines.ToList(), _promoCodes.ToList(), _tip);

    /// <summary>A submission that has not had a response yet: its key and the exact order sent.</summary>
    public PendingSubmission? Pending { get; private set; }

    /// <summary>The order the service accepted, as of its last response.</summary>
    public SubmittedOrder? Submitted { get; private set; }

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
            case "submit": await SubmitAsync(output); break;
            case "status": await StatusAsync(output); break;
            case "update": await UpdateAsync(output); break;
            case "cancel": await CancelAsync(output); break;
            case "menu":
                output.Append(MenuText.Text(menu));
                showBreakdown = false; // nothing changed
                break;
            case "describe":
                output.Append(OrderDescriber.Describe(menu, Draft));
                showBreakdown = false; // the description already ends with the breakdown
                break;
            default:
                output.AppendLine($"Unknown command '{parts[0]}'. Type help for the list of commands.");
                break;
        }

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
    // modify <line number> +topping -topping ...
    private void Modify(string args, StringBuilder output)
    {
        string[] parts = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
        {
            output.AppendLine("Usage: modify <line number> <quantity> <size> [topping, topping, ...]");
            output.AppendLine("   or: modify <line number> +<topping> -<topping> ..., for example: modify 1 +chicken -bacon");
            return;
        }
        if (ParseLineNumber(parts[0], output) is not { } index)
            return;
        OrderLine? line = parts[1][0] is '+' or '-'
            ? EditToppings(index, parts[1], output)
            : ParseLine(parts[1], output);
        if (line is null)
            return;
        var lines = _lines.ToList();
        lines[index] = line;
        if (TryApply(Draft with { Lines = lines }, output))
            output.AppendLine($"Line {index + 1} is now: {LineText(_lines[index])}.");
    }

    /// <summary>
    /// Applies +topping and -topping edits, in order, to a copy of one line. A word that starts
    /// with + or - begins a new edit, so names with spaces or inner hyphens (extra cheese,
    /// sun-dried tomatoes) need no quotes. The size, quantity and toppings are then checked
    /// by the same rules as add.
    /// </summary>
    private OrderLine? EditToppings(int index, string args, StringBuilder output)
    {
        var edits = new List<(bool Add, string Name)>();
        foreach (string word in args.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (word[0] is '+' or '-')
                edits.Add((word[0] == '+', word[1..]));
            else
                edits[^1] = (edits[^1].Add, $"{edits[^1].Name} {word}");
        }

        var line = _lines[index];
        var toppings = line.Toppings.ToList();
        foreach (var (add, rawName) in edits)
        {
            string name = rawName.Trim().TrimEnd(',').Trim();
            if (name.Length == 0)
            {
                output.AppendLine("  ! Put a topping name right after + or -, for example +chicken.");
                return null;
            }
            int existing = toppings.FindIndex(t => t.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (add && existing >= 0)
            {
                output.AppendLine($"  ! Line {index + 1} already has {toppings[existing]}.");
                return null;
            }
            if (!add && existing < 0)
            {
                output.AppendLine($"  ! Line {index + 1} doesn't have {name}.");
                return null;
            }
            if (add)
                toppings.Add(name);
            else
                toppings.RemoveAt(existing);
        }
        return line with { Toppings = toppings };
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
            output.Append(MenuText.Promos(menu));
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
                if (menu.FindPromo(args) is null)
                    output.AppendLine("    Type menu to see the promo codes.");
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
            if (candidate.Lines.Any(l => l.Toppings.Any(t => menu.FindTopping(t) is null)))
                output.AppendLine("    Type menu to see the toppings.");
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

    // ---- Talking to the service ----------------------------------------------------------

    /// <summary>
    /// Creates the Idempotency-Key once, when a submission starts, and keeps it until a definitive
    /// response (2xx or 4xx) arrives. The client retries a timeout with the same key. If every
    /// attempt gets no answer, or the service answers with a 5xx, the key and the order snapshot
    /// stay pending, and the next submit resends exactly that, so an order that did reach the
    /// service is never placed twice.
    /// </summary>
    private async Task SubmitAsync(StringBuilder output)
    {
        if (Submitted is { } existing && existing.Status != "Cancelled")
        {
            output.AppendLine($"  ! Already submitted as order {existing.Id}. Use update to change it or cancel to cancel it.");
            return;
        }

        if (Pending is null)
        {
            var errors = OrderRules.ValidateForSubmit(menu, Draft);
            if (errors.Count > 0)
            {
                foreach (string error in errors)
                    output.AppendLine($"  ! {error}");
                return;
            }
            Pending = new PendingSubmission(Guid.NewGuid().ToString(), Draft);
        }
        else
        {
            output.AppendLine("Retrying your earlier submission with the same key, because it got no answer and may have gone through.");
            if (!SameOrder(Pending.Order, Draft))
                output.AppendLine("Your edits since then are not included. Once it is confirmed, use update to send them.");
        }

        var call = await client.SubmitAsync(Pending.Order, Pending.Key);
        if (!call.GotResponse)
        {
            output.AppendLine($"  ! No answer from the service after {call.Attempts} attempts ({call.LastFailure}).");
            output.AppendLine("    The order may or may not have been placed. Run submit again to retry safely with the same key.");
            return;
        }

        if ((int)call.StatusCode! >= 500)
        {
            // A response, so no automatic retry, but a server error does not say whether the
            // order was saved. Keep the key so the next submit cannot create a second order.
            output.AppendLine($"  ! The service had an error ({(int)call.StatusCode} {call.StatusCode}). The order may or may not have been placed.");
            output.AppendLine("    Run submit again to retry safely with the same key.");
            return;
        }

        var sent = Pending.Order;
        Pending = null; // a definitive answer (2xx or 4xx): this submission is settled
        if (call.Succeeded && call.Order is { } order)
        {
            Submitted = new SubmittedOrder(order.Id, order.Status, order.Version);
            output.AppendLine($"Submitted. Order {order.Id} is {order.Status} (version {order.Version}).");
            ReportServiceTotal(sent, order, output);
        }
        else
        {
            ReportError(call, output);
        }
    }

    /// <summary>GET the submitted order and refresh the status and version the builder knows.</summary>
    private async Task StatusAsync(StringBuilder output)
    {
        if (RequireSubmitted(output) is not { } submitted)
            return;
        var call = await client.GetAsync(submitted.Id);
        if (!call.GotResponse)
        {
            NoAnswer(call, output);
            return;
        }
        if (call.Succeeded && call.Order is { } order)
        {
            Submitted = submitted with { Status = order.Status, Version = order.Version };
            output.AppendLine($"Order {order.Id} is {order.Status} (version {order.Version}). Service total: {Money.Format(order.Price.TotalCents)}");
        }
        else
        {
            ReportError(call, output);
        }
    }

    /// <summary>
    /// PUT the current draft as a full replacement, with the version from the last response in
    /// If-Match. The service allows it only while Not Started and only at that version.
    /// </summary>
    private async Task UpdateAsync(StringBuilder output)
    {
        if (RequireSubmitted(output) is not { } submitted)
            return;
        var errors = OrderRules.ValidateForSubmit(menu, Draft);
        if (errors.Count > 0)
        {
            foreach (string error in errors)
                output.AppendLine($"  ! {error}");
            return;
        }

        var sent = Draft;
        var call = await client.UpdateAsync(submitted.Id, sent, submitted.Version);
        if (!call.GotResponse)
        {
            NoAnswer(call, output);
            return;
        }
        if (call.Succeeded && call.Order is { } order)
        {
            Submitted = submitted with { Status = order.Status, Version = order.Version };
            // The service also answers 200 when the order already holds exactly this draft (a
            // retried or repeated update), whatever its status. Say "Updated" only for a fresh change.
            bool freshChange = order.Status == "NotStarted" && order.Version == submitted.Version + 1;
            output.AppendLine(freshChange
                ? $"Updated. Order {order.Id} is {order.Status} (version {order.Version})."
                : $"The order already matches this draft; nothing changed. Order {order.Id} is {order.Status} (version {order.Version}).");
            ReportServiceTotal(sent, order, output);
            return;
        }

        ReportError(call, output);
        Remember(call);
        if (call.Error?.CurrentStatus == "NotStarted")
            output.AppendLine("    Run status to load the current version, then update again.");
    }

    /// <summary>DELETE: cancel, which the service allows only while the order is Not Started.</summary>
    private async Task CancelAsync(StringBuilder output)
    {
        if (RequireSubmitted(output) is not { } submitted)
            return;
        var call = await client.CancelAsync(submitted.Id);
        if (!call.GotResponse)
        {
            NoAnswer(call, output);
            return;
        }
        if (call.Succeeded && call.Order is { } order)
        {
            Submitted = submitted with { Status = order.Status, Version = order.Version };
            output.AppendLine($"Cancelled. Order {order.Id} will not be made.");
            return;
        }

        ReportError(call, output);
        Remember(call);
    }

    private SubmittedOrder? RequireSubmitted(StringBuilder output)
    {
        if (Submitted is null)
            output.AppendLine("  ! Nothing submitted yet. Use submit first.");
        return Submitted;
    }

    /// <summary>A refusal carries the order's current status; keep it so the builder is not stale.</summary>
    private void Remember(ServiceCall call)
    {
        if (Submitted is { } submitted && call.Error?.CurrentStatus is { } status)
            Submitted = submitted with { Status = status };
    }

    private static void NoAnswer(ServiceCall call, StringBuilder output) =>
        output.AppendLine($"  ! No answer from the service after {call.Attempts} attempts ({call.LastFailure}). Try again.");

    /// <summary>Shows the total the service will charge and flags any difference from the local total.</summary>
    private void ReportServiceTotal(OrderDraft sent, ServiceOrder order, StringBuilder output)
    {
        long local = PriceCalculator.Calculate(menu, sent).TotalCents;
        output.AppendLine($"Service total: {Money.Format(order.Price.TotalCents)}");
        if (order.Price.TotalCents != local)
            output.AppendLine($"  ! MISMATCH: the service total {Money.Format(order.Price.TotalCents)} differs from the local total {Money.Format(local)}. The service total is what you will be charged.");
    }

    private static void ReportError(ServiceCall call, StringBuilder output)
    {
        output.AppendLine($"  ! The service refused the request ({(int)call.StatusCode!} {call.StatusCode}): {call.Error?.Message}");
        foreach (string error in call.Error?.Errors ?? [])
            output.AppendLine($"    {error}");
    }

    private static bool SameOrder(OrderDraft a, OrderDraft b) =>
        System.Text.Json.JsonSerializer.Serialize(OrderServiceClient.Body(a)) ==
        System.Text.Json.JsonSerializer.Serialize(OrderServiceClient.Body(b));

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

public sealed record PendingSubmission(string Key, OrderDraft Order);

public sealed record SubmittedOrder(string Id, string Status, long Version);
