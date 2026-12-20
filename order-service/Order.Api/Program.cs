using Grpc.Core;
using Grpc.Net.Client.Configuration;
using Inventory.Grpc.V1;
using Microsoft.EntityFrameworkCore;
using Order.Api;
using Prometheus;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var serviceName = builder.Configuration["Service:Name"] ?? "order-service";
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new JsonConsoleLoggerProvider(serviceName));

var connString = builder.Configuration.GetConnectionString("OrderDb");
if (!string.IsNullOrWhiteSpace(connString))
{
    builder.Services.AddDbContext<OrderDbContext>(opt => opt.UseNpgsql(connString));
}

// 3.5: Đăng ký gRPC Client tới Inventory (Connection reuse + Retry giới hạn cho UNAVAILABLE + Interceptor trace_id)
var inventoryAddress = builder.Configuration["InventoryGrpc:Address"] ?? "http://localhost:9090";
builder.Services.AddSingleton<TracePropagationGrpcInterceptor>();
builder.Services
    .AddGrpcClient<InventoryService.InventoryServiceClient>(options =>
    {
        options.Address = new Uri(inventoryAddress);
    })
    .ConfigureChannel(channelOptions =>
    {
        channelOptions.MaxRetryAttempts = 3;
        channelOptions.ServiceConfig = new ServiceConfig
        {
            MethodConfigs =
            {
                new MethodConfig
                {
                    Names = { MethodName.Default },
                    RetryPolicy = new RetryPolicy
                    {
                        MaxAttempts = 3,
                        InitialBackoff = TimeSpan.FromMilliseconds(100),
                        MaxBackoff = TimeSpan.FromMilliseconds(400),
                        BackoffMultiplier = 2,
                        RetryableStatusCodes = { StatusCode.Unavailable }
                    }
                }
            }
        };
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        EnableMultipleHttp2Connections = true,
        PooledConnectionIdleTimeout = TimeSpan.FromMinutes(5)
    })
    .AddInterceptor<TracePropagationGrpcInterceptor>();

builder.Services.AddScoped<IInventoryGateway, GrpcInventoryGateway>();
builder.Services.AddScoped<OrderRepository>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddOpenApi();

var app = builder.Build();

// Tự động chạy Migration V1 cho Order DB khi khởi động
if (app.Configuration.GetValue("Database:AutoMigrate", true) && !string.IsNullOrWhiteSpace(connString))
{
    var migrationDir = Path.Combine(AppContext.BaseDirectory, "Migrations");
    if (!Directory.Exists(migrationDir))
        migrationDir = Path.Combine(app.Environment.ContentRootPath, "Migrations");

    await SqlMigrator.RunAsync(connString, migrationDir, app.Logger);

    using var scope = app.Services.CreateScope();
    var repo = scope.ServiceProvider.GetRequiredService<OrderRepository>();
    OrderMetrics.SetAllStatusCounts(await repo.GetStatusCountsAsync());
}

app.UseMiddleware<TraceAndErrorMiddleware>();
app.UseHttpMetrics();

app.MapOpenApi();
app.MapScalarApiReference("/docs");
app.MapMetrics("/metrics");

app.MapGet("/health", () => Results.Ok(new
{
    service = "order-service",
    status = "UP",
    inventoryGrpc = inventoryAddress,
    timestamp = DateTimeOffset.UtcNow
})).WithTags("Health");

var orders = app.MapGroup("/orders").WithTags("Orders");

// 3.4: API tạo đơn hàng POST /orders trả 201 kèm order_id và trạng thái
orders.MapPost("", async (CreateOrderRequest req, OrderService svc, CancellationToken ct) =>
{
    var created = await svc.CreateOrderAsync(req, ct);
    return Results.Created($"/orders/{created.OrderId}", created);
});

orders.MapGet("/{id:long}", async (long id, OrderService svc, CancellationToken ct) =>
    Results.Ok(await svc.GetByIdAsync(id, ct)));

// 3.11: API hủy đơn hàng POST /orders/{id}/cancel (gọi lặp không lỗi)
orders.MapPost("/{id:long}/cancel", async (long id, CancelOrderRequest? req, OrderService svc, CancellationToken ct) =>
    Results.Ok(await svc.CancelOrderAsync(id, req?.Reason, ct)));

// Theo đề: GET /products - sản phẩm kèm tồn kho hiện tại, lấy qua gRPC từ Inventory Service
app.MapGet("/products", async (OrderService svc, int page = 1, int pageSize = 20, string? keyword = null,
        bool inStock = false, CancellationToken ct = default) =>
    Results.Ok(await svc.ListProductsAsync(page, pageSize, keyword, inStock, ct))).WithTags("Products");

app.Run();

public partial class Program;

