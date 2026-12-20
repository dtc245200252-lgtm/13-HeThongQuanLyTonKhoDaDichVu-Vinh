using System.Net;
using Grpc.Core;
using Grpc.Net.Client;
using Grpc.Net.Client.Configuration;
using Grpc.Core.Interceptors;
using Inventory.Grpc.V1;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Order.Api;

namespace Order.Tests;

public sealed class UnitTests
{
    [Theory]
    [InlineData(OrderStatus.PENDING, OrderStatus.CONFIRMED)]
    [InlineData(OrderStatus.PENDING, OrderStatus.REJECTED)]
    [InlineData(OrderStatus.CONFIRMED, OrderStatus.CANCELLED)]
    public void StateMachine_ValidTransitions_Succeed_Task3_3(OrderStatus from, OrderStatus to)
    {
        var order = new OrderEntity { Id = 1, Status = from.ToString() };
        OrderStateMachine.Transition(order, to, to == OrderStatus.REJECTED ? "OUT_OF_STOCK" : null);
        Assert.Equal(to.ToString(), order.Status);
    }

    [Theory]
    [InlineData(OrderStatus.PENDING, OrderStatus.CANCELLED)]
    [InlineData(OrderStatus.CONFIRMED, OrderStatus.REJECTED)]
    [InlineData(OrderStatus.CONFIRMED, OrderStatus.PENDING)]
    [InlineData(OrderStatus.REJECTED, OrderStatus.CONFIRMED)]
    [InlineData(OrderStatus.REJECTED, OrderStatus.CANCELLED)]
    [InlineData(OrderStatus.CANCELLED, OrderStatus.CONFIRMED)]
    public void StateMachine_InvalidTransitions_ThrowConflict409_Task3_3(OrderStatus from, OrderStatus to)
    {
        var order = new OrderEntity { Id = 2, Status = from.ToString() };
        var ex = Assert.Throws<AppException>(() => OrderStateMachine.Transition(order, to));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(OrderErrorCodes.InvalidStateTransition, ex.Code);
    }

    [Fact]
    public void ValidateAndMergeInput_MergesDuplicateProducts_AndSortsById_Task3_4()
    {
        var req = new CreateOrderRequest("  CUST-101  ",
        [
            new CreateOrderItemRequest(5, 2),
            new CreateOrderItemRequest(1, 3),
            new CreateOrderItemRequest(5, 4)
        ]);

        var (customerId, merged) = OrderService.ValidateAndMergeInput(req);

        Assert.Equal("CUST-101", customerId);
        Assert.Equal(2, merged.Count);
        Assert.Equal((1L, 3), merged[0]);
        Assert.Equal((5L, 6), merged[1]);
    }

    [Fact]
    public async Task GrpcClient_PropagatesTraceId_RetriesUnavailable_AndEnforcesDeadline_Task3_5()
    {
        var mockState = new MockInventoryGrpcState();
        await using var mockServer = await StartMockGrpcServerAsync(mockState);

        using var channel = GrpcChannel.ForAddress(mockServer.Address, new GrpcChannelOptions
        {
            MaxRetryAttempts = 3,
            ServiceConfig = new ServiceConfig
            {
                MethodConfigs =
                {
                    new MethodConfig
                    {
                        Names = { MethodName.Default },
                        RetryPolicy = new RetryPolicy
                        {
                            MaxAttempts = 3,
                            InitialBackoff = TimeSpan.FromMilliseconds(50),
                            MaxBackoff = TimeSpan.FromMilliseconds(150),
                            BackoffMultiplier = 2,
                            RetryableStatusCodes = { StatusCode.Unavailable }
                        }
                    }
                }
            }
        });

        var invoker = channel.Intercept(new TracePropagationGrpcInterceptor());
        var client = new InventoryService.InventoryServiceClient(invoker);

        var retryConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["InventoryGrpc:DeadlineMs"] = "2500" })
            .Build();
        var gateway = new GrpcInventoryGateway(client, retryConfig);

        // 1. Giả lập lỗi mạng UNAVAILABLE ở lần đầu -> Client tự retry lần 2 thành công & truyền đúng x-trace-id
        TraceContext.TraceId = "trace-mock-s3-001";
        mockState.RemainingUnavailableFailures = 1;

        var checkResp = await gateway.CheckStockAsync("PRECHK-1", [(1L, 2)]);
        Assert.True(checkResp.Success);
        Assert.Equal(2, mockState.CheckAttempts);
        Assert.Equal("trace-mock-s3-001", mockState.LastReceivedTraceId);

        // 2. Giả lập xử lý chậm quá Deadline 150ms (trên kết nối đã khởi động sẵn) -> ném DeadlineExceeded
        var tightDeadlineConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["InventoryGrpc:DeadlineMs"] = "150" })
            .Build();
        var tightGateway = new GrpcInventoryGateway(client, tightDeadlineConfig);
        mockState.ArtificialDelayMs = 600;
        var dlEx = await Assert.ThrowsAsync<RpcException>(() =>
            tightGateway.CheckStockAsync("PRECHK-SLOW", [(1L, 1)]));
        Assert.Equal(StatusCode.DeadlineExceeded, dlEx.StatusCode);
    }

    private static async Task<RunningMockServer> StartMockGrpcServerAsync(MockInventoryGrpcState state)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.ConfigureKestrel(opt =>
            opt.Listen(IPAddress.Loopback, 0, lo => lo.Protocols = HttpProtocols.Http2));
        builder.Services.AddSingleton(state);
        builder.Services.AddGrpc();

        var app = builder.Build();
        app.MapGrpcService<MockInventoryGrpcService>();
        await app.StartAsync();

        var address = app.Urls.Single();
        return new RunningMockServer(app, address);
    }

    private sealed class RunningMockServer(WebApplication app, string address) : IAsyncDisposable
    {
        public string Address { get; } = address;
        public async ValueTask DisposeAsync()
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}

