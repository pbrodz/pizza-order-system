using System.Text.Json;
using Pizza.OrderService.Storage;
using Pizza.Pricing;

namespace Pizza.OrderService.Api;

public static class OrderEndpoints
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    private const int MaxIdempotencyKeyLength = 200;

    public static void MapOrderEndpoints(this WebApplication app)
    {
        app.MapPost("/orders", SubmitAsync);
        app.MapGet("/orders/{id}", GetAsync);
    }

    /// <summary>
    /// POST /orders. The client makes one key per submission and reuses it on every retry.
    /// The service prices the order itself and ignores any client total.
    /// </summary>
    private static async Task<IResult> SubmitAsync(HttpRequest http, OrderRequest? request, Menu menu, OrderStore store)
    {
        string? key = http.Headers[IdempotencyKeyHeader].FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > MaxIdempotencyKeyLength)
            return Results.BadRequest(new ApiError(
                $"The {IdempotencyKeyHeader} header is required: one value per order, reused on every retry (at most {MaxIdempotencyKeyLength} characters)."));

        if (request is null)
            return Results.BadRequest(new ApiError("Send the order as a JSON body."));

        var (draft, errors) = OrderMapper.ToDraft(menu, request);
        if (draft is null)
            return Results.UnprocessableEntity(new ApiError("The order is not valid.", errors));

        var price = PriceCalculator.Calculate(menu, draft);
        string body = OrderMapper.Serialize(draft);
        var result = await store.InsertOrGetAsync(new NewOrder(
            key,
            OrderMapper.Hash(body),
            body,
            JsonSerializer.Serialize(PriceResponse.From(price), Json.Options),
            price.TotalCents));

        if (result.Outcome == InsertOutcome.Created)
            return WithETag(http, result.Order, Results.Created($"/orders/{result.Order.Id}", OrderMapper.ToResponse(result.Order)));

        if (result.Order.RequestHash != OrderMapper.Hash(body))
            return Results.UnprocessableEntity(new ApiError(
                $"This {IdempotencyKeyHeader} was already used for a different order. Use a new key for a new order."));

        return WithETag(http, result.Order, Results.Ok(OrderMapper.ToResponse(result.Order)));
    }

    /// <summary>GET /orders/{id}: status, contents, total and version (also sent as the ETag).</summary>
    private static async Task<IResult> GetAsync(HttpRequest http, string id, OrderStore store) =>
        await store.GetAsync(id) is { } order
            ? WithETag(http, order, Results.Ok(OrderMapper.ToResponse(order)))
            : NotFound(id);

    private static IResult NotFound(string id) => Results.NotFound(new ApiError($"No order with ID '{id}'."));

    private static IResult WithETag(HttpRequest http, OrderRecord order, IResult result)
    {
        http.HttpContext.Response.Headers.ETag = $"\"{order.Version}\"";
        return result;
    }
}
