namespace Pizza.Pricing;

/// <summary>One line item: a size, a whole quantity and zero or more toppings by name.</summary>
public sealed record OrderLine(string Size, int Quantity, IReadOnlyList<string> Toppings);

public enum TipKind { Dollars, Percent }

/// <summary>
/// A tip is dollars or a percent, never both and never neither. The type makes that
/// structural. <see cref="Amount"/> is cents for Dollars and basis points for Percent.
/// </summary>
public sealed record Tip(TipKind Kind, long Amount)
{
    public static Tip None { get; } = new(TipKind.Dollars, 0);
    public static Tip Dollars(long cents) => new(TipKind.Dollars, cents);
    public static Tip Percent(long basisPoints) => new(TipKind.Percent, basisPoints);
}

/// <summary>
/// The full state of an order before pricing. Both the builder and the service price
/// this same shape with the same function.
/// </summary>
public sealed record OrderDraft(IReadOnlyList<OrderLine> Lines, IReadOnlyList<string> PromoCodes, Tip Tip)
{
    public static OrderDraft Empty { get; } = new([], [], Tip.None);
}
