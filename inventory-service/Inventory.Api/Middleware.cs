using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api;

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

public static class TraceContext
{
    private static readonly AsyncLocal<string?> CurrentTraceId = new();
    private static readonly AsyncLocal<string?> CurrentOrderId = new();

    public static string TraceId
    {
        get => CurrentTraceId.Value ?? "system";
        set => CurrentTraceId.Value = value;
    }

    public static string? OrderId
    {
        get => CurrentOrderId.Value;
        set => CurrentOrderId.Value = value;
    }
}

public sealed class JsonConsoleLoggerProvider(string serviceName) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new JsonConsoleLogger(serviceName, categoryName);
    public void Dispose() { }

    private sealed class JsonConsoleLogger(string serviceName, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) =>
            category.StartsWith("Microsoft.EntityFrameworkCore.Database.Command", StringComparison.Ordinal)
                ? logLevel >= LogLevel.Warning
                : logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;

            var payload = new Dictionary<string, object?>
            {
                ["timestamp"] = DateTimeOffset.UtcNow.ToString("O"),
                ["level"] = logLevel.ToString().ToUpperInvariant(),
                ["service"] = serviceName,
                ["trace_id"] = TraceContext.TraceId,
                ["order_id"] = TraceContext.OrderId ?? string.Empty,
                ["category"] = category,
                ["message"] = formatter(state, exception)
            };

            if (exception is not null)
                payload["error"] = $"{exception.GetType().Name}: {exception.Message}";

            Console.WriteLine(JsonSerializer.Serialize(payload));
        }
    }
}

public sealed class TraceAndErrorMiddleware(RequestDelegate next, IConfiguration config)
{
    private readonly string _serviceName = config["Service:Name"] ?? "inventory-service";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) == true)
        {
            await next(context);
            return;
        }

        var traceId = context.Request.Headers["X-Trace-Id"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(traceId))
            traceId = Activity.Current?.TraceId.ToString()[..16] ?? Guid.NewGuid().ToString("N")[..16];

        var orderId = context.Request.Headers["X-Order-Id"].FirstOrDefault();
        TraceContext.TraceId = traceId;
        TraceContext.OrderId = orderId;
        context.TraceIdentifier = traceId;
        context.Response.Headers["X-Trace-Id"] = traceId;

        var sw = Stopwatch.StartNew();
        try
        {
            await next(context);
            sw.Stop();
            LogRequest(context, sw.ElapsedMilliseconds, traceId, orderId, null);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var (status, code, msg, details) = MapException(ex);
            if (!context.Response.HasStarted)
                context.Response.StatusCode = status;

            LogRequest(context, sw.ElapsedMilliseconds, traceId, orderId, $"{code}: {ex.Message}");

            if (!context.Response.HasStarted)
            {
                context.Response.ContentType = "application/json; charset=utf-8";
                var err = new ErrorResponse(code, msg, details, traceId);
                await context.Response.WriteAsync(JsonSerializer.Serialize(err));
            }
        }
    }

    private static (int Status, string Code, string Message, object? Details) MapException(Exception ex) => ex switch
    {
        AppException appEx => (appEx.StatusCode, appEx.Code, appEx.Message, appEx.Details),
        BadHttpRequestException badReq => (400, ErrorCodes.InvalidJson, "Payload JSON khong hop le hoac sai kieu du lieu.", badReq.Message),
        JsonException jsonEx => (400, ErrorCodes.InvalidJson, "Payload JSON khong hop le.", jsonEx.Message),
        DbUpdateConcurrencyException => (409, ErrorCodes.VersionConflict, "Xung dot phien ban ton kho (optimistic lock). Vui long tai lai du lieu moi nhat.", null),
        _ => (500, ErrorCodes.InternalError, "Loi he thong noi bo.", null)
    };

    private void LogRequest(HttpContext ctx, long durationMs, string traceId, string? orderId, string? errorInfo)
    {
        var path = ctx.Request.Path.Value ?? "/";
        if (errorInfo is null && (path == "/health" || path == "/metrics"))
            return;

        var status = ctx.Response.StatusCode;
        var level = status >= 500 ? "ERROR" : status >= 400 ? "WARN" : "INFO";

        var entry = new Dictionary<string, object?>
        {
            ["timestamp"] = DateTimeOffset.UtcNow.ToString("O"),
            ["level"] = level,
            ["service"] = _serviceName,
            ["trace_id"] = traceId,
            ["order_id"] = orderId ?? string.Empty,
            ["method"] = ctx.Request.Method,
            ["path"] = path,
            ["status"] = status,
            ["duration_ms"] = durationMs,
            ["message"] = errorInfo ?? $"{ctx.Request.Method} {path} -> {status} ({durationMs}ms)"
        };

        Console.WriteLine(JsonSerializer.Serialize(entry));
    }
}

