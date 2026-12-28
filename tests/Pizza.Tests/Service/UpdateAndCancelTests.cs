using System.Net;
using Pizza.OrderService.Storage;

namespace Pizza.Tests.Service;

public class UpdateAndCancelTests(ServiceFactory factory) : IClassFixture<ServiceFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    // ---- Update ----

    [Fact]
    public async Task Update_WithCurrentVersion_ReplacesTheOrder_RepricesIt_AndBumpsTheVersion()
    {
        var created = await _client.CreateAsync(OrderApi.LargePepperoniBacon(1));

        var response = await _client.UpdateAsync(created.Id, OrderApi.LargePepperoniBacon(2, "SAVE5"), "\"1\"");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("\"2\"", response.Headers.ETag?.Tag);
        var updated = await response.ReadOrderAsync();
        Assert.Equal(2, updated.Version);
        Assert.Equal(2, updated.Lines[0].Quantity);
        Assert.Equal(2509, updated.Price.TotalCents); // golden case 5, recomputed by the service
    }

    [Fact]
    public async Task Update_AcceptsAnUnquotedVersion()
    {
        var created = await _client.CreateAsync();
        var response = await _client.UpdateAsync(created.Id, OrderApi.LargePepperoniBacon(3), "1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Update_WithoutIfMatch_Is428()
    {
        var created = await _client.CreateAsync();
        var response = await _client.UpdateAsync(created.Id, OrderApi.LargePepperoniBacon(3), ifMatch: null);
        Assert.Equal(HttpStatusCode.PreconditionRequired, response.StatusCode);
    }

    [Fact]
    public async Task Update_WithStaleVersion_Is409_WithTheCurrentVersion()
    {
        var created = await _client.CreateAsync();
        await _client.UpdateAsync(created.Id, OrderApi.LargePepperoniBacon(3), "\"1\"");

        var stale = await _client.UpdateAsync(created.Id, OrderApi.LargePepperoniBacon(4), "\"1\"");

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var error = await stale.ReadErrorAsync();
        Assert.Equal(2, error.CurrentVersion);
        Assert.Equal(OrderStatus.NotStarted, error.CurrentStatus);
    }

    [Fact]
    public async Task ConcurrentUpdates_AtTheSameVersion_ExactlyOneWins()
    {
        var created = await _client.CreateAsync();
        const int attempts = 20;
        using var start = new Barrier(attempts);

        var responses = await Task.WhenAll(Enumerable.Range(1, attempts).Select(quantity => Task.Run(async () =>
        {
            start.SignalAndWait();
            return await _client.UpdateAsync(created.Id, OrderApi.LargePepperoniBacon(quantity), "\"1\"");
        })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(attempts - 1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var final = await (await _client.GetAsync($"/orders/{created.Id}")).ReadOrderAsync();
        Assert.Equal(2, final.Version);
    }

    [Theory]
    [InlineData("ILOVEPIZZA", "SAVE5")]
    [InlineData("SAVE5", "ILOVEPIZZA")]
    public async Task Update_WithConflictingPromos_Is422(string first, string second)
    {
        var created = await _client.CreateAsync();

        var response = await _client.UpdateAsync(created.Id, OrderApi.LargePepperoniBacon(2, first, second), "\"1\"");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains($"{second} can't be combined with {first}. Remove {first} first.", (await response.ReadErrorAsync()).Errors!);
    }

    [Fact]
    public async Task Update_UnknownOrder_Is404()
    {
        var response = await _client.UpdateAsync("nope", OrderApi.LargePepperoniBacon(), "\"1\"");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Update_AfterCancel_Is409_WithStatusCancelled()
    {
        var created = await _client.CreateAsync();
        var cancelled = await (await _client.CancelAsync(created.Id)).ReadOrderAsync();

        var response = await _client.UpdateAsync(created.Id, OrderApi.LargePepperoniBacon(3), $"\"{cancelled.Version}\"");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(OrderStatus.Cancelled, (await response.ReadErrorAsync()).CurrentStatus);
    }

    // ---- Cancel ----

    [Fact]
    public async Task Cancel_WhileNotStarted_SetsCancelled_AndKeepsTheRow()
    {
        var created = await _client.CreateAsync();

        var response = await _client.CancelAsync(created.Id);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(OrderStatus.Cancelled, (await response.ReadOrderAsync()).Status);
        var stored = await (await _client.GetAsync($"/orders/{created.Id}")).ReadOrderAsync();
        Assert.Equal(OrderStatus.Cancelled, stored.Status);
        Assert.Equal(2, stored.Version);
    }

    [Fact]
    public async Task Cancel_Retried_GetsTheSameAnswer()
    {
        var created = await _client.CreateAsync();

        var first = await _client.CancelAsync(created.Id);
        var retry = await _client.CancelAsync(created.Id);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal((await first.ReadOrderAsync()).Version, (await retry.ReadOrderAsync()).Version);
    }

    [Fact]
    public async Task Cancel_UnknownOrder_Is404()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.CancelAsync("nope")).StatusCode);
    }
}
