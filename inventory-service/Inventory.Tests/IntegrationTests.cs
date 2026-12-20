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

        var connStr = $"{_postgres.GetConnectionString()};Maximum Pool Size=50";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Kestrel:EnableDualPorts", "false");
            builder.UseSetting("ConnectionStrings:InventoryDb", connStr);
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
        var health = await _healthClient.CheckAsync(new HealthCheckRequest());
        Assert.Equal(HealthCheckResponse.Types.ServingStatus.Serving, health.Status);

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
        var reserveReq = new ReserveStockRequest
        {
            OrderId = "ORD-S2-001",
            Items =
            {
                new StockItem { ProductId = 3, Quantity = 3 },
                new StockItem { ProductId = 2, Quantity = 4 }
            }
        };

        var res1 = await _grpcClient.ReserveStockAsync(reserveReq);
        Assert.True(res1.Success);
        Assert.False(res1.IsIdempotent);

        var inv2AfterReserve = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/2");
        Assert.Equal(6, inv2AfterReserve!.AvailableQty);
        Assert.Equal(4, inv2AfterReserve.ReservedQty);

        var res2 = await _grpcClient.ReserveStockAsync(reserveReq);
        Assert.True(res2.Success);
        Assert.True(res2.IsIdempotent);

        var inv2AfterRepeat = await _client.GetFromJsonAsync<InventoryResponse>("/inventory/2");
        Assert.Equal(6, inv2AfterRepeat!.AvailableQty);
        Assert.Equal(4, inv2AfterRepeat.ReservedQty);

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

    [Fact]
    public async Task GrpcListProducts_ReturnsStockWithPagingKeywordAndValidation_BriefFunction7()
    {
        var page1 = await _grpcClient.ListProductsAsync(new ListProductsRequest { Page = 1, PageSize = 10 });
        Assert.Equal(15, page1.TotalItems);
        Assert.Equal(10, page1.Items.Count);
        Assert.Equal(2, page1.TotalPages);

        var cam = (await _grpcClient.ListProductsAsync(
            new ListProductsRequest { Page = 1, PageSize = 50, Keyword = "WEBCAM" })).Items.Single();
        Assert.Equal("SKU-CAM-015", cam.Sku);
        Assert.Equal(18, cam.AvailableQty);
        Assert.Equal(2, cam.ReservedQty);
        Assert.True(cam.Price > 0);

        var bad = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.ListProductsAsync(new ListProductsRequest { Page = 1, PageSize = 500 }));
        Assert.Equal(StatusCode.InvalidArgument, bad.StatusCode);
    }

    [Fact]
    public async Task GrpcEdgeCases_RejectInvalidQuantitiesDuplicatesEmptyListAndMissingProduct_Task2_9()
    {
        // 1. Danh sách items rỗng -> InvalidArgument
        var emptyItemsEx = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.ReserveStockAsync(new ReserveStockRequest { OrderId = "ORD-E1" }));
        Assert.Equal(StatusCode.InvalidArgument, emptyItemsEx.StatusCode);

        // 2. order_id rỗng -> InvalidArgument
        var emptyOrderEx = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.ReserveStockAsync(new ReserveStockRequest
            {
                OrderId = "   ",
                Items = { new StockItem { ProductId = 1, Quantity = 1 } }
            }));
        Assert.Equal(StatusCode.InvalidArgument, emptyOrderEx.StatusCode);

        // 3. Số lượng <= 0 (0 và âm) -> InvalidArgument
        foreach (var badQty in new[] { 0, -5 })
        {
            var qtyEx = await Assert.ThrowsAsync<RpcException>(async () =>
                await _grpcClient.ReserveStockAsync(new ReserveStockRequest
                {
                    OrderId = $"ORD-BADQTY-{badQty}",
                    Items = { new StockItem { ProductId = 1, Quantity = badQty } }
                }));
            Assert.Equal(StatusCode.InvalidArgument, qtyEx.StatusCode);
        }

        // 4. Số lượng vượt trần tối đa (> 10000) -> InvalidArgument
        var maxEx = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.CheckStockAsync(new CheckStockRequest
            {
                OrderId = "ORD-MAX",
                Items = { new StockItem { ProductId = 1, Quantity = 10_001 } }
            }));
        Assert.Equal(StatusCode.InvalidArgument, maxEx.StatusCode);

        // 5. Trùng product_id trong cùng 1 yêu cầu -> InvalidArgument
        var dupEx = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.ReserveStockAsync(new ReserveStockRequest
            {
                OrderId = "ORD-DUP-ITEM",
                Items =
                {
                    new StockItem { ProductId = 1, Quantity = 1 },
                    new StockItem { ProductId = 1, Quantity = 2 }
                }
            }));
        Assert.Equal(StatusCode.InvalidArgument, dupEx.StatusCode);

        // 6. Sản phẩm không tồn tại -> NotFound
        var notFoundEx = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.ReserveStockAsync(new ReserveStockRequest
            {
                OrderId = "ORD-NOTFOUND",
                Items = { new StockItem { ProductId = 99_999, Quantity = 1 } }
            }));
        Assert.Equal(StatusCode.NotFound, notFoundEx.StatusCode);
    }

    [Fact]
    public async Task GrpcConcurrency_80ThreadsCompetingForStock10_Exactly10SucceedWithoutOverselling_Task2_10()
    {
        // Tạo sản phẩm riêng có tồn kho đúng = 10
        var createResp = await _client.PostAsJsonAsync("/products",
            new CreateProductRequest("SKU-CONC-10", "San pham test dong thoi 80 luong", 500000m, "Concurrency test"));
        createResp.EnsureSuccessStatusCode();
        var product = (await createResp.Content.ReadFromJsonAsync<ProductResponse>())!;

        var setResp = await _client.PutAsJsonAsync($"/inventory/{product.Id}", new SetInventoryRequest(10, Version: 1));
        setResp.EnsureSuccessStatusCode();

        // Chạy đồng thời 80 luồng cùng giữ 1 sản phẩm
        const int threadCount = 80;
        using var startGate = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(1, threadCount).Select(i => Task.Run(async () =>
        {
            startGate.Wait();
            try
            {
                var res = await _grpcClient.ReserveStockAsync(new ReserveStockRequest
                {
                    OrderId = $"ORD-CONC-{i:D3}",
                    Items = { new StockItem { ProductId = product.Id, Quantity = 1 } }
                });
                return res.Success ? StatusCode.OK : StatusCode.Unknown;
            }
            catch (RpcException ex)
            {
                return ex.StatusCode;
            }
        })).ToArray();

        startGate.Set();
        var results = await Task.WhenAll(tasks);

        var okCount = results.Count(code => code == StatusCode.OK);
        var insufficientCount = results.Count(code => code == StatusCode.FailedPrecondition);

        Assert.Equal(10, okCount);
        Assert.Equal(threadCount - 10, insufficientCount);

        var finalInv = await _client.GetFromJsonAsync<InventoryResponse>($"/inventory/{product.Id}");
        Assert.NotNull(finalInv);
        Assert.Equal(0, finalInv.AvailableQty);
        Assert.Equal(10, finalInv.ReservedQty);
        Assert.Equal(10, finalInv.TotalQty);
    }

    [Fact]
    public async Task GrpcInterceptor_PropagatesTraceId_ExposesMetrics_AndHandlesDeadlineAndCancel_Task2_11_2_12_2_14()
    {
        // 2.11: Kiểm chứng Interceptor nhận và phản hồi x-trace-id qua trailer
        var headers = new Metadata { { "x-trace-id", "trace-s2-interceptor-99" } };
        using var call = _grpcClient.CheckStockAsync(new CheckStockRequest
        {
            OrderId = "ORD-TRACE-99",
            Items = { new StockItem { ProductId = 1, Quantity = 1 } }
        }, headers);

        var reply = await call.ResponseAsync;
        Assert.True(reply.Success);
        Assert.Equal("trace-s2-interceptor-99", call.GetTrailers().GetValue("x-trace-id"));

        // 2.14: Kiểm thử Deadline đã hết hạn & bị vượt giữa chừng (Bài thực hành 5.2 Bước 11)
        var expiredEx = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.CheckStockAsync(
                new CheckStockRequest { OrderId = "ORD-DL-PAST", Items = { new StockItem { ProductId = 1, Quantity = 1 } } },
                deadline: DateTime.UtcNow.AddMilliseconds(-50)));
        Assert.Equal(StatusCode.DeadlineExceeded, expiredEx.StatusCode);

        var slowHeaders = new Metadata { { "x-simulate-delay-ms", "400" } };
        var timeoutEx = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.CheckStockAsync(
                new CheckStockRequest { OrderId = "ORD-DL-MID", Items = { new StockItem { ProductId = 1, Quantity = 1 } } },
                headers: slowHeaders,
                deadline: DateTime.UtcNow.AddMilliseconds(60)));
        Assert.Contains(timeoutEx.StatusCode, new[] { StatusCode.DeadlineExceeded, StatusCode.Cancelled });

        // 2.14: Kiểm thử chủ động hủy bằng CancellationToken (Bài thực hành 5.2 Bước 12)
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelEx = await Assert.ThrowsAsync<RpcException>(async () =>
            await _grpcClient.CheckStockAsync(
                new CheckStockRequest { OrderId = "ORD-CANCEL", Items = { new StockItem { ProductId = 1, Quantity = 1 } } },
                cancellationToken: cts.Token));
        Assert.Equal(StatusCode.Cancelled, cancelEx.StatusCode);

        // 2.12: Kiểm chứng đủ 4 metric gRPC xuất hiện trên /metrics cho Prometheus
        var metricsBody = await _client.GetStringAsync("/metrics");
        Assert.Contains("grpc_server_handled_total", metricsBody);
        Assert.Contains("grpc_server_handling_seconds", metricsBody);
        Assert.Contains("stock_reserve_total", metricsBody);
        Assert.Contains("stock_active_reservations", metricsBody);
    }
}
