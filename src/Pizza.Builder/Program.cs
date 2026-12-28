using Pizza.Builder;
using Pizza.Pricing;

BuilderOptions options;
try
{
    options = BuilderOptions.From(args, Environment.GetEnvironmentVariable);
}
catch (ArgumentException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}

using var http = new HttpClient { BaseAddress = options.ServiceUrl, Timeout = options.Timeout };
var menu = Menu.Default;
var session = new BuilderSession(menu, new OrderServiceClient(http, RetryPolicy.Default));

Console.WriteLine($"Order service: {options.ServiceUrl} (timeout {options.Timeout.TotalSeconds:0} s)");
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
return 0;
