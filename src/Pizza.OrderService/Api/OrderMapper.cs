using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Pizza.OrderService.Storage;
using Pizza.Pricing;

namespace Pizza.OrderService.Api;

public static class OrderMapper
{
    /// <summary>
    /// Turns a request into a validated order in canonical form: menu spelling for sizes and
    /// toppings, toppings sorted, promo codes normalized and de-duplicated. Returns the errors
    /// instead when the request is not a valid order.
    /// </summary>
    public static (OrderDraft? Draft, IReadOnlyList<string> Errors) ToDraft(Menu menu, OrderRequest request)
    {
        var errors = new List<string>();
        var lines = new List<OrderLine>();

        var requestLines = request.Lines ?? [];
        for (int i = 0; i < requestLines.Count; i++)
        {
            var line = requestLines[i];
            if (line.Quantity.ValueKind != JsonValueKind.Number || !line.Quantity.TryGetInt32(out int quantity))
            {
                errors.Add($"Line {i + 1}: quantity must be a whole number of at least 1.");
                continue;
            }
            lines.Add(new OrderLine(line.Size ?? "", quantity, line.Toppings ?? []));
        }

        var tip = Tip.None;
        if (request.Tip is { } tipRequest)
        {
            if (ParseTip(tipRequest, out string tipError) is { } parsed)
                tip = parsed;
            else
                errors.Add(tipError);
        }

        if (errors.Count > 0)
            return (null, errors);

        var draft = new OrderDraft(lines, request.PromoCodes ?? [], tip);
        var ruleErrors = OrderRules.ValidateForSubmit(menu, draft);
        if (ruleErrors.Count > 0)
            return (null, ruleErrors);

        return (Canonical(menu, draft), []);
    }

    private static Tip? ParseTip(TipRequest tip, out string error)
    {
        string? dollars = RawValue(tip.Dollars);
        string? percent = RawValue(tip.Percent);
        error = "";

        if (dollars is not null && percent is not null)
        {
            error = "Give the tip in dollars or as a percent, not both.";
            return null;
        }
        if (dollars is null && percent is null)
        {
            error = "A tip needs either dollars or percent.";
            return null;
        }

        string input = dollars ?? percent + "%";
        return TipInput.TryParse(input, out var parsed, out error) ? parsed : null;
    }

    // A JSON number keeps its exact source text (no double conversion); a string is used as is.
    private static string? RawValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Undefined or JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString() ?? "",
        _ => value.GetRawText(),
    };

    private static OrderDraft Canonical(Menu menu, OrderDraft draft) => new(
        draft.Lines.Select(l => new OrderLine(
            menu.FindSize(l.Size)!.Name,
            l.Quantity,
            l.Toppings.Select(t => menu.FindTopping(t)!.Name).Order(StringComparer.Ordinal).ToList())).ToList(),
        draft.PromoCodes.Select(PromoCode.Normalize).Distinct().Order(StringComparer.Ordinal).ToList(),
        draft.Tip);

    public static string Serialize(OrderDraft draft) => JsonSerializer.Serialize(draft, Json.Options);

    public static OrderDraft Deserialize(string json) => JsonSerializer.Deserialize<OrderDraft>(json, Json.Options)!;

    /// <summary>Two requests are "the same payload" when their canonical orders are identical.</summary>
    public static string Hash(string canonicalJson) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson)));

    public static OrderResponse ToResponse(OrderRecord record)
    {
        var draft = Deserialize(record.BodyJson);
        var price = JsonSerializer.Deserialize<PriceResponse>(record.PriceJson, Json.Options)!;
        return new OrderResponse(
            record.Id,
            record.Status,
            record.Version,
            draft.Lines.Select(l => new LineResponse(l.Size, l.Quantity, l.Toppings)).ToList(),
            draft.PromoCodes,
            draft.Tip.Kind == TipKind.Percent
                ? new TipResponse(null, $"{draft.Tip.Amount / 100}.{draft.Tip.Amount % 100:D2}")
                : new TipResponse(Money.Format(draft.Tip.Amount)[1..], null),
            price);
    }
}
