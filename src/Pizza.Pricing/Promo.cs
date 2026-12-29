namespace Pizza.Pricing;

/// <summary>
/// A promo is data: its code, how it computes a discount, when it is eligible, and which
/// codes it cannot be combined with. The calculator knows no promo by name.
/// </summary>
public sealed record Promo(
    string Code,
    IDiscountRule Discount,
    IEligibilityRule Eligibility,
    IReadOnlyCollection<string> ConflictsWith)
{
    /// <summary>Either side declaring the conflict is enough.</summary>
    public bool ConflictsWithPromo(Promo other) =>
        ConflictsWith.Any(c => PromoCode.Normalize(c) == PromoCode.Normalize(other.Code)) ||
        other.ConflictsWith.Any(c => PromoCode.Normalize(c) == PromoCode.Normalize(Code));

    public string IneligibleMessage => $"{Code} needs {Eligibility.Requirement}.";
}

/// <summary>
/// What a promo rule can see: the subtotal before any discount, and the whole order, so a
/// new rule (for example "3 or more pizzas") needs no change to the calculator.
/// </summary>
public sealed record PromoContext(long SubtotalCents, OrderDraft Order);

public interface IDiscountRule
{
    long DiscountCents(PromoContext context);

    /// <summary>What the customer gets, for menus and help: "10% off the subtotal".</summary>
    string Description { get; }
}

/// <summary>A percentage off the pre-tax subtotal, rounded half-up.</summary>
public sealed record PercentOff(int BasisPoints) : IDiscountRule
{
    public long DiscountCents(PromoContext context) => Money.ApplyRate(context.SubtotalCents, BasisPoints);
    public string Description => $"{Money.FormatPercent(BasisPoints)} off the subtotal";
}

/// <summary>A fixed amount off, never more than the subtotal.</summary>
public sealed record AmountOff(long Cents) : IDiscountRule
{
    public long DiscountCents(PromoContext context) => Math.Min(Cents, context.SubtotalCents);
    public string Description => $"{Money.Format(Cents)} off";
}

public interface IEligibilityRule
{
    bool IsEligible(PromoContext context);

    /// <summary>Completes the sentence "CODE needs ...".</summary>
    string Requirement { get; }
}

public sealed record AlwaysEligible : IEligibilityRule
{
    public bool IsEligible(PromoContext context) => true;
    public string Requirement => "nothing";
}

/// <summary>Strictly over the threshold, tested on the subtotal before any discount.</summary>
public sealed record SubtotalOver(long Cents) : IEligibilityRule
{
    public bool IsEligible(PromoContext context) => context.SubtotalCents > Cents;
    public string Requirement => $"an order over {Money.Format(Cents)}";
}

public static class PromoCode
{
    /// <summary>Codes are case-insensitive and trimmed.</summary>
    public static string Normalize(string code) => code.Trim().ToUpperInvariant();
}
