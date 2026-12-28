using System.Net;
using Pizza.OrderService.Storage;
using Pizza.Pricing;
using Pizza.Tests.Pricing;

namespace Pizza.Tests.Service;

public class SubmitTests(ServiceFactory factory) : IClassFixture<ServiceFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Submit_Returns201_WithServiceGeneratedId_StatusTotalAndVersion()
    {
        var response = await _client.SubmitAsync(OrderApi.LargePepperoniBacon(2, "ILOVEPIZZA"), OrderApi.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = await response.ReadOrderAsync();
        Assert.False(string.IsNullOrEmpty(order.Id));
        Assert.Equal($"/orders/{order.Id}", response.Headers.Location?.ToString());
        Assert.Equal(OrderStatus.NotStarted, order.Status);
        Assert.Equal(1, order.Version);
        Assert.Equal(2570 + 167, order.Price.TotalCents); // golden case without the tip
        Assert.Equal("\"1\"", response.Headers.ETag?.Tag);
    }

    [Fact]
    public async Task Submit_WithoutIdempotencyKey_Is400()
    {
        var response = await _client.SubmitAsync(OrderApi.LargePepperoniBacon(), key: null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Idempotency-Key", (await response.ReadErrorAsync()).Message);
    }

    // ---- Invariant 3: retries ----

    [Fact]
    public async Task Retry_WithSameKeyAndPayload_Returns200_AndTheSameOrder()
    {
        string key = OrderApi.NewKey();
        var first = await _client.SubmitAsync(OrderApi.LargePepperoniBacon(), key);
        var retry = await _client.SubmitAsync(OrderApi.LargePepperoniBacon(), key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal((await first.ReadOrderAsync()).Id, (await retry.ReadOrderAsync()).Id);
        Assert.Equal(1, factory.RowsWithKey(key));
    }

    [Fact]
    public async Task Retry_WithEquivalentPayload_IsTheSamePayload()
    {
        string key = OrderApi.NewKey();
        var first = await _client.SubmitAsync(new
        {
            lines = new[] { new { size = "large", quantity = 1, toppings = new[] { "Bacon", "pepperoni" } } },
            promoCodes = new[] { " ilovepizza" },
        }, key);
        var retry = await _client.SubmitAsync(new
        {
            lines = new[] { new { size = "Large", quantity = 1, toppings = new[] { "pepperoni", "bacon" } } },
            promoCodes = new[] { "ILOVEPIZZA" },
        }, key);

        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal((await first.ReadOrderAsync()).Id, (await retry.ReadOrderAsync()).Id);
    }

    [Fact]
    public async Task SameKey_WithDifferentPayload_Is422_AndCreatesNothing()
    {
        string key = OrderApi.NewKey();
        await _client.SubmitAsync(OrderApi.LargePepperoniBacon(quantity: 2), key);
        var reused = await _client.SubmitAsync(OrderApi.LargePepperoniBacon(quantity: 3), key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, reused.StatusCode);
        Assert.Contains("already used for a different order", (await reused.ReadErrorAsync()).Message);
        Assert.Equal(1, factory.RowsWithKey(key));
    }

    [Fact]
    public async Task ConcurrentDuplicateSubmits_CreateExactlyOneOrder()
    {
        string key = OrderApi.NewKey();
        const int attempts = 25;
        using var start = new Barrier(attempts);

        var responses = await Task.WhenAll(Enumerable.Range(0, attempts).Select(_ => Task.Run(async () =>
        {
            start.SignalAndWait();
            return await _client.SubmitAsync(OrderApi.LargePepperoniBacon(), key);
        })));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(attempts - 1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        var ids = await Task.WhenAll(responses.Select(r => r.ReadOrderAsync()));
        Assert.Single(ids.Select(o => o.Id).Distinct());
        Assert.Equal(1, factory.RowsWithKey(key));
    }

    // ---- Pricing on the server ----

    [Fact]
    public async Task ClientTotal_IsIgnored()
    {
        var response = await _client.SubmitAsync(new
        {
            lines = new[] { new { size = "Large", quantity = 1, toppings = new[] { "pepperoni" } } },
            total = 1,
            totalCents = 1,
        }, OrderApi.NewKey());

        Assert.Equal(1380, (await response.ReadOrderAsync()).Price.TotalCents);
    }

    [Theory]
    [InlineData("ILOVEPIZZA", "SAVE5")]
    [InlineData("SAVE5", "ILOVEPIZZA")]
    public async Task ConflictingPromos_Are422(string first, string second)
    {
        var response = await _client.SubmitAsync(OrderApi.LargePepperoniBacon(2, first, second), OrderApi.NewKey());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains($"{second} can't be combined with {first}. Remove {first} first.", (await response.ReadErrorAsync()).Errors!);
    }

    [Fact]
    public async Task IneligiblePromo_IsAccepted_WithNoDiscount_AndAMessage()
    {
        var response = await _client.SubmitAsync(OrderApi.LargePepperoniBacon(1, "save5"), OrderApi.NewKey());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = await response.ReadOrderAsync();
        Assert.Equal(["SAVE5"], order.PromoCodes);
        Assert.Equal(0, order.Price.DiscountCents);
        Assert.Equal(["SAVE5 needs an order over $20.00."], order.Price.Messages);
    }

    [Theory]
    [InlineData("""{"lines":[]}""", "An order needs at least one pizza.")]
    [InlineData("""{"lines":[{"size":"Large","quantity":1.5}]}""", "Line 1: quantity must be a whole number of at least 1.")]
    [InlineData("""{"lines":[{"size":"Large","quantity":21}]}""", "An order can have at most 20 pizzas. This one has 21.")]
    [InlineData("""{"lines":[{"size":"Large","quantity":1}],"tip":{"dollars":5,"percent":10}}""", "Give the tip in dollars or as a percent, not both.")]
    [InlineData("""{"lines":[{"size":"Large","quantity":1}],"tip":{}}""", "A tip needs either dollars or percent.")]
    [InlineData("""{"lines":[{"size":"Large","quantity":1}],"tip":{"dollars":4.505}}""", "A dollar tip can have at most two decimal places.")]
    [InlineData("""{"lines":[{"size":"Large","quantity":1}],"tip":{"percent":101}}""", "A tip can't be more than 100%.")]
    [InlineData("""{"lines":[{"size":"Large","quantity":1}],"promoCodes":["FREEPIZZA"]}""", "'FREEPIZZA' isn't a valid promo code.")]
    public async Task InvalidOrders_Are422_WithAClearMessage(string json, string expectedError)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/orders")
        {
            Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Idempotency-Key", OrderApi.NewKey());

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains(expectedError, (await response.ReadErrorAsync()).Errors!);
    }

    // ---- Invariant 1: the service total equals the builder's total ----

    [Fact]
    public async Task RandomOrders_ServiceTotal_EqualsSharedCalculatorTotal()
    {
        var random = new Random(1228);
        for (int i = 0; i < 100; i++)
        {
            var draft = PricingInvariantTests.RandomOrder(random);
            if (OrderRules.ValidateForSubmit(Menu.Default, draft).Count > 0)
                continue; // e.g. more than 20 pizzas; covered by the 422 tests

            var expected = PriceCalculator.Calculate(Menu.Default, draft);
            var order = await (await _client.SubmitAsync(OrderApi.Body(draft), OrderApi.NewKey())).ReadOrderAsync();

            Assert.Equal(expected.TotalCents, order.Price.TotalCents);
            Assert.Equal(expected.SubtotalCents, order.Price.SubtotalCents);
            Assert.Equal(expected.DiscountCents, order.Price.DiscountCents);
            Assert.Equal(expected.TaxCents, order.Price.TaxCents);
            Assert.Equal(expected.TipCents, order.Price.TipCents);
        }
    }
}
