using Pizza.Builder;
using Pizza.Pricing;
using Pizza.Tests.Service;

namespace Pizza.Tests.Builder;

/// <summary>
/// The builder against the real service. The network loses the service's first response
/// (the order was created, but the builder never hears so), and the builder's retry with
/// the same key must get the same order back, not a second one.
/// </summary>
public class BuilderAgainstServiceTests(ServiceFactory factory) : IClassFixture<ServiceFactory>
{
    private sealed class LoseFirstResponse : DelegatingHandler
    {
        public List<string?> Keys { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Keys.Add(request.Headers.TryGetValues(OrderServiceClient.IdempotencyKeyHeader, out var v) ? v.Single() : null);
            var response = await base.SendAsync(request, cancellationToken); // the service does the work
            if (Keys.Count == 1)
                throw new TaskCanceledException("simulated timeout after the service answered");
            return response;
        }
    }

    [Fact]
    public async Task LostResponse_RetryWithTheSameKey_YieldsOneOrder_WithTheSameTotal()
    {
        var network = new LoseFirstResponse();
        var http = factory.CreateDefaultClient(new Uri("http://localhost/"), network);
        var session = new BuilderSession(Menu.Default, new OrderServiceClient(http, new RetryPolicy(4, TimeSpan.Zero)));
        await session.ExecuteAsync("add 2 large pepperoni, bacon");
        await session.ExecuteAsync("promo ILOVEPIZZA");
        await session.ExecuteAsync("tip 15%");

        string output = await session.ExecuteAsync("submit");

        Assert.Equal(2, network.Keys.Count);
        Assert.Single(network.Keys.Distinct());
        Assert.Equal(1, factory.RowsWithKey(network.Keys[0]!));
        Assert.Contains("Service total: $31.48", output);
        Assert.DoesNotContain("MISMATCH", output);
        Assert.NotNull(session.Submitted);
    }
}
