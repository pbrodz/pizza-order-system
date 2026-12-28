namespace Pizza.Pricing;

/// <summary>Turns what a customer types ("5", "$4.50", "15%") into a <see cref="Tip"/>.</summary>
public static class TipInput
{
    public static bool TryParse(string text, out Tip tip, out string error)
    {
        tip = Tip.None;
        error = "";
        string input = text.Trim();

        if (input.StartsWith('-'))
        {
            error = "A tip can't be negative.";
            return false;
        }

        if (input.EndsWith('%'))
        {
            if (Money.ParseBasisPoints(input[..^1]) is not { } basisPoints)
            {
                error = $"'{input}' isn't a valid percent. Enter a number with up to two decimal places, for example 15%.";
                return false;
            }
            tip = Tip.Percent(basisPoints);
        }
        else
        {
            if (Money.ParseCents(input) is not { } cents)
            {
                string unsigned = input.TrimStart('$');
                error = unsigned.Contains('.') && unsigned.Split('.')[^1].Length > 2 && unsigned.Replace(".", "").All(char.IsAsciiDigit)
                    ? "A dollar tip can have at most two decimal places."
                    : $"'{input}' isn't a number. Enter dollars, for example 5.00, or a percent, for example 15%.";
                return false;
            }
            tip = Tip.Dollars(cents);
        }

        if (OrderRules.CheckTip(tip, orderIsEmpty: false) is { } rangeError)
        {
            error = rangeError;
            tip = Tip.None;
            return false;
        }
        return true;
    }
}
