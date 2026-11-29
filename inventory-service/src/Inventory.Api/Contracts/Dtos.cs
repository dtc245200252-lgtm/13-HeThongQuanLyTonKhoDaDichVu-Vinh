using System.Text.Json.Serialization;

namespace Inventory.Api.Contracts;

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

