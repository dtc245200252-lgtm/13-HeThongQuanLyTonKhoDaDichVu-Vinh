using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Order.Api;
using Testcontainers.PostgreSql;

namespace Order.Tests;

public sealed class IntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine")
        .WithDatabase("order_test_db")
        .WithUsername("order_test_user")
        .WithPassword("order_test_pass")
        .Build();

    private readonly MockInventoryGrpcState _mockState = new();
    private WebApplication _mockGrpcApp = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        var grpcBuilder = WebApplication.CreateBuilder();
        grpcBuilder.WebHost.ConfigureKestrel(opt =>
            opt.Listen(IPAddress.Loopback, 0, lo => lo.Protocols = HttpProtocols.Http2));
        grpcBuilder.Services.AddSingleton(_mockState);
        grpcBuilder.Services.AddGrpc();
        _mockGrpcApp = grpcBuilder.Build();
        _mockGrpcApp.MapGrpcService<MockInventoryGrpcService>();
        await _mockGrpcApp.StartAsync();
        var grpcUrl = _mockGrpcApp.Urls.Single();

        var connStr = $"{_postgres.GetConnectionString()};Maximum Pool Size=50";
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:OrderDb", connStr);
            builder.UseSetting("InventoryGrpc:Address", grpcUrl);
            builder.UseSetting("Database:AutoMigrate", "true");
        });

        _client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        await _mockGrpcApp.StopAsync();
        await _mockGrpcApp.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task GetProducts_ViaOrderApi_ReturnsStockFromInventoryGrpc_AndValidatesPaging_BriefApiGetProducts()
    {
        // Client chỉ nói chuyện với Order API: GET /products -> Order Service -> gRPC ListProducts -> Inventory
        var all = await _client.GetFromJsonAsync<ProductListResponse>("/products?page=1&pageSize=10");
        Assert.NotNull(all);
        Assert.Equal(2, all.TotalItems);
        var laptop = all.Items.Single(p => p.ProductId == 1);
        Assert.Equal("SKU-LAP-001", laptop.Sku);
        Assert.Equal(21_500_000m, laptop.Price);
        Assert.Equal(15, laptop.AvailableQty);

        var filtered = await _client.GetFromJsonAsync<ProductListResponse>("/products?keyword=mon");
        Assert.Equal("SKU-MON-004", filtered!.Items.Single().Sku);

        var bad = await _client.GetAsync("/products?page=1&pageSize=500");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_MergesDuplicates_CapturesUnitPrice_ReservesWithIdempotentKey_AndConfirms_Tasks3_4_To_3_8()
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/orders")
        {
            Content = JsonContent.Create(new CreateOrderRequest("CUST-ICTU-01",
            [
                new CreateOrderItemRequest(1, 2),
                new CreateOrderItemRequest(4, 2),
                new CreateOrderItemRequest(1, 1) // Trùng product_id=1 -> phải gộp thành quantity=3
            ]))
        };
        req.Headers.Add("X-Trace-Id", "trace-s3-order-01");

        var resp = await _client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        Assert.Equal("trace-s3-order-01", resp.Headers.GetValues("X-Trace-Id").Single());
        Assert.NotNull(resp.Headers.Location);

        var created = await resp.Content.ReadFromJsonAsync<OrderResponse>();
        Assert.NotNull(created);
        Assert.Equal(1, created.OrderId);
        Assert.Equal("ORD-1", created.ReservationKey);
        Assert.Equal("CONFIRMED", created.Status);
        Assert.Equal(2, created.Items.Count);

        // Kiểm chứng chụp giá tại thời điểm đặt & tính total_amount: 3 * 21,500,000 + 2 * 6,450,000 = 77,400,000
        Assert.Equal(77_400_000m, created.TotalAmount);
        Assert.Equal("ORD-1", _mockState.LastReservedOrderId);
        Assert.Equal("trace-s3-order-01", _mockState.LastReceivedTraceId);

        // Kiểm chứng dữ liệu lưu bền vững trong Order DB qua GET /orders/1
        var fetched = await _client.GetFromJsonAsync<OrderResponse>($"/orders/{created.OrderId}");
        Assert.NotNull(fetched);
        Assert.Equal("CONFIRMED", fetched.Status);
        Assert.Equal(77_400_000m, fetched.TotalAmount);
        Assert.Equal(3, fetched.Items.Single(i => i.ProductId == 1).Quantity);

        // Kiểm chứng Health & OpenAPI
        var healthResp = await _client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);

        var openApiResp = await _client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResp.StatusCode);
    }
}

