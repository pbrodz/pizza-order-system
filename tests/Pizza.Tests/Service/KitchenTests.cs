using System.Net;
using Pizza.OrderService.Storage;
using Xunit.Abstractions;

namespace Pizza.Tests.Service;

public class KitchenTests(ServiceFactory factory, ITestOutputHelper output) : IClassFixture<ServiceFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Advance_MovesOneStepAtATime_ThenStopsAtDelivered()
    {
        var order = await _client.CreateAsync();
        OrderStatus[] expected = [OrderStatus.Started, OrderStatus.ReadyForPickup, OrderStatus.Delivered];

        foreach (var status in expected)
        {
            var response = await _client.AdvanceAsync(order.Id);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(status, (await response.ReadOrderAsync()).Status);
        }

        var past = await _client.AdvanceAsync(order.Id);
        Assert.Equal(HttpStatusCode.Conflict, past.StatusCode);
        Assert.Equal(OrderStatus.Delivered, (await past.ReadErrorAsync()).CurrentStatus);
    }

    [Fact]
    public async Task Advance_SkipsACancelledOrder()
    {
        var order = await _client.CreateAsync();
        await _client.CancelAsync(order.Id);

        var response = await _client.AdvanceAsync(order.Id);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("The order was cancelled, so the kitchen skipped it.", (await response.ReadErrorAsync()).Message);
        Assert.Equal(OrderStatus.Cancelled, (await (await _client.GetAsync($"/orders/{order.Id}")).ReadOrderAsync()).Status);
    }

    [Fact]
    public async Task Advance_UnknownOrder_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.AdvanceAsync("nope")).StatusCode);
    }

    // ---- Invariant 5: update and cancel are refused once the kitchen has started ----

    [Theory]
    [InlineData(1, OrderStatus.Started)]
    [InlineData(2, OrderStatus.ReadyForPickup)]
    [InlineData(3, OrderStatus.Delivered)]
    public async Task UpdateAndCancel_AfterStarted_Are409_WithTheCurrentStatus(int steps, OrderStatus status)
    {
        var order = await _client.CreateAsync();
        long version = order.Version;
        for (int i = 0; i < steps; i++)
            version = (await (await _client.AdvanceAsync(order.Id)).ReadOrderAsync()).Version;

        // Use the current version so the only reason to refuse is the status.
        var update = await _client.UpdateAsync(order.Id, OrderApi.LargePepperoniBacon(3), $"\"{version}\"");
        var cancel = await _client.CancelAsync(order.Id);

        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
        Assert.Equal(status, (await update.ReadErrorAsync()).CurrentStatus);
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
        Assert.Equal(status, (await cancel.ReadErrorAsync()).CurrentStatus);
        Assert.Equal(status, (await (await _client.GetAsync($"/orders/{order.Id}")).ReadOrderAsync()).Status);
    }

    // ---- Invariant 4: cancel versus kitchen start, under concurrency ----

    [Fact]
    public async Task CancelVersusKitchenStart_ExactlyOneWins_AndWhatTheCustomerIsToldIsTrue()
    {
        const int races = 200;
        var orders = await Task.WhenAll(Enumerable.Range(0, races).Select(_ => _client.CreateAsync()));

        // Every race starts at once: 400 requests contending for the same database.
        var gate = new StartGate();
        var pending = orders.Select(order => (
            order.Id,
            Cancel: gate.Queue(() => _client.CancelAsync(order.Id)),
            Kitchen: gate.Queue(() => _client.AdvanceAsync(order.Id)))).ToList();
        gate.Open();
        var results = new List<(string Id, HttpResponseMessage Cancel, HttpResponseMessage Kitchen)>();
        foreach (var race in pending)
            results.Add((race.Id, await race.Cancel, await race.Kitchen));

        int cancelWins = 0, kitchenWins = 0;
        foreach (var (id, cancel, kitchen) in results)
        {
            bool cancelConfirmed = cancel.StatusCode == HttpStatusCode.OK;
            bool kitchenStarted = kitchen.StatusCode == HttpStatusCode.OK;
            var final = (await (await _client.GetAsync($"/orders/{id}")).ReadOrderAsync()).Status;

            Assert.True(cancelConfirmed ^ kitchenStarted, $"Order {id}: cancel {cancel.StatusCode}, kitchen {kitchen.StatusCode}");
            if (cancelConfirmed)
            {
                cancelWins++;
                Assert.Equal(OrderStatus.Cancelled, final);  // a confirmed cancel: the kitchen never started it
                Assert.Equal(HttpStatusCode.Conflict, kitchen.StatusCode);
            }
            else
            {
                kitchenWins++;
                Assert.Equal(OrderStatus.Started, final);    // a refused cancel: it has started
                Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
                Assert.Equal(OrderStatus.Started, (await cancel.ReadErrorAsync()).CurrentStatus);
            }
        }

        output.WriteLine($"{races} races: cancel won {cancelWins}, kitchen won {kitchenWins}.");
        Assert.Equal(races, cancelWins + kitchenWins);
    }

    [Fact]
    public async Task UpdateVersusKitchenStart_ExactlyOneWins()
    {
        const int races = 100;
        var orders = await Task.WhenAll(Enumerable.Range(0, races).Select(_ => _client.CreateAsync()));

        var gate = new StartGate();
        var pending = orders.Select(order => (
            order.Id,
            Update: gate.Queue(() => _client.UpdateAsync(order.Id, OrderApi.LargePepperoniBacon(5), "\"1\"")),
            Kitchen: gate.Queue(() => _client.AdvanceAsync(order.Id)))).ToList();
        gate.Open();
        var results = new List<(string Id, HttpResponseMessage Update, HttpResponseMessage Kitchen)>();
        foreach (var race in pending)
            results.Add((race.Id, await race.Update, await race.Kitchen));

        foreach (var (id, update, kitchen) in results)
        {
            var final = await (await _client.GetAsync($"/orders/{id}")).ReadOrderAsync();
            if (update.StatusCode == HttpStatusCode.OK)
            {
                // The update won; the kitchen then started the updated order (both succeed, in that order).
                Assert.Equal(5, final.Lines[0].Quantity);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
                Assert.Equal(2, final.Lines[0].Quantity); // the kitchen started the original order
            }
            Assert.Equal(HttpStatusCode.OK, kitchen.StatusCode);
            Assert.Equal(OrderStatus.Started, final.Status);
        }
    }
}
