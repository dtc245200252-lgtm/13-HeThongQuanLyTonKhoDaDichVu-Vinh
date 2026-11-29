using Inventory.Api.Common;
using Inventory.Api.Contracts;
using Inventory.Api.Data;
using Inventory.Api.Domain;
using Inventory.Api.Repositories;
using Inventory.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Inventory.Tests;

public sealed class RepositoryAndServiceUnitTests : IDisposable
{
    private readonly SqliteConnection _conn;
    private readonly InventoryDbContext _db;
    private readonly ProductService _productSvc;
    private readonly InventoryService _inventorySvc;

    public RepositoryAndServiceUnitTests()
    {
        _conn = new SqliteConnection("DataSource=:memory:");
        _conn.Open();

        var opts = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(_conn)
            .Options;

        _db = new InventoryDbContext(opts);
        _db.Database.EnsureCreated();

        _productSvc = new ProductService(new ProductRepository(_db), NullLogger<ProductService>.Instance);
        _inventorySvc = new InventoryService(new InventoryRepository(_db), NullLogger<InventoryService>.Instance);
    }

    [Fact]
    public async Task CreateProduct_InitializesZeroInventory_AndTrimsFields()
    {
        var created = await _productSvc.CreateAsync(new CreateProductRequest("  SKU-U01 ", "  Chuot Quang  ", 250000m, "  USB  "));

        Assert.Equal("SKU-U01", created.Sku);
        Assert.Equal("Chuot Quang", created.Name);

        var inv = await _inventorySvc.GetByProductIdAsync(created.Id);
        Assert.Equal(0, inv.AvailableQty);
        Assert.Equal(0, inv.ReservedQty);
        Assert.Equal(1, inv.Version);
    }

    [Theory]
    [InlineData("", "Valid Name", 100)]
    [InlineData("SKU-1", "   ", 100)]
    [InlineData("SKU-1", "Valid Name", 0)]
    [InlineData("SKU-1", "Valid Name", -50)]
    public async Task CreateProduct_InvalidInput_ThrowsValidationError400(string sku, string name, decimal price)
    {
        var ex = await Assert.ThrowsAsync<AppException>(() =>
            _productSvc.CreateAsync(new CreateProductRequest(sku, name, price, null)));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, ex.Code);
    }

    [Fact]
    public async Task CreateProduct_DuplicateSku_ThrowsConflict409()
    {
        await _productSvc.CreateAsync(new CreateProductRequest("SKU-DUP", "SP 1", 1000m, null));

        var ex = await Assert.ThrowsAsync<AppException>(() =>
            _productSvc.CreateAsync(new CreateProductRequest("SKU-DUP", "SP 2", 2000m, null)));

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(ErrorCodes.DuplicateSku, ex.Code);
    }

    [Fact]
    public async Task DeleteProduct_WithReservation_ThrowsConflict409()
    {
        var p = await _productSvc.CreateAsync(new CreateProductRequest("SKU-RES", "SP Giu Hang", 5000m, null));
        _db.StockReservations.Add(new StockReservation
        {
            OrderId = "ORD-100",
            ProductId = p.Id,
            Qty = 1,
            Status = "RESERVED"
        });
        await _db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<AppException>(() => _productSvc.DeleteAsync(p.Id));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal(ErrorCodes.ProductHasReservation, ex.Code);
    }

    [Fact]
    public async Task SetAndAdjustInventory_UpdatesVersion_AndRejectsNegativeOrStaleVersion()
    {
        var p = await _productSvc.CreateAsync(new CreateProductRequest("SKU-INV", "Ban Phim", 9000m, null));

        var afterSet = await _inventorySvc.SetQuantityAsync(p.Id, new SetInventoryRequest(20, Version: 1));
        Assert.Equal(20, afterSet.AvailableQty);
        Assert.Equal(2, afterSet.Version);

        var afterAdjust = await _inventorySvc.AdjustQuantityAsync(p.Id, new AdjustInventoryRequest(-5, "Xuat kho kiem ke", Version: 2));
        Assert.Equal(15, afterAdjust.AvailableQty);
        Assert.Equal(15, afterAdjust.TotalQty);
        Assert.Equal(3, afterAdjust.Version);

        var conflictEx = await Assert.ThrowsAsync<AppException>(() =>
            _inventorySvc.AdjustQuantityAsync(p.Id, new AdjustInventoryRequest(5, "Nhap bu", Version: 1)));
        Assert.Equal(409, conflictEx.StatusCode);
        Assert.Equal(ErrorCodes.VersionConflict, conflictEx.Code);

        var negEx = await Assert.ThrowsAsync<AppException>(() =>
            _inventorySvc.AdjustQuantityAsync(p.Id, new AdjustInventoryRequest(-99, "Tru qua so luong", Version: 3)));
        Assert.Equal(400, negEx.StatusCode);
        Assert.Equal(ErrorCodes.NegativeStock, negEx.Code);
    }

    public void Dispose()
    {
        _db.Dispose();
        _conn.Dispose();
    }
}

