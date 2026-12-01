using System.Net;
using System.Net.Http.Json;
using Grpc.Core;
using Grpc.Health.V1;
using Grpc.Net.Client;
using Inventory.Api;
using Inventory.Grpc.V1;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Inventory.Tests;

public sealed class IntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("inventory_test_db")
        .WithUsername("test_user")
        .WithPassword("test_pass")
        .Build();

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private GrpcChannel _grpcChannel = null!;
    private Inventory.Grpc.V1.InventoryService.InventoryServiceClient _grpcClient = null!;
    private Health.HealthClient _healthClient = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Kestrel:EnableDualPorts", "false");
            builder.UseSetting("ConnectionStrings:InventoryDb", _postgres.GetConnectionString());
            builder.UseSetting("Database:AutoMigrate", "true");
        });

        _client = _factory.CreateClient();
        _grpcChannel = GrpcChannel.ForAddress(_client.BaseAddress!, new GrpcChannelOptions
        {
            HttpHandler = _factory.Server.CreateHandler()
        });
        _grpcClient = new Inventory.Grpc.V1.InventoryService.InventoryServiceClient(_grpcChannel);
        _healthClient = new Health.HealthClient(_grpcChannel);
    }

    public async Task DisposeAsync()
    {
        _grpcChannel.Dispose();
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

        var allProducts = await _client.GetFromJsonAsync<PagedResponse<ProductResponse>>("/products?page=1&pageSize=50");
        var reservedProduct = allProducts!.Items.Single(p => p.Sku == "SKU-CAM-015");
        var blockedDelete = await _client.DeleteAsync($"/products/{reservedProduct.Id}");
        Assert.Equal(HttpStatusCode.Conflict, blockedDelete.StatusCode);
        var err = await blockedDelete.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.Equal(ErrorCodes.ProductHasReservation, err!.Code);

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

        var staleResp = await _client.PostAsJsonAsync("/inventory/1/adjust",
            new AdjustInventoryRequest(10, "Nhap them", inv1.Version));
        Assert.Equal(HttpStatusCode.Conflict, staleResp.StatusCode);

        var adjustResp = await _client.PostAsJsonAsync("/inventory/1/adjust",
            new AdjustInventoryRequest(-8, "Xuat ban le", inv2.Version));
        Assert.Equal(HttpStatusCode.OK, adjustResp.StatusCode);
        var inv3 = await adjustResp.Content.ReadFromJsonAsync<InventoryResponse>();
        Assert.Equal(42, inv3!.AvailableQty);

        var metricsResp = await _client.GetAsync("/metrics");
        Assert.Equal(HttpStatusCode.OK, metricsResp.StatusCode);
        Assert.Contains("http_requests_received_total", await metricsResp.Content.ReadAsStringAsync());

        var openApiResp = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResp.StatusCode);
    }

    [Fact]
    public async Task GrpcHealth_AndCheckStock_ReadOnlyWithoutMutatingDb()
    {
        // 2.4: Health check chuẩn grpc.health.v1
        var health = await _healthClient.CheckAsync(new HealthCheckRequest());
        Assert.Equal(HealthCheckResponse.Types.ServingStatus.Serving, health.Status);

        // 2.5: CheckStock đủ hàng và thiếu hàng (không sửa DB)
        var before = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/2");
        Assert.NotNull(before);

        var okCheck = await _grpcClient.CheckStockAsync(new CheckStockRequest
        {
            OrderId = "ORD-CHK-1",
            Items = { new StockItem { ProductId = 2, Quantity = 3 } }
        });
        Assert.True(okCheck.Success);
        Assert.Empty(okCheck.Shortages);
        Assert.Single(okCheck.Quotes);
        Assert.True(okCheck.Quotes[0].UnitPrice > 0);

        var shortCheck = await _grpcClient.CheckStockAsync(new CheckStockRequest
        {
            OrderId = "ORD-CHK-2",
            Items = { new StockItem { ProductId = 2, Quantity = 999 } }
        });
        Assert.False(shortCheck.Success);
        Assert.Single(shortCheck.Shortages);
        Assert.Equal(before.AvailableQty, shortCheck.Shortages[0].AvailableQty);

        var after = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/2");
        Assert.Equal(before.AvailableQty, after!.AvailableQty);
    }

    [Fact]
    public async Task GrpcReserve_Idempotency_AllOrNothing_AndReleaseIdempotency_Work()
    {
        // Seed: product 2 has available=10, product 3 has available=8
        var reserveReq = new ReserveStockRequest
        {
            OrderId = "ORD-S2-001",
            Items =
            {
                new StockItem { ProductId = 3, Quantity = 3 },
                new StockItem { ProductId = 2, Quantity = 4 }
            }
        };

        // 2.6: Reserve lần đầu trừ available, tăng reserved
        var res1 = await _grpcClient.ReserveStockAsync(reserveReq);
        Assert.True(res1.Success);
        Assert.False(res1.IsIdempotent);

        var inv2AfterReserve = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/2");
        Assert.Equal(6, inv2AfterReserve!.AvailableQty);
        Assert.Equal(4, inv2AfterReserve.ReservedQty);

        // 2.7: Gọi lặp cùng order_id -> Idempotent (không trừ lần 2)
        var res2 = await _grpcClient.ReserveStockAsync(reserveReq);
        Assert.True(res2.Success);
        Assert.True(res2.IsIdempotent);

        var inv2AfterRepeat = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/2");
        Assert.Equal(6, inv2AfterRepeat!.AvailableQty);
        Assert.Equal(4, inv2AfterRepeat.ReservedQty);

        // 2.6: Tất cả hoặc không gì cả — SP 2 đủ (cần 2 <= 6), nhưng SP 3 thiếu (cần 50 > 5) -> rollback cả hai
        var failedPrecond = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.ReserveStockAsync(new ReserveStockRequest
            {
                OrderId = "ORD-S2-FAIL",
                Items =
                {
                    new StockItem { ProductId = 2, Quantity = 2 },
                    new StockItem { ProductId = 3, Quantity = 50 }
                }
            }));
        Assert.Equal(StatusCode.FailedPrecondition, failedPrecond.StatusCode);

        var inv2AfterRollback = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/2");
        Assert.Equal(6, inv2AfterRollback!.AvailableQty);

        // 2.8: ReleaseStock hoàn trả kho & gọi lặp lần 2 không gây lỗi
        var rel1 = await _grpcClient.ReleaseStockAsync(new ReleaseStockRequest
        {
            OrderId = "ORD-S2-001",
            Reason = "Khach huy don"
        });
        Assert.True(rel1.Success);
        Assert.Equal(2, rel1.ReleasedItems);

        var inv2AfterRelease = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/2");
        Assert.Equal(10, inv2AfterRelease!.AvailableQty);
        Assert.Equal(0, inv2AfterRelease.ReservedQty);

        var rel2 = await _grpcClient.ReleaseStockAsync(new ReleaseStockRequest
        {
            OrderId = "ORD-S2-001",
            Reason = "Goi lap idempotent"
        });
        Assert.True(rel2.Success);
        Assert.Equal(0, rel2.ReleasedItems);
    }
}
