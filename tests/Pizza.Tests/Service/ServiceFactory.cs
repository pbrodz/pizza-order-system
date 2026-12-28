using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Pizza.OrderService.Api;
using Pizza.Pricing;

namespace Pizza.Tests.Service;

/// <summary>
/// Runs the real service in memory against its own SQLite file in the temp folder,
/// so tests exercise the real SQL, the real UNIQUE index and real concurrent connections.
/// </summary>
public sealed class ServiceFactory : WebApplicationFactory<Program>
{
    public string DatabasePath { get; } =
        Path.Combine(Path.GetTempPath(), "pizza-order-tests", $"{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("Database:Path", DatabasePath);

    public long Scalar(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = new SqliteConnection($"Data Source={DatabasePath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(command.ExecuteScalar());
    }

    public long RowsWithKey(string key) =>
        Scalar("SELECT COUNT(*) FROM orders WHERE idempotency_key = @k", ("@k", key));

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        foreach (string suffix in new[] { "", "-wal", "-shm" })
            try { File.Delete(DatabasePath + suffix); } catch (IOException) { }
    }
}

internal static class OrderApi
{
    public static string NewKey() => Guid.NewGuid().ToString();

    public static object Body(OrderDraft draft) => new
    {
        lines = draft.Lines.Select(l => new { size = l.Size, quantity = l.Quantity, toppings = l.Toppings }),
        promoCodes = draft.PromoCodes,
        tip = draft.Tip.Kind == TipKind.Percent
            ? (object)new { percent = $"{draft.Tip.Amount / 100}.{draft.Tip.Amount % 100:D2}" }
            : new { dollars = Money.Format(draft.Tip.Amount)[1..] },
    };

    public static object LargePepperoniBacon(int quantity = 2, params string[] promoCodes) => new
    {
        lines = new[] { new { size = "Large", quantity, toppings = new[] { "pepperoni", "bacon" } } },
        promoCodes,
    };

    public static Task<HttpResponseMessage> SubmitAsync(this HttpClient client, object body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/orders") { Content = JsonContent.Create(body) };
        if (key is not null)
            request.Headers.Add(OrderEndpoints.IdempotencyKeyHeader, key);
        return client.SendAsync(request);
    }

    public static async Task<OrderResponse> CreateAsync(this HttpClient client, object? body = null)
    {
        var response = await client.SubmitAsync(body ?? LargePepperoniBacon(), NewKey());
        response.EnsureSuccessStatusCode();
        return await response.ReadOrderAsync();
    }

    public static Task<HttpResponseMessage> UpdateAsync(this HttpClient client, string id, object body, string? ifMatch)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/orders/{id}") { Content = JsonContent.Create(body) };
        if (ifMatch is not null)
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return client.SendAsync(request);
    }

    public static Task<HttpResponseMessage> CancelAsync(this HttpClient client, string id) =>
        client.DeleteAsync($"/orders/{id}");

    public static Task<HttpResponseMessage> AdvanceAsync(this HttpClient client, string id) =>
        client.PostAsync($"/kitchen/orders/{id}/advance", content: null);

    public static async Task<OrderResponse> ReadOrderAsync(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<OrderResponse>(Json.Options))!;

    public static async Task<ApiError> ReadErrorAsync(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<ApiError>(Json.Options))!;
}

/// <summary>
/// Holds queued requests until <see cref="Open"/>, then releases them all at once. Awaiting a
/// task (rather than blocking on a Barrier) keeps hundreds of racers from starving the thread pool.
/// </summary>
internal sealed class StartGate
{
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<T> Queue<T>(Func<Task<T>> action) => Task.Run(async () =>
    {
        await _gate.Task;
        return await action();
    });

    public void Open() => _gate.SetResult();
}
