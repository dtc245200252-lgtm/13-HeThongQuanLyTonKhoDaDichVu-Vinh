using Grpc.Core;
using Grpc.Core.Interceptors;
using Inventory.Grpc.V1;

namespace Order.Api;

// 3.5: Client Interceptor tự động truyền x-trace-id & x-order-id sang Inventory Service
public sealed class TracePropagationGrpcInterceptor : Interceptor
{
    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
        TRequest request,
        ClientInterceptorContext<TRequest, TResponse> context,
        AsyncUnaryCallContinuation<TRequest, TResponse> continuation)
    {
        var headers = context.Options.Headers ?? new Metadata();
        if (headers.Get("x-trace-id") is null && !string.IsNullOrWhiteSpace(TraceContext.TraceId))
        {
            headers.Add("x-trace-id", TraceContext.TraceId);
        }
        if (headers.Get("x-order-id") is null && !string.IsNullOrWhiteSpace(TraceContext.OrderId))
        {
            headers.Add("x-order-id", TraceContext.OrderId!);
        }

        var nextContext = new ClientInterceptorContext<TRequest, TResponse>(
            context.Method,
            context.Host,
            context.Options.WithHeaders(headers));

        return continuation(request, nextContext);
    }
}

public interface IInventoryGateway
{
    Task<CheckStockResponse> CheckStockAsync(string orderRef, IReadOnlyList<(long ProductId, int Quantity)> items, CancellationToken ct = default);
    Task<ReserveStockResponse> ReserveStockAsync(string orderKey, IReadOnlyList<(long ProductId, int Quantity)> items, CancellationToken ct = default);
    Task<ReleaseStockResponse> ReleaseStockAsync(string orderKey, string reason, CancellationToken ct = default);
    Task<ListProductsResponse> ListProductsAsync(int page, int pageSize, string? keyword, bool inStockOnly, string? sort = null, CancellationToken ct = default);
}

// 3.5: gRPC Client Gateway áp dụng Deadline 2-3 giây cho mọi lời gọi tới Inventory
public sealed class GrpcInventoryGateway(
    InventoryService.InventoryServiceClient client,
    IConfiguration config) : IInventoryGateway
{
    private readonly int _deadlineMs = config.GetValue("InventoryGrpc:DeadlineMs", 2500);

    public async Task<ListProductsResponse> ListProductsAsync(
        int page,
        int pageSize,
        string? keyword,
        bool inStockOnly,
        string? sort = null,
        CancellationToken ct = default)
    {
        var req = new ListProductsRequest
        {
            Page = page,
            PageSize = pageSize,
            Keyword = keyword ?? string.Empty,
            InStockOnly = inStockOnly,
            Sort = sort ?? string.Empty
        };

        return await client.ListProductsAsync(
            req,
            deadline: DateTime.UtcNow.AddMilliseconds(_deadlineMs),
            cancellationToken: ct);
    }

    public async Task<CheckStockResponse> CheckStockAsync(
        string orderRef,
        IReadOnlyList<(long ProductId, int Quantity)> items,
        CancellationToken ct = default)
    {
        var req = new CheckStockRequest { OrderId = orderRef };
        req.Items.AddRange(items.Select(i => new StockItem { ProductId = i.ProductId, Quantity = i.Quantity }));

        return await client.CheckStockAsync(
            req,
            deadline: DateTime.UtcNow.AddMilliseconds(_deadlineMs),
            cancellationToken: ct);
    }

    public async Task<ReserveStockResponse> ReserveStockAsync(
        string orderKey,
        IReadOnlyList<(long ProductId, int Quantity)> items,
        CancellationToken ct = default)
    {
        var req = new ReserveStockRequest { OrderId = orderKey };
        req.Items.AddRange(items.Select(i => new StockItem { ProductId = i.ProductId, Quantity = i.Quantity }));

        return await client.ReserveStockAsync(
            req,
            deadline: DateTime.UtcNow.AddMilliseconds(_deadlineMs),
            cancellationToken: ct);
    }

    public async Task<ReleaseStockResponse> ReleaseStockAsync(
        string orderKey,
        string reason,
        CancellationToken ct = default)
    {
        var req = new ReleaseStockRequest { OrderId = orderKey, Reason = reason };
        return await client.ReleaseStockAsync(
            req,
            deadline: DateTime.UtcNow.AddMilliseconds(_deadlineMs),
            cancellationToken: ct);
    }
}

