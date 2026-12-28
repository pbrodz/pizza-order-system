using System.Net;
using System.Text;
using Pizza.Builder;

namespace Pizza.Tests.Builder;

/// <summary>
/// A fake network for the builder's HttpClient. Each request takes the next scripted step:
/// a timeout (no response) or a canned response. Every request is recorded, with its
/// Idempotency-Key and body, so tests can check what was actually sent.
/// </summary>
internal sealed class ScriptedHandler : HttpMessageHandler
{
    private readonly Queue<Func<HttpResponseMessage>> _steps = new();

    public List<(HttpMethod Method, string Path, string? Key, string Body, string? IfMatch)> Requests { get; } = [];

    public ScriptedHandler Timeout(int times = 1)
    {
        for (int i = 0; i < times; i++)
            _steps.Enqueue(() => throw new TaskCanceledException("simulated timeout"));
        return this;
    }

    public ScriptedHandler Respond(HttpStatusCode status, string json)
    {
        _steps.Enqueue(() => new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
        return this;
    }

    public ScriptedHandler Created(long totalCents, string id = "order-1") =>
        Respond(HttpStatusCode.Created,
            $$$"""{"id":"{{{id}}}","status":"NotStarted","version":1,"price":{"subtotalCents":0,"discountCents":0,"taxCents":0,"tipCents":0,"totalCents":{{{totalCents}}}}}""");

    public ScriptedHandler Order(string status, long version, long totalCents = 1380, string id = "order-1") =>
        Respond(HttpStatusCode.OK,
            $$$"""{"id":"{{{id}}}","status":"{{{status}}}","version":{{{version}}},"price":{"subtotalCents":0,"discountCents":0,"taxCents":0,"tipCents":0,"totalCents":{{{totalCents}}}}}""");

    public ScriptedHandler Conflict(string message, string currentStatus, long currentVersion) =>
        Respond(HttpStatusCode.Conflict,
            $$$"""{"message":"{{{message}}}","currentStatus":"{{{currentStatus}}}","currentVersion":{{{currentVersion}}}}""");

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        string? key = request.Headers.TryGetValues(OrderServiceClient.IdempotencyKeyHeader, out var values) ? values.Single() : null;
        string? ifMatch = request.Headers.TryGetValues("If-Match", out var tags) ? tags.Single() : null;
        Requests.Add((request.Method, request.RequestUri!.AbsolutePath, key, body, ifMatch));

        if (_steps.Count == 0)
            throw new InvalidOperationException("The test sent more requests than it scripted.");
        return _steps.Dequeue()();
    }

    public BuilderSession NewSession() =>
        new(Pizza.Pricing.Menu.Default,
            new OrderServiceClient(new HttpClient(this) { BaseAddress = new Uri("http://service/") }, new RetryPolicy(4, TimeSpan.Zero)));
}
