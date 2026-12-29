using System.Text;
using Pizza.Pricing;

namespace Pizza.Builder;

public static class Help
{
    public static string Text(Menu menu)
    {
        var text = new StringBuilder();
        text.AppendLine("Commands:");
        text.AppendLine("  add <qty> <size> [topping, ...]          add 2 large pepperoni, extra cheese");
        text.AppendLine("  remove <line>                            remove 1");
        text.AppendLine("  modify <line> <qty> <size> [topping, ...] modify 1 1 medium bacon");
        text.AppendLine("  modify <line> +<topping> -<topping> ...  modify 1 +chicken -bacon");
        text.AppendLine("  tip <dollars> | tip <percent>%           tip 5.00   tip 15%");
        text.AppendLine("  promo <code> | promo remove <code>       promo ILOVEPIZZA");
        text.AppendLine("  menu                                     show sizes, toppings, prices and promo codes");
        text.AppendLine("  describe                                 show the order and its total");
        text.AppendLine("  submit                                   send the order to the restaurant");
        text.AppendLine("  status                                   show the submitted order's status");
        text.AppendLine("  update                                   replace the submitted order with this draft");
        text.AppendLine("  cancel                                   cancel the submitted order");
        text.AppendLine("  help, quit");
        text.AppendLine();
        text.Append(MenuText.Text(menu));
        return text.ToString();
    }
}
