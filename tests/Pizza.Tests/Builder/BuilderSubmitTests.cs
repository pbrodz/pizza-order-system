using System.Net;

namespace Pizza.Tests.Builder;

/// <summary>
/// The Idempotency-Key is made once when a submission starts and reused on every retry
/// until a definitive response arrives.
/// </summary>
public class BuilderSubmitTests
{
    private const long GoldenTotal = 1380; // 1 Large pepperoni

    private static async Task AddGoldenOrder(Pizza.Builder.BuilderSession session) =>
        await session.ExecuteAsync("add 1 large pepperoni");

    [Fact]
    public async Task Timeouts_AreRetried_WithTheSameKey_AndTheSameBody()
    {
        var network = new ScriptedHandler().Timeout(2).Created(GoldenTotal);
        var session = network.NewSession();
        await AddGoldenOrder(session);

        string output = await session.ExecuteAsync("submit");

        Assert.Equal(3, network.Requests.Count);
        Assert.False(string.IsNullOrEmpty(network.Requests[0].Key));
        Assert.Single(network.Requests.Select(r => r.Key).Distinct());
        Assert.Single(network.Requests.Select(r => r.Body).Distinct());
        Assert.Contains("Submitted. Order order-1 is NotStarted (version 1).", output);
        Assert.Null(session.Pending);
    }

    [Fact]
    public async Task NoAnswerAtAll_KeepsTheKey_AndTheNextSubmitReusesIt()
    {
        var network = new ScriptedHandler().Timeout(4).Created(GoldenTotal);
        var session = network.NewSession();
        await AddGoldenOrder(session);

        string first = await session.ExecuteAsync("submit");
        Assert.Contains("No answer from the service after 4 attempts", first);
        Assert.NotNull(session.Pending);

        string second = await session.ExecuteAsync("submit");

        Assert.Contains("Retrying your earlier submission with the same key", second);
        Assert.Equal(5, network.Requests.Count);
        Assert.Single(network.Requests.Select(r => r.Key).Distinct());
        Assert.Null(session.Pending);
        Assert.Equal("order-1", session.Submitted?.Id);
    }

    [Fact]
    public async Task EditsAfterAnUnansweredSubmit_AreNotSent_WithTheOldKey()
    {
        var network = new ScriptedHandler().Timeout(4).Created(GoldenTotal);
        var session = network.NewSession();
        await AddGoldenOrder(session);
        await session.ExecuteAsync("submit");

        await session.ExecuteAsync("add 1 small");
        string retry = await session.ExecuteAsync("submit");

        Assert.Contains("Your edits since then are not included", retry);
        Assert.Equal(network.Requests[0].Body, network.Requests[^1].Body);
        Assert.Equal(network.Requests[0].Key, network.Requests[^1].Key);
    }

    [Fact]
    public async Task ServerError_IsNotRetriedAutomatically_ButKeepsTheKey()
    {
        var network = new ScriptedHandler()
            .Respond(HttpStatusCode.InternalServerError, """{"message":"boom"}""")
            .Created(GoldenTotal);
        var session = network.NewSession();
        await AddGoldenOrder(session);

        string first = await session.ExecuteAsync("submit");
        Assert.Single(network.Requests); // a response arrived, so no automatic retry
        Assert.Contains("may or may not have been placed", first);

        await session.ExecuteAsync("submit");
        Assert.Equal(network.Requests[0].Key, network.Requests[1].Key);
    }

    [Fact]
    public async Task ARefusal_SettlesTheSubmission_SoTheNextSubmitGetsANewKey()
    {
        var network = new ScriptedHandler()
            .Respond(HttpStatusCode.UnprocessableEntity, """{"message":"The order is not valid.","errors":["something"]}""")
            .Created(GoldenTotal);
        var session = network.NewSession();
        await AddGoldenOrder(session);

        string refused = await session.ExecuteAsync("submit");
        Assert.Contains("The service refused the request (422", refused);
        Assert.Null(session.Pending);

        await session.ExecuteAsync("submit");
        Assert.NotEqual(network.Requests[0].Key, network.Requests[1].Key);
    }

    [Fact]
    public async Task SeparateSessions_UseDifferentKeys()
    {
        var a = new ScriptedHandler().Created(GoldenTotal);
        var b = new ScriptedHandler().Created(GoldenTotal);
        var first = a.NewSession();
        var second = b.NewSession();
        await AddGoldenOrder(first);
        await AddGoldenOrder(second);

        await first.ExecuteAsync("submit");
        await second.ExecuteAsync("submit");

        Assert.NotEqual(a.Requests[0].Key, b.Requests[0].Key);
    }

    [Fact]
    public async Task SubmitAgain_AfterSuccess_IsRefusedLocally()
    {
        var network = new ScriptedHandler().Created(GoldenTotal);
        var session = network.NewSession();
        await AddGoldenOrder(session);
        await session.ExecuteAsync("submit");

        string again = await session.ExecuteAsync("submit");

        Assert.Contains("Already submitted as order order-1", again);
        Assert.Single(network.Requests);
    }

    [Fact]
    public async Task InvalidOrder_IsNotSent()
    {
        var network = new ScriptedHandler();
        var session = network.NewSession();

        string output = await session.ExecuteAsync("submit");

        Assert.Contains("! An order needs at least one pizza.", output);
        Assert.Empty(network.Requests);
        Assert.Null(session.Pending);
    }

    // ---- Service total versus local total ----

    [Fact]
    public async Task MatchingServiceTotal_IsShown_WithoutAFlag()
    {
        var network = new ScriptedHandler().Created(GoldenTotal);
        var session = network.NewSession();
        await AddGoldenOrder(session);

        string output = await session.ExecuteAsync("submit");

        Assert.Contains("Service total: $13.80", output);
        Assert.DoesNotContain("MISMATCH", output);
    }

    [Fact]
    public async Task DifferentServiceTotal_IsFlagged()
    {
        var network = new ScriptedHandler().Created(totalCents: 1400);
        var session = network.NewSession();
        await AddGoldenOrder(session);

        string output = await session.ExecuteAsync("submit");

        Assert.Contains("! MISMATCH: the service total $14.00 differs from the local total $13.80.", output);
    }
}
