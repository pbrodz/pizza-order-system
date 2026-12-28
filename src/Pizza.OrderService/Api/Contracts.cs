using System.Text.Json;
using Pizza.OrderService.Storage;
using Pizza.Pricing;

namespace Pizza.OrderService.Api;

// ---- Requests ----------------------------------------------------------------------------
// Quantity and tip values arrive as raw JSON so that 1.5, "abc" and 4.505 get a clear 422
// instead of a generic 400, and so money never passes through a floating-point type.
// Any "total" a client sends is not part of the contract and is ignored.

public sealed record OrderRequest(List<LineRequest>? Lines, List<string>? PromoCodes, TipRequest? Tip);

public sealed record LineRequest(string? Size, JsonElement Quantity, List<string>? Toppings);

/// <summary>Exactly one of Dollars or Percent. Each may be a JSON number or a string.</summary>
public sealed record TipRequest(JsonElement Dollars, JsonElement Percent);

// ---- Responses ---------------------------------------------------------------------------

public sealed record OrderResponse(
    string Id,
    OrderStatus Status,
    long Version,
    IReadOnlyList<LineResponse> Lines,
    IReadOnlyList<string> PromoCodes,
    TipResponse Tip,
    PriceResponse Price);

public sealed record LineResponse(string Size, int Quantity, IReadOnlyList<string> Toppings);

public sealed record TipResponse(string? Dollars, string? Percent);

public sealed record PriceResponse(
    long SubtotalCents,
    long DiscountCents,
    long TaxCents,
    long TipCents,
    long TotalCents,
    string Total,
    IReadOnlyList<string> AppliedPromos,
    IReadOnlyList<string> Messages)
{
    public static PriceResponse From(PriceBreakdown price) => new(
        price.SubtotalCents, price.DiscountCents, price.TaxCents, price.TipCents, price.TotalCents,
        Money.Format(price.TotalCents), price.AppliedPromos, price.Messages);
}

public sealed record ApiError(
    string Message,
    IReadOnlyList<string>? Errors = null,
    OrderStatus? CurrentStatus = null,
    long? CurrentVersion = null);
