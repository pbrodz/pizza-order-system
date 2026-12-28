using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Pizza.Pricing;

namespace Pizza.Builder;

/// <summary>How many times to try a request that gets no response, and how long to wait between tries.</summary>
public sealed record RetryPolicy(int MaxAttempts, TimeSpan FirstDelay)
{
    public static RetryPolicy Default { get; } = new(MaxAttempts: 4, FirstDelay: TimeSpan.FromMilliseconds(500));

    /// <summary>Delay before attempt 2, 3, 4...: FirstDelay, then doubling.</summary>
    public TimeSpan DelayBefore(int attempt) => FirstDelay * Math.Pow(2, attempt - 2);
}

public sealed record ServiceOrder(string Id, string Status, long Version, ServicePrice Price);

public sealed record ServicePrice(long SubtotalCents, long DiscountCents, long TaxCents, long TipCents, long TotalCents);

public sealed record ServiceError(string Message, List<string>? Errors, string? CurrentStatus, long? CurrentVersion);

/// <summary>
/// The result of one call, after any retries. <see cref="StatusCode"/> is null when no response
/// ever arrived, in which case the request may or may not have reached the service.
/// </summary>
public sealed record ServiceCall(HttpStatusCode? StatusCode, ServiceOrder? Order, ServiceError? Error, int Attempts, string? LastFailure)
{
    public bool GotResponse => StatusCode is not null;
    public bool Succeeded => StatusCode is { } code && (int)code is >= 200 and < 300;
}

/// <summary>
/// Talks to the order service. A request that gets no response (timeout or connection
/// failure) is retried. Any HTTP response, success or error, ends the retries.
/// </summary>
public sealed class OrderServiceClient(HttpClient http, RetryPolicy retry)
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// POST /orders. The caller makes the key once per submission; every retry here sends the
    /// same key and the same body, so the service creates at most one order.
    /// </summary>
    public Task<ServiceCall> SubmitAsync(OrderDraft draft, string idempotencyKey) => SendAsync(() =>
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "orders") { Content = JsonContent.Create(Body(draft)) };
        request.Headers.Add(IdempotencyKeyHeader, idempotencyKey);
        return request;
    });

    public Task<ServiceCall> GetAsync(string id) =>
        SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"orders/{id}"));

    public Task<ServiceCall> UpdateAsync(string id, OrderDraft draft, long version) => SendAsync(() =>
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"orders/{id}") { Content = JsonContent.Create(Body(draft)) };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{version}\"");
        return request;
    });

    public Task<ServiceCall> CancelAsync(string id) =>
        SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, $"orders/{id}"));

    /// <summary>The request body. Money goes as strings so it never passes through a double.</summary>
    public static object Body(OrderDraft draft) => new
    {
        lines = draft.Lines.Select(l => new { size = l.Size, quantity = l.Quantity, toppings = l.Toppings }),
        promoCodes = draft.PromoCodes,
        tip = draft.Tip.Kind == TipKind.Percent
            ? (object)new { percent = $"{draft.Tip.Amount / 100}.{draft.Tip.Amount % 100:D2}" }
            : new { dollars = Money.Format(draft.Tip.Amount)[1..] },
    };

    private async Task<ServiceCall> SendAsync(Func<HttpRequestMessage> makeRequest)
    {
        string? lastFailure = null;
        for (int attempt = 1; attempt <= retry.MaxAttempts; attempt++)
        {
            if (attempt > 1)
                await Task.Delay(retry.DelayBefore(attempt));
            try
            {
                using var request = makeRequest(); // a request message can be sent only once
                using var response = await http.SendAsync(request);
                return await ReadAsync(response, attempt);
            }
            catch (TaskCanceledException)
            {
                lastFailure = $"no response within {http.Timeout.TotalSeconds:0.#} seconds";
            }
            catch (HttpRequestException e)
            {
                lastFailure = e.Message;
            }
        }
        return new ServiceCall(null, null, null, retry.MaxAttempts, lastFailure);
    }

    private static async Task<ServiceCall> ReadAsync(HttpResponseMessage response, int attempt)
    {
        string body = await response.Content.ReadAsStringAsync();
        ServiceOrder? order = null;
        ServiceError? error = null;
        try
        {
            if (response.IsSuccessStatusCode)
                order = JsonSerializer.Deserialize<ServiceOrder>(body, JsonOptions);
            else if (body.Length > 0)
                error = JsonSerializer.Deserialize<ServiceError>(body, JsonOptions);
        }
        catch (JsonException)
        {
            error = new ServiceError($"Unreadable response from the service: {body}", null, null, null);
        }
        return new ServiceCall(response.StatusCode, order, error, attempt, null);
    }
}
