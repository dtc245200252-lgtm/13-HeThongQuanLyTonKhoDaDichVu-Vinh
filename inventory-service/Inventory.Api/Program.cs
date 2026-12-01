using Inventory.Api;
using Microsoft.EntityFrameworkCore;
using Prometheus;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

var serviceName = builder.Configuration["Service:Name"] ?? "inventory-service";
builder.Logging.ClearProviders();
builder.Logging.AddProvider(new JsonConsoleLoggerProvider(serviceName));

var connString = builder.Configuration.GetConnectionString("InventoryDb");
if (!string.IsNullOrWhiteSpace(connString))
{
    builder.Services.AddDbContext<InventoryDbContext>(opt => opt.UseNpgsql(connString));
}

builder.Services.AddScoped<ProductRepository>();
builder.Services.AddScoped<InventoryRepository>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddOpenApi();

var app = builder.Build();

// Tự động chạy Migration V1, V2 khi khởi động
if (app.Configuration.GetValue("Database:AutoMigrate", true) && !string.IsNullOrWhiteSpace(connString))
{
    var migrationDir = Path.Combine(AppContext.BaseDirectory, "Migrations");
    if (!Directory.Exists(migrationDir))
        migrationDir = Path.Combine(app.Environment.ContentRootPath, "Migrations");

    await SqlMigrator.RunAsync(connString, migrationDir, app.Logger);
}

app.UseMiddleware<TraceAndErrorMiddleware>();
app.UseHttpMetrics();

// OpenAPI + Giao diện test trực quan Scalar + Prometheus Metrics
app.MapOpenApi();
app.MapScalarApiReference("/docs");
app.MapMetrics("/metrics");

// Health Check
app.MapGet("/health", () => Results.Ok(new
{
    service = "inventory-service",
    status = "UP",
    timestamp = DateTimeOffset.UtcNow
})).WithTags("Health");

// CRUD Sản phẩm (/products)
var products = app.MapGroup("/products").WithTags("Products");
products.MapGet("", async (ProductService svc, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
    Results.Ok(await svc.GetPagedAsync(page, pageSize, ct)));
products.MapGet("/{id:long}", async (long id, ProductService svc, CancellationToken ct = default) =>
    Results.Ok(await svc.GetByIdAsync(id, ct)));
products.MapPost("", async (CreateProductRequest req, ProductService svc, CancellationToken ct = default) =>
{
    var created = await svc.CreateAsync(req, ct);
    return Results.Created($"/products/{created.Id}", created);
});
products.MapPut("/{id:long}", async (long id, UpdateProductRequest req, ProductService svc, CancellationToken ct = default) =>
    Results.Ok(await svc.UpdateAsync(id, req, ct)));
products.MapDelete("/{id:long}", async (long id, ProductService svc, CancellationToken ct = default) =>
{
    await svc.DeleteAsync(id, ct);
    return Results.NoContent();
});

// Quản lý Tồn kho (/inventory)
var inventory = app.MapGroup("/inventory").WithTags("Inventory");
inventory.MapGet("", async (InventoryService svc, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
    Results.Ok(await svc.GetPagedAsync(page, pageSize, ct)));
inventory.MapGet("/{productId:long}", async (long productId, InventoryService svc, CancellationToken ct = default) =>
    Results.Ok(await svc.GetByProductIdAsync(productId, ct)));
inventory.MapPut("/{productId:long}", async (long productId, SetInventoryRequest req, InventoryService svc, CancellationToken ct = default) =>
    Results.Ok(await svc.SetQuantityAsync(productId, req, ct)));
inventory.MapPost("/{productId:long}/adjust", async (long productId, AdjustInventoryRequest req, InventoryService svc, CancellationToken ct = default) =>
    Results.Ok(await svc.AdjustQuantityAsync(productId, req, ct)));

app.Run();

public partial class Program;
