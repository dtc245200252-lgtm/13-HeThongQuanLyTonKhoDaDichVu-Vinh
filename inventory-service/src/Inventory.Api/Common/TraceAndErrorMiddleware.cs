using System.Diagnostics;
using System.Text.Json;
using Inventory.Api.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Inventory.Api.Common;

public sealed class TraceAndErrorMiddleware(RequestDelegate next, IConfiguration config)
{
    private readonly string _serviceName = config["Service:Name"] ?? "inventory-service";

    public async Task InvokeAsync(HttpContext context)
    {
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
            ["status"] = ctx.Response.StatusCode,
            ["duration_ms"] = durationMs,
            ["message"] = errorInfo ?? $"{ctx.Request.Method} {path} -> {ctx.Response.StatusCode} ({durationMs}ms)"
        };

        Console.WriteLine(JsonSerializer.Serialize(entry));
    }
}

