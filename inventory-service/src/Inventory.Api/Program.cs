using Inventory.Api.Common;
using Inventory.Api.Data;
using Inventory.Api.Endpoints;
using Inventory.Api.Repositories;
using Inventory.Api.Services;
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

if (app.Configuration.GetValue("Database:AutoMigrate", true) && !string.IsNullOrWhiteSpace(connString))
{
    var configuredPath = app.Configuration["Database:MigrationPath"] ?? "db/migration";
    var migrationDir = Path.IsPathRooted(configuredPath)
        ? configuredPath
        : Path.Combine(AppContext.BaseDirectory, configuredPath);
    if (!Directory.Exists(migrationDir))
        migrationDir = Path.GetFullPath(Path.Combine(app.Environment.ContentRootPath, "../../db/migration"));

    await SqlMigrator.RunAsync(connString, migrationDir, app.Logger);
}

app.UseMiddleware<TraceAndErrorMiddleware>();
app.UseHttpMetrics();

app.MapOpenApi();
app.MapScalarApiReference("/docs");
app.MapMetrics("/metrics");
app.MapInventorySystemEndpoints();

app.Run();

public partial class Program;
