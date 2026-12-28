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
        app.MapPut("/orders/{id}", UpdateAsync);
        app.MapDelete("/orders/{id}", CancelAsync);
        app.MapPost("/kitchen/orders/{id}/advance", AdvanceAsync);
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

    /// <summary>
    /// PUT /orders/{id}: full replacement, only while Not Started, and only at the version in
    /// If-Match. The service re-validates and re-prices the new contents. A retried PUT whose
    /// contents are already stored gets 200 with the current order, unless it is Cancelled.
    /// </summary>
    private static async Task<IResult> UpdateAsync(HttpRequest http, string id, OrderRequest? request, Menu menu, OrderStore store)
    {
        string? ifMatch = http.Headers.IfMatch.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(ifMatch))
            return Results.Json(
                new ApiError("The If-Match header is required: send the version from your last read of the order."),
                statusCode: StatusCodes.Status428PreconditionRequired);
        if (!long.TryParse(ifMatch.Trim().Trim('"'), out long expectedVersion))
            return Results.BadRequest(new ApiError($"If-Match must be an order version, for example \"3\". Got {ifMatch}."));

        if (request is null)
            return Results.BadRequest(new ApiError("Send the order as a JSON body."));

        var (draft, errors) = OrderMapper.ToDraft(menu, request);
        if (draft is null)
            return Results.UnprocessableEntity(new ApiError("The order is not valid.", errors));

        var price = PriceCalculator.Calculate(menu, draft);
        string body = OrderMapper.Serialize(draft);
        var updated = await store.TryUpdateAsync(
            id,
            expectedVersion,
            body,
            JsonSerializer.Serialize(PriceResponse.From(price), Json.Options),
            price.TotalCents);
        if (updated is not null)
            return WithETag(http, updated, Results.Ok(OrderMapper.ToResponse(updated)));

        // The update lost. This read only explains why; it decides nothing and writes nothing.
        var current = await store.GetAsync(id);
        if (current is null)
            return NotFound(id);

        // A retry of an update that already succeeded: the order already holds exactly what this
        // request asks for, so answer 200 with the current order (whatever its status) instead of
        // a misleading 409. A Cancelled order is the exception: the customer must hear that it
        // was cancelled, even if its last contents match.
        if (current.Status != OrderStatus.Cancelled && current.BodyJson == body)
            return WithETag(http, current, Results.Ok(OrderMapper.ToResponse(current)));

        if (current.Status != OrderStatus.NotStarted)
            return Results.Conflict(new ApiError(
                $"The order can't be changed because it is {current.Status}.", CurrentStatus: current.Status, CurrentVersion: current.Version));
        return Results.Conflict(new ApiError(
            $"The order changed since you read it. It is now at version {current.Version}. Get it again and resend your change.",
            CurrentStatus: current.Status, CurrentVersion: current.Version));
    }

    /// <summary>
    /// DELETE /orders/{id}: cancel, only while Not Started. A confirmed cancel means the kitchen
    /// never starts the order; a refused cancel means it already has. Cancelling an order that
    /// is already Cancelled gives the same answer again, so a retried cancel is safe.
    /// </summary>
    private static async Task<IResult> CancelAsync(HttpRequest http, string id, OrderStore store)
    {
        if (await store.TryCancelAsync(id) is { } cancelled)
            return WithETag(http, cancelled, Results.Ok(OrderMapper.ToResponse(cancelled)));

        // The cancel lost (or the order is already cancelled). This read only explains it.
        var current = await store.GetAsync(id);
        if (current is null)
            return NotFound(id);
        if (current.Status == OrderStatus.Cancelled)
            return WithETag(http, current, Results.Ok(OrderMapper.ToResponse(current)));
        return Results.Conflict(new ApiError(
            $"The order can't be cancelled because it is {current.Status}.", CurrentStatus: current.Status, CurrentVersion: current.Version));
    }

    /// <summary>
    /// POST /kitchen/orders/{id}/advance: the simulated kitchen moves the order one step.
    /// A Cancelled order is skipped (409), as is one already Delivered.
    /// </summary>
    private static async Task<IResult> AdvanceAsync(HttpRequest http, string id, OrderStore store)
    {
        if (await store.TryAdvanceAsync(id) is { } advanced)
            return WithETag(http, advanced, Results.Ok(OrderMapper.ToResponse(advanced)));

        var current = await store.GetAsync(id);
        if (current is null)
            return NotFound(id);
        string reason = current.Status == OrderStatus.Cancelled
            ? "The order was cancelled, so the kitchen skipped it."
            : $"The order is already {current.Status}; there is no next step.";
        return Results.Conflict(new ApiError(reason, CurrentStatus: current.Status, CurrentVersion: current.Version));
    }

    private static IResult NotFound(string id) => Results.NotFound(new ApiError($"No order with ID '{id}'."));

    private static IResult WithETag(HttpRequest http, OrderRecord order, IResult result)
    {
        http.HttpContext.Response.Headers.ETag = $"\"{order.Version}\"";
        return result;
    }
}
