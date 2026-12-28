using System.Net;
using Pizza.OrderService.Storage;

namespace Pizza.Tests.Service;

/// <summary>
/// A PUT that succeeded but whose response was lost gets retried with the same If-Match.
/// If the stored order already equals the request, the retry gets 200 with the current order,
/// unless the order is Cancelled. Anything else that loses is still a 409.
/// </summary>
public class UpdateRetryTests(ServiceFactory factory) : IClassFixture<ServiceFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    private static readonly object Change = OrderApi.LargePepperoniBacon(3, "SAVE5");

    private async Task<string> CreateAndUpdateAsync()
    {
        var order = await _client.CreateAsync(OrderApi.LargePepperoniBacon(2));
        var first = await _client.UpdateAsync(order.Id, Change, "\"1\"");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        return order.Id;
    }

    [Fact]
    public async Task Retry_WhileNotStarted_Is200_WithTheCurrentOrder_AndChangesNothing()
    {
        string id = await CreateAndUpdateAsync();

        var retry = await _client.UpdateAsync(id, Change, "\"1\"");

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal("\"2\"", retry.Headers.ETag?.Tag);
        var order = await retry.ReadOrderAsync();
        Assert.Equal(OrderStatus.NotStarted, order.Status);
        Assert.Equal(2, order.Version); // the retry did not write again
        Assert.Equal(3, order.Lines[0].Quantity);
        Assert.Equal(["SAVE5"], order.PromoCodes);
    }

    [Fact]
    public async Task Retry_AfterTheKitchenStarted_Is200_ShowingStarted()
    {
        string id = await CreateAndUpdateAsync();
        await _client.AdvanceAsync(id);

        var retry = await _client.UpdateAsync(id, Change, "\"1\"");

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var order = await retry.ReadOrderAsync();
        Assert.Equal(OrderStatus.Started, order.Status);
        Assert.Equal(3, order.Version);
        Assert.Equal(3, order.Lines[0].Quantity);
    }

    [Fact]
    public async Task Retry_AfterCancel_Is409_EvenThoughTheContentsMatch()
    {
        string id = await CreateAndUpdateAsync();
        await _client.CancelAsync(id);

        var retry = await _client.UpdateAsync(id, Change, "\"1\"");

        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        var error = await retry.ReadErrorAsync();
        Assert.Equal(OrderStatus.Cancelled, error.CurrentStatus);
        Assert.Equal("The order can't be changed because it is Cancelled.", error.Message);
    }

    [Fact]
    public async Task DifferentContents_AtAStaleVersion_IsStill409()
    {
        string id = await CreateAndUpdateAsync();

        var other = await _client.UpdateAsync(id, OrderApi.LargePepperoniBacon(4), "\"1\"");

        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        var error = await other.ReadErrorAsync();
        Assert.Equal(OrderStatus.NotStarted, error.CurrentStatus);
        Assert.Equal(2, error.CurrentVersion);
    }

    [Fact]
    public async Task DifferentContents_AfterTheKitchenStarted_IsStill409()
    {
        string id = await CreateAndUpdateAsync();
        await _client.AdvanceAsync(id);

        var other = await _client.UpdateAsync(id, OrderApi.LargePepperoniBacon(4), "\"3\"");

        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        Assert.Equal(OrderStatus.Started, (await other.ReadErrorAsync()).CurrentStatus);
    }

    [Fact]
    public async Task EquivalentContents_InADifferentSpelling_CountAsTheSame()
    {
        string id = await CreateAndUpdateAsync();

        var retry = await _client.UpdateAsync(id, new
        {
            lines = new[] { new { size = "large", quantity = 3, toppings = new[] { "Bacon", "PEPPERONI" } } },
            promoCodes = new[] { " save5 " },
        }, "\"1\"");

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal(2, (await retry.ReadOrderAsync()).Version);
    }
}
