using System.Text.Json.Serialization;

namespace Inventory.Api;

// --- ENTITIES (Ánh xạ bảng CSDL) ---

public sealed class Product
{
    public long Id { get; set; }
    public string Sku { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal Price { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public InventoryItem? Inventory { get; set; }
    public List<StockReservation> Reservations { get; set; } = [];
}

public sealed class InventoryItem
{
    public long ProductId { get; set; }
    public int AvailableQty { get; set; }
    public int ReservedQty { get; set; }
    public int Version { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Product? Product { get; set; }
}

public sealed class StockReservation
{
    public long Id { get; set; }
    public string OrderId { get; set; } = string.Empty;
    public long ProductId { get; set; }
    public int Qty { get; set; }
    public string Status { get; set; } = "RESERVED";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public Product? Product { get; set; }
}

// --- DTOs (Hợp đồng dữ liệu REST) ---

public sealed record ProductResponse(
    long Id,
    string Sku,
    string Name,
    decimal Price,
    string? Description,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CreateProductRequest(
    string? Sku,
    string? Name,
    decimal Price,
    string? Description);

public sealed record UpdateProductRequest(
    string? Sku,
    string? Name,
    decimal Price,
    string? Description);

public sealed record InventoryResponse(
    long ProductId,
    string Sku,
    string ProductName,
    int AvailableQty,
    int ReservedQty,
    int TotalQty,
    int Version,
    DateTimeOffset UpdatedAt);

public sealed record SetInventoryRequest(
    int AvailableQty,
    int? Version = null);

public sealed record AdjustInventoryRequest(
    int Delta,
    string? Reason,
    int? Version = null);

public sealed record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int PageSize,
    int TotalItems,
    int TotalPages);

public sealed record ErrorResponse(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("details")] object? Details,
    [property: JsonPropertyName("trace_id")] string TraceId);

