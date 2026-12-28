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

public interface IDiscountRule
{
    /// <summary>Discount in cents, given the subtotal before any discount.</summary>
    long DiscountCents(long subtotalCents);
}

/// <summary>A percentage off the pre-tax subtotal, rounded half-up.</summary>
public sealed record PercentOff(int BasisPoints) : IDiscountRule
{
    public long DiscountCents(long subtotalCents) => Money.ApplyRate(subtotalCents, BasisPoints);
}

/// <summary>A fixed amount off, never more than the subtotal.</summary>
public sealed record AmountOff(long Cents) : IDiscountRule
{
    public long DiscountCents(long subtotalCents) => Math.Min(Cents, subtotalCents);
}

public interface IEligibilityRule
{
    bool IsEligible(long subtotalCents);

    /// <summary>Completes the sentence "CODE needs ...".</summary>
    string Requirement { get; }
}

public sealed record AlwaysEligible : IEligibilityRule
{
    public bool IsEligible(long subtotalCents) => true;
    public string Requirement => "nothing";
}

/// <summary>Strictly over the threshold, tested on the subtotal before any discount.</summary>
public sealed record SubtotalOver(long Cents) : IEligibilityRule
{
    public bool IsEligible(long subtotalCents) => subtotalCents > Cents;
    public string Requirement => $"an order over {Money.Format(Cents)}";
}

public static class PromoCode
{
    /// <summary>Codes are case-insensitive and trimmed.</summary>
    public static string Normalize(string code) => code.Trim().ToUpperInvariant();
}
