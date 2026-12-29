using System.Text.RegularExpressions;

namespace Pizza.Pricing;

/// <summary>
/// Money is always a whole number of cents in a <see cref="long"/>. Rates are basis points
/// (1% = 100 bp, 6.5% = 650 bp), so every calculation is integer arithmetic.
/// </summary>
public static partial class Money
{
    public const int BasisPointsPerWhole = 10_000;

    /// <summary>
    /// cents * basisPoints / 10000, rounded half away from zero. This is the only place a
    /// fraction of a cent can arise, and it is used for promo discounts, tax and percentage tips.
    /// </summary>
    public static long ApplyRate(long cents, long basisPoints)
    {
        long product = checked(cents * basisPoints);
        long quotient = product / BasisPointsPerWhole;
        long remainder = product % BasisPointsPerWhole;
        if (Math.Abs(remainder) * 2 >= BasisPointsPerWhole)
            quotient += Math.Sign(product);
        return quotient;
    }

    public static string Format(long cents) =>
        cents < 0 ? "-" + Format(-cents) : $"${cents / 100}.{cents % 100:D2}";

    /// <summary>Basis points as a percent with only the decimals it needs: 1000 is "10%", 650 is "6.5%".</summary>
    public static string FormatPercent(long basisPoints) =>
        basisPoints % 100 == 0 ? $"{basisPoints / 100}%"
        : basisPoints % 10 == 0 ? $"{basisPoints / 100}.{basisPoints % 100 / 10}%"
        : $"{basisPoints / 100}.{basisPoints % 100:D2}%";

    /// <summary>
    /// Parses "4", "4.5", "4.50" or "$4.50" into cents without going through floating point.
    /// Returns null for anything else (negative, non-number, more than two decimal places).
    /// </summary>
    public static long? ParseCents(string text) => ParseScaled(text.Trim().TrimStart('$'));

    /// <summary>Parses "15" or "15.25" (percent, up to two decimals) into basis points.</summary>
    public static long? ParseBasisPoints(string text) => ParseScaled(text.Trim());

    // Digits with up to two decimal places, scaled by 100. 4.5 -> 450.
    private static long? ParseScaled(string text)
    {
        var match = ScaledNumber().Match(text);
        if (!match.Success) return null;
        string whole = match.Groups["whole"].Value;
        string fraction = match.Groups["fraction"].Value.PadRight(2, '0');
        if (whole.Length > 12) return null; // guards against overflow; far above any cap
        return long.Parse(whole) * 100 + long.Parse(fraction);
    }

    [GeneratedRegex(@"^(?<whole>\d+)(\.(?<fraction>\d{1,2}))?$")]
    private static partial Regex ScaledNumber();
}
