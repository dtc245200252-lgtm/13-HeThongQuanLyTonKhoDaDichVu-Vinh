using System.Net;
using System.Net.Http.Json;
using Inventory.Api.Common;
using Inventory.Api.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Inventory.Tests;

public sealed class PostgresIntegrationAndApiTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("inventory_test_db")
        .WithUsername("test_user")
        .WithPassword("test_pass")
        .Build();

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:InventoryDb", _postgres.GetConnectionString());
            builder.UseSetting("Database:AutoMigrate", "true");
        });

        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task MigrationsV1AndV2_Seed15Products_AndPaginationWorks()
    {
        var resp = await _client.GetFromJsonAsync<PagedResponse<ProductResponse>>("/products?page=1&pageSize=10");

        Assert.NotNull(resp);
        Assert.Equal(15, resp.TotalItems);
        Assert.Equal(10, resp.Items.Count);
        Assert.Equal(2, resp.TotalPages);
    }

    [Fact]
    public async Task ProductCrud_AndReservationDeleteProtection_WorkEndToEnd()
    {
        using var reqMsg = new HttpRequestMessage(HttpMethod.Post, "/products")
        {
            Content = JsonContent.Create(new CreateProductRequest("SKU-API-100", "Tai nghe Studio", 1890000m, "Closed-back"))
        };
        reqMsg.Headers.Add("X-Trace-Id", "trace-sprint1-test");

        var createResp = await _client.SendAsync(reqMsg);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        Assert.Equal("trace-sprint1-test", createResp.Headers.GetValues("X-Trace-Id").Single());
        Assert.NotNull(createResp.Headers.Location);

        var created = await createResp.Content.ReadFromJsonAsync<ProductResponse>();
        Assert.NotNull(created);

        var updateResp = await _client.PutAsJsonAsync($"/products/{created.Id}",
            new UpdateProductRequest("SKU-API-100", "Tai nghe Studio Pro", 1990000m, "Updated"));
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        // Seeded SKU-CAM-015 has active reservation ORD-SEED-001 -> must return 409
        var allProducts = await _client.GetFromJsonAsync<PagedResponse<ProductResponse>>("/products?page=1&pageSize=50");
        var reservedProduct = allProducts!.Items.Single(p => p.Sku == "SKU-CAM-015");
        var blockedDelete = await _client.DeleteAsync($"/products/{reservedProduct.Id}");
        Assert.Equal(HttpStatusCode.Conflict, blockedDelete.StatusCode);
        var err = await blockedDelete.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.Equal(ErrorCodes.ProductHasReservation, err!.Code);

        // Newly created product has no reservation -> 204 NoContent
        var okDelete = await _client.DeleteAsync($"/products/{created.Id}");
        Assert.Equal(HttpStatusCode.NoContent, okDelete.StatusCode);

        var getDeleted = await _client.GetAsync($"/products/{created.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getDeleted.StatusCode);
    }

    [Fact]
    public async Task InventoryEndpoints_OptimisticLock_Metrics_AndOpenApi_Work()
    {
        var inv1 = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/1");
        Assert.NotNull(inv1);
        Assert.Equal(inv1.AvailableQty + inv1.ReservedQty, inv1.TotalQty);

        var setResp = await _client.PutAsJsonAsync("/inventory/1", new SetInventoryRequest(50, inv1.Version));
        Assert.Equal(HttpStatusCode.OK, setResp.StatusCode);
        var inv2 = await setResp.Content.ReadFromJsonAsync<InventoryResponse>();
        Assert.Equal(50, inv2!.AvailableQty);
        Assert.Equal(inv1.Version + 1, inv2.Version);

        // Stale version -> 409 Conflict
        var staleResp = await _client.PostAsJsonAsync("/inventory/1/adjust",
            new AdjustInventoryRequest(10, "Nhap them", inv1.Version));
        Assert.Equal(HttpStatusCode.Conflict, staleResp.StatusCode);

        // Valid adjust -> 200 OK
        var adjustResp = await _client.PostAsJsonAsync("/inventory/1/adjust",
            new AdjustInventoryRequest(-8, "Xuat ban le", inv2.Version));
        Assert.Equal(HttpStatusCode.OK, adjustResp.StatusCode);
        var inv3 = await adjustResp.Content.ReadFromJsonAsync<InventoryResponse>();
        Assert.Equal(42, inv3!.AvailableQty);

        // Metrics & OpenAPI endpoints
        var metricsResp = await _client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.OK, metricsResp.StatusCode);
        var metricsBody = await metricsResp.Content.ReadAsStringAsync();
        Assert.Contains("http_requests_received_total", metricsBody);

        var openApiResp = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResp.StatusCode);
    }
}
