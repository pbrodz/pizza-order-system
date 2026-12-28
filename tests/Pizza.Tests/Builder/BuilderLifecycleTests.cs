using System.Net;
using Pizza.Builder;
using Pizza.Pricing;
using Pizza.Tests.Service;

namespace Pizza.Tests.Builder;

public class BuilderLifecycleTests(ServiceFactory factory) : IClassFixture<ServiceFactory>
{
    private static async Task<BuilderSession> SubmittedSession(ScriptedHandler network)
    {
        var session = network.NewSession();
        await session.ExecuteAsync("add 1 large pepperoni");
        await session.ExecuteAsync("submit");
        return session;
    }

    [Theory]
    [InlineData("status")]
    [InlineData("update")]
    [InlineData("cancel")]
    public async Task ServiceCommands_BeforeSubmit_SayNothingIsSubmitted(string command)
    {
        var network = new ScriptedHandler();
        string output = await network.NewSession().ExecuteAsync(command);

        Assert.Contains("! Nothing submitted yet. Use submit first.", output);
        Assert.Empty(network.Requests);
    }

    [Fact]
    public async Task Status_RefreshesStatusAndVersion()
    {
        var network = new ScriptedHandler().Created(1380).Order("Started", 2);
        var session = await SubmittedSession(network);

        string output = await session.ExecuteAsync("status");

        Assert.Contains("Order order-1 is Started (version 2). Service total: $13.80", output);
        Assert.Equal(new SubmittedOrder("order-1", "Started", 2), session.Submitted);
    }

    [Fact]
    public async Task Update_SendsTheDraft_WithTheLastVersionInIfMatch()
    {
        var network = new ScriptedHandler().Created(1380).Order("NotStarted", 2, totalCents: 2130);
        var session = await SubmittedSession(network);
        await session.ExecuteAsync("add 1 medium");

        string output = await session.ExecuteAsync("update");

        var put = network.Requests[^1];
        Assert.Equal((HttpMethod.Put, "/orders/order-1", "\"1\""), (put.Method, put.Path, put.IfMatch));
        Assert.Contains("Updated. Order order-1 is NotStarted (version 2).", output);
        Assert.Contains("Service total: $21.30", output);
        Assert.Equal(2, session.Submitted?.Version);
    }

    [Fact]
    public async Task Update_Refused_ShowsTheReason_AndRemembersTheStatus()
    {
        var network = new ScriptedHandler().Created(1380)
            .Conflict("The order can't be changed because it is Started.", "Started", 2);
        var session = await SubmittedSession(network);

        string output = await session.ExecuteAsync("update");

        Assert.Contains("The order can't be changed because it is Started.", output);
        Assert.Equal("Started", session.Submitted?.Status);
    }

    [Fact]
    public async Task Cancel_Refused_AfterStarted_SaysSo()
    {
        var network = new ScriptedHandler().Created(1380)
            .Conflict("The order can't be cancelled because it is Started.", "Started", 2);
        var session = await SubmittedSession(network);

        string output = await session.ExecuteAsync("cancel");

        Assert.Contains("(409 Conflict): The order can't be cancelled because it is Started.", output);
        Assert.Equal("Started", session.Submitted?.Status);
    }

    [Fact]
    public async Task AfterACancel_TheNextSubmitIsANewSubmission_WithANewKey()
    {
        var network = new ScriptedHandler().Created(1380).Order("Cancelled", 2).Created(1380, id: "order-2");
        var session = await SubmittedSession(network);

        Assert.Contains("Cancelled. Order order-1 will not be made.", await session.ExecuteAsync("cancel"));
        await session.ExecuteAsync("submit");

        var posts = network.Requests.Where(r => r.Method == HttpMethod.Post).ToList();
        Assert.Equal(2, posts.Count);
        Assert.NotEqual(posts[0].Key, posts[1].Key);
        Assert.Equal("order-2", session.Submitted?.Id);
    }

    [Fact]
    public async Task FullLifecycle_AgainstTheRealService()
    {
        var http = factory.CreateDefaultClient(new Uri("http://localhost/"));
        var session = new BuilderSession(Menu.Default, new OrderServiceClient(http, new RetryPolicy(4, TimeSpan.Zero)));

        await session.ExecuteAsync("add 2 large pepperoni, bacon");
        await session.ExecuteAsync("promo SAVE5");
        Assert.Contains("Service total: $25.09", await session.ExecuteAsync("submit"));

        await session.ExecuteAsync("promo remove SAVE5");
        await session.ExecuteAsync("promo ILOVEPIZZA");
        await session.ExecuteAsync("tip 15%");
        string updated = await session.ExecuteAsync("update");
        Assert.Contains("Service total: $31.48", updated);
        Assert.DoesNotContain("MISMATCH", updated);

        var kitchen = await http.PostAsync($"/kitchen/orders/{session.Submitted!.Id}/advance", null);
        Assert.Equal(HttpStatusCode.OK, kitchen.StatusCode);

        Assert.Contains("is Started (version 3)", await session.ExecuteAsync("status"));
        Assert.Contains("The order can't be cancelled because it is Started.", await session.ExecuteAsync("cancel"));
        Assert.Contains("The order already matches this draft; nothing changed.", await session.ExecuteAsync("update"));
        await session.ExecuteAsync("tip 0");
        Assert.Contains("The order can't be changed because it is Started.", await session.ExecuteAsync("update"));
    }

    [Fact]
    public async Task Update_WhenTheOrderAlreadyMatches_SaysNothingChanged()
    {
        // The service's 200 for a matching order after the kitchen started (version moved on).
        var network = new ScriptedHandler().Created(1380).Order("Started", 3);
        var session = await SubmittedSession(network);

        string output = await session.ExecuteAsync("update");

        Assert.Contains("The order already matches this draft; nothing changed. Order order-1 is Started (version 3).", output);
        Assert.DoesNotContain("Updated.", output);
    }
}