public sealed class MockInventoryGrpcState
{
    public int RemainingUnavailableFailures { get; set; }
    public int RemainingReserveUnavailableFailures { get; set; }
    public int ReleaseCalls { get; set; }
    public string? LastReleasedOrderId { get; set; }
    public int ArtificialDelayMs { get; set; }
    public int CheckAttempts { get; set; }
    public string? LastReceivedTraceId { get; set; }
    public string? LastReservedOrderId { get; set; }
    public Dictionary<long, (string Sku, decimal Price, int Available)> Catalog { get; } = new()
    {
        [1] = ("SKU-LAP-001", 21_500_000m, 15),
        [4] = ("SKU-MON-004", 6_450_000m, 25)
    };
}

public sealed class MockInventoryGrpcService(MockInventoryGrpcState state) : InventoryService.InventoryServiceBase
{
    public override async Task<CheckStockResponse> CheckStock(CheckStockRequest request, ServerCallContext context)
    {
        state.CheckAttempts++;
        state.LastReceivedTraceId = context.RequestHeaders.GetValue("x-trace-id");

        if (state.RemainingUnavailableFailures > 0)
        {
            state.RemainingUnavailableFailures--;
            throw new RpcException(new Status(StatusCode.Unavailable, "Simulated transient outage"));
        }

        if (state.ArtificialDelayMs > 0)
        {
            await Task.Delay(state.ArtificialDelayMs, context.CancellationToken);
        }

        var resp = new CheckStockResponse { Success = true, Reason = "OK" };
        foreach (var item in request.Items)
        {
            if (!state.Catalog.TryGetValue(item.ProductId, out var entry))
                throw new RpcException(new Status(StatusCode.NotFound, $"Missing product {item.ProductId}"));

            resp.Quotes.Add(new ItemQuote
            {
                ProductId = item.ProductId,
                Sku = entry.Sku,
                ProductName = entry.Sku,
                UnitPrice = (double)entry.Price,
                AvailableQty = entry.Available
            });

            if (entry.Available < item.Quantity)
            {
                resp.Success = false;
                resp.Reason = "INSUFFICIENT_STOCK";
                resp.Shortages.Add(new StockShortage
                {
                    ProductId = item.ProductId,
                    Sku = entry.Sku,
                    RequestedQty = item.Quantity,
                    AvailableQty = entry.Available
                });
            }
        }
        return resp;
    }

    public override Task<ReserveStockResponse> ReserveStock(ReserveStockRequest request, ServerCallContext context)
    {
        state.LastReceivedTraceId = context.RequestHeaders.GetValue("x-trace-id");
        state.LastReservedOrderId = request.OrderId;

        if (state.RemainingReserveUnavailableFailures > 0)
        {
            state.RemainingReserveUnavailableFailures--;
            throw new RpcException(new Status(StatusCode.Unavailable, "Simulated Inventory outage at ReserveStock"));
        }

        foreach (var item in request.Items)
        {
            var entry = state.Catalog[item.ProductId];
            if (entry.Available < item.Quantity)
                throw new RpcException(new Status(StatusCode.FailedPrecondition, "Insufficient stock"));
            state.Catalog[item.ProductId] = (entry.Sku, entry.Price, entry.Available - item.Quantity);
        }

        return Task.FromResult(new ReserveStockResponse { Success = true, Reason = "RESERVED" });
    }

    public override Task<ListProductsResponse> ListProducts(ListProductsRequest request, ServerCallContext context)
    {
        var rows = state.Catalog
            .Where(kv => string.IsNullOrEmpty(request.Keyword)
                         || kv.Value.Sku.Contains(request.Keyword, StringComparison.OrdinalIgnoreCase))
            .Where(kv => !request.InStockOnly || kv.Value.Available > 0)
            .OrderBy(kv => kv.Key)
            .ToList();

        var resp = new ListProductsResponse
        {
            Page = request.Page,
            PageSize = request.PageSize,
            TotalItems = rows.Count,
            TotalPages = rows.Count == 0 ? 0 : 1
        };
        resp.Items.AddRange(rows.Select(kv => new ProductStock
        {
            ProductId = kv.Key,
            Sku = kv.Value.Sku,
            Name = kv.Value.Sku,
            Price = (double)kv.Value.Price,
            AvailableQty = kv.Value.Available
        }));
        return Task.FromResult(resp);
    }

    public override Task<ReleaseStockResponse> ReleaseStock(ReleaseStockRequest request, ServerCallContext context)
    {
        state.ReleaseCalls++;
        state.LastReleasedOrderId = request.OrderId;
        return Task.FromResult(new ReleaseStockResponse { Success = true, ReleasedItems = 1, Reason = "RELEASED" });
    }
}

