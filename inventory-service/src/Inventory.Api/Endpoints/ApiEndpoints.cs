using Inventory.Api.Contracts;
using Inventory.Api.Services;

namespace Inventory.Api.Endpoints;

public static class ApiEndpoints
{
    public static void MapInventorySystemEndpoints(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new
        {
            service = "inventory-service",
            status = "UP",
            timestamp = DateTimeOffset.UtcNow
        })).WithTags("Health");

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

        var inventory = app.MapGroup("/inventory").WithTags("Inventory");

        inventory.MapGet("", async (InventoryService svc, int page = 1, int pageSize = 20, CancellationToken ct = default) =>
            Results.Ok(await svc.GetPagedAsync(page, pageSize, ct)));

        inventory.MapGet("/{productId:long}", async (long productId, InventoryService svc, CancellationToken ct = default) =>
            Results.Ok(await svc.GetByProductIdAsync(productId, ct)));

        inventory.MapPut("/{productId:long}", async (long productId, SetInventoryRequest req, InventoryService svc, CancellationToken ct = default) =>
            Results.Ok(await svc.SetQuantityAsync(productId, req, ct)));

        inventory.MapPost("/{productId:long}/adjust", async (long productId, AdjustInventoryRequest req, InventoryService svc, CancellationToken ct = default) =>
            Results.Ok(await svc.AdjustQuantityAsync(productId, req, ct)));
    }
}

