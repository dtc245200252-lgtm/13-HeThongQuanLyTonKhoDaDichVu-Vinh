using System.Text.Json;

namespace Inventory.Api.Common;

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

