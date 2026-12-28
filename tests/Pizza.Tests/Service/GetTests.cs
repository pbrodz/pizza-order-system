using System.Net;
using Pizza.OrderService.Storage;

namespace Pizza.Tests.Service;

public class GetTests(ServiceFactory factory) : IClassFixture<ServiceFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Get_ReturnsStatusContentsTotalAndVersion()
    {
        var created = await _client.CreateAsync(new
        {
            lines = new[] { new { size = "Large", quantity = 2, toppings = new[] { "pepperoni", "bacon" } } },
            promoCodes = new[] { "ilovepizza" },
            tip = new { percent = 15 },
        });

        var response = await _client.GetAsync($"/orders/{created.Id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("\"1\"", response.Headers.ETag?.Tag);
        var order = await response.ReadOrderAsync();
        Assert.Equal(created.Id, order.Id);
        Assert.Equal(OrderStatus.NotStarted, order.Status);
        Assert.Equal(1, order.Version);
        var line = Assert.Single(order.Lines);
        Assert.Equal(("Large", 2), (line.Size, line.Quantity));
        Assert.Equal(["bacon", "pepperoni"], line.Toppings);
        Assert.Equal(["ILOVEPIZZA"], order.PromoCodes);
        Assert.Equal("15.00", order.Tip.Percent);
        Assert.Equal(3148, order.Price.TotalCents); // golden case 4
        Assert.Equal("$31.48", order.Price.Total);
    }

    [Fact]
    public async Task Get_UnknownId_Is404()
    {
        var response = await _client.GetAsync("/orders/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("No order with ID 'does-not-exist'.", (await response.ReadErrorAsync()).Message);
    }
}
