namespace Pizza.Pricing;

public sealed record Size(string Name, long BasePriceCents);

/// <summary>A topping category prices its toppings as a share of the pizza's base price.</summary>
public sealed record ToppingCategory(string Name, int RateBasisPoints);

public sealed record Topping(string Name, string Category);

/// <summary>
/// The menu is data: sizes, topping categories, toppings, promos and the tax rate.
/// Adding any of them changes only the data passed in here, never the calculator.
/// </summary>
public sealed class Menu
{
    private readonly Dictionary<string, Size> _sizes;
    private readonly Dictionary<string, ToppingCategory> _categories;
    private readonly Dictionary<string, Topping> _toppings;
    private readonly Dictionary<string, Promo> _promos;

    public Menu(
        IEnumerable<Size> sizes,
        IEnumerable<ToppingCategory> categories,
        IEnumerable<Topping> toppings,
        IEnumerable<Promo> promos,
        int taxRateBasisPoints)
    {
        _sizes = sizes.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);
        _categories = categories.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        _toppings = toppings.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);
        _promos = promos.ToDictionary(p => PromoCode.Normalize(p.Code));
        TaxRateBasisPoints = taxRateBasisPoints;

        foreach (var topping in _toppings.Values)
            if (!_categories.ContainsKey(topping.Category))
                throw new ArgumentException($"Topping '{topping.Name}' has unknown category '{topping.Category}'.");
    }

    public int TaxRateBasisPoints { get; }
    public IReadOnlyCollection<Size> Sizes => _sizes.Values;
    public IReadOnlyCollection<ToppingCategory> Categories => _categories.Values;
    public IReadOnlyCollection<Topping> Toppings => _toppings.Values;
    public IReadOnlyCollection<Promo> Promos => _promos.Values;

    public Size? FindSize(string name) => _sizes.GetValueOrDefault(name.Trim());
    public Topping? FindTopping(string name) => _toppings.GetValueOrDefault(name.Trim());
    public Promo? FindPromo(string code) => _promos.GetValueOrDefault(PromoCode.Normalize(code));

    /// <summary>
    /// A topping's price is derived from the size's base price and the category's rate, never
    /// stored. For the default menu every result is whole cents; a future rate that is not
    /// rounds half-up like every other fraction.
    /// </summary>
    public long ToppingPriceCents(Size size, Topping topping) =>
        ToppingPriceCents(size, _categories[topping.Category]);

    /// <summary>The price of any topping in this category on this size.</summary>
    public long ToppingPriceCents(Size size, ToppingCategory category) =>
        Money.ApplyRate(size.BasePriceCents, category.RateBasisPoints);

    public static Menu Default { get; } = DefaultMenu.Create();
}
