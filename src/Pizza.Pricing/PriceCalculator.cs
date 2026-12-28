namespace Pizza.Pricing;

public sealed record PriceBreakdown(
    long SubtotalCents,
    long DiscountCents,
    long TaxCents,
    long TipCents,
    long TotalCents,
    IReadOnlyList<string> AppliedPromos,
    IReadOnlyList<string> Messages);

public sealed class OrderValidationException(IReadOnlyList<string> errors)
    : Exception(string.Join(" ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// The one pricing function. The builder calls it after every command and the service calls
/// it on every submit and update, so the total the customer sees is the total charged.
/// </summary>
public static class PriceCalculator
{
    public static PriceBreakdown Calculate(Menu menu, OrderDraft draft)
    {
        var errors = OrderRules.Validate(menu, draft);
        if (errors.Count > 0)
            throw new OrderValidationException(errors);

        // 1. Subtotal: each pizza is its base price plus its toppings, times quantity.
        long subtotal = draft.Lines.Sum(line => LineTotalCents(menu, line));

        // 2. Promo discount. Eligibility is re-checked on every calculation. An ineligible
        //    code stays on the order, gives $0 and explains why.
        var context = new PromoContext(subtotal, draft);
        long discount = 0;
        var applied = new List<string>();
        var messages = new List<string>();
        foreach (var promo in draft.PromoCodes.Select(PromoCode.Normalize).Distinct().Select(c => menu.FindPromo(c)!))
        {
            if (promo.Eligibility.IsEligible(context))
            {
                discount += promo.Discount.DiscountCents(context);
                applied.Add(promo.Code);
            }
            else
            {
                messages.Add(promo.IneligibleMessage);
            }
        }
        discount = Math.Min(discount, subtotal);

        // 3. Tax on the discounted amount.
        long taxable = subtotal - discount;
        long tax = Money.ApplyRate(taxable, menu.TaxRateBasisPoints);

        // 4. Tip, not taxed. A percent tip is a share of the bill after discount and tax.
        long bill = taxable + tax;
        long tip = draft.Tip.Kind == TipKind.Percent
            ? Money.ApplyRate(bill, draft.Tip.Amount)
            : draft.Tip.Amount;

        return new PriceBreakdown(subtotal, discount, tax, tip, bill + tip, applied, messages);
    }

    /// <summary>One line's price: (base + toppings) times quantity. Assumes a validated line.</summary>
    public static long LineTotalCents(Menu menu, OrderLine line)
    {
        var size = menu.FindSize(line.Size)!;
        long each = size.BasePriceCents +
                    line.Toppings.Sum(t => menu.ToppingPriceCents(size, menu.FindTopping(t)!));
        return each * line.Quantity;
    }
}
