using Pizza.Builder;
using Pizza.Pricing;

var menu = Menu.Default;
var session = new BuilderSession(menu);

Console.WriteLine(Help.Text(menu));
while (true)
{
    Console.Write("pizza> ");
    string? input = Console.ReadLine();
    if (input is null || input.Trim() is "quit" or "exit")
        break;
    if (input.Trim() == "help")
    {
        Console.WriteLine(Help.Text(menu));
        continue;
    }
    Console.WriteLine(await session.ExecuteAsync(input));
}
