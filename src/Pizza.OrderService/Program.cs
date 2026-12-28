using Pizza.OrderService.Api;
using Pizza.OrderService.Storage;
using Pizza.Pricing;

var builder = WebApplication.CreateBuilder(args);

// The database lives outside the repository by default (and so outside OneDrive and git):
// %LOCALAPPDATA%\PizzaOrderService\orders.db on Windows, ~/.local/share/... on Linux.
// Override with Database__Path or --Database:Path.
string databasePath = builder.Configuration["Database:Path"] is { Length: > 0 } configured
    ? configured
    : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PizzaOrderService",
        "orders.db");

builder.Services.ConfigureHttpJsonOptions(o => Json.Configure(o.SerializerOptions));
builder.Services.AddSingleton(Menu.Default);
builder.Services.AddSingleton(new OrderStore(databasePath));

var app = builder.Build();

var store = app.Services.GetRequiredService<OrderStore>();
store.Initialize();
app.Logger.LogInformation("Orders database: {Path}", Path.GetFullPath(store.DatabasePath));

app.MapOrderEndpoints();

app.Run();

/// <summary>Visible to the integration tests' WebApplicationFactory.</summary>
public partial class Program;
