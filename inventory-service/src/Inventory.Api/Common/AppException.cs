namespace Inventory.Api.Common;

public sealed class AppException(int statusCode, string code, string message, object? details = null)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public object? Details { get; } = details;
}

public static class ErrorCodes
{
    public const string ValidationError = "VALIDATION_ERROR";
    public const string InvalidJson = "INVALID_JSON";
    public const string ProductNotFound = "PRODUCT_NOT_FOUND";
    public const string DuplicateSku = "DUPLICATE_SKU";
    public const string ProductHasReservation = "PRODUCT_HAS_RESERVATION";
    public const string InventoryNotFound = "INVENTORY_NOT_FOUND";
    public const string NegativeStock = "NEGATIVE_STOCK";
    public const string VersionConflict = "VERSION_CONFLICT";
    public const string InternalError = "INTERNAL_ERROR";
}

