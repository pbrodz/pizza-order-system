namespace Pizza.OrderService.Storage;

/// <summary>
/// One row of the orders table. <see cref="BodyJson"/> is the current order (canonical form),
/// <see cref="PriceJson"/> the breakdown computed when it was last written, and
/// <see cref="RequestHash"/> identifies the original submission for idempotent replays.
/// </summary>
public sealed record OrderRecord(
    string Id,
    string IdempotencyKey,
    string RequestHash,
    OrderStatus Status,
    long Version,
    string BodyJson,
    string PriceJson,
    long TotalCents,
    string CreatedAt,
    string UpdatedAt);

public sealed record NewOrder(string IdempotencyKey, string RequestHash, string BodyJson, string PriceJson, long TotalCents);

public enum InsertOutcome { Created, Existing }

public sealed record InsertResult(InsertOutcome Outcome, OrderRecord Order);
