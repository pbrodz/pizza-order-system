namespace Pizza.OrderService.Storage;

/// <summary>Stored by name in the status column. Cancelled is terminal and added because the brief lists none.</summary>
public enum OrderStatus
{
    NotStarted,
    Started,
    ReadyForPickup,
    Delivered,
    Cancelled,
}
