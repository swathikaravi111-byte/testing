using Xunit;
using TimeX.Business.Services;
using TimeX.Data;
using TimeX.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace TimeX.Tests;

public class CartOrderServiceTests
{
    private readonly TimeXDbContext _context;
    private readonly CartService _cartService;
    private readonly OrderService _orderService;

    public CartOrderServiceTests()
    {
        var options = new DbContextOptionsBuilder<TimeXDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        _context = new TimeXDbContext(options);
        _cartService = new CartService(_context);
        _orderService = new OrderService(_context);
    }

    private async Task<Product> AddProductAsync(decimal price)
    {
        var category = new Category { Name = "Luxury" };
        _context.Categories.Add(category);
        var product = new Product { Name = "Watch", Price = price, CategoryId = category.Id, IsActive = true };
        _context.Products.Add(product);
        await _context.SaveChangesAsync();
        return product;
    }

    [Fact]
    public async Task AddToCartAsync_NewItem_ShouldUseProductPrice()
    {
        var product = await AddProductAsync(100m);
        var userId = Guid.NewGuid();

        var result = await _cartService.AddToCartAsync(userId, product.Id, 2);

        Assert.Equal(2, result.Quantity);
        Assert.Equal(100m, result.UnitPrice);
        Assert.Equal(200m, result.TotalPrice);
    }

    [Fact]
    public async Task AddToCartAsync_ExistingItem_ShouldIncrementQuantity()
    {
        var product = await AddProductAsync(50m);
        var userId = Guid.NewGuid();

        await _cartService.AddToCartAsync(userId, product.Id, 1);
        var result = await _cartService.AddToCartAsync(userId, product.Id, 3);

        Assert.Equal(4, result.Quantity);
        Assert.Equal(1, await _context.CartItems.CountAsync());
    }

    [Fact]
    public async Task AddToCartAsync_UnknownProduct_ShouldThrow()
    {
        await Assert.ThrowsAsync<Exception>(() =>
            _cartService.AddToCartAsync(Guid.NewGuid(), Guid.NewGuid(), 1));
    }

    [Fact]
    public async Task GetCartAsync_ShouldSumTotalAndIgnoreOtherUsers()
    {
        var product = await AddProductAsync(10m);
        var userId = Guid.NewGuid();
        await _cartService.AddToCartAsync(userId, product.Id, 3);
        await _cartService.AddToCartAsync(Guid.NewGuid(), product.Id, 5);

        var cart = await _cartService.GetCartAsync(userId);

        Assert.Single(cart.Items);
        Assert.Equal(30m, cart.TotalPrice);
    }

    [Fact]
    public async Task UpdateCartItemAsync_UnknownItem_ShouldThrow()
    {
        await Assert.ThrowsAsync<Exception>(() => _cartService.UpdateCartItemAsync(Guid.NewGuid(), 2));
    }

    [Fact]
    public async Task RemoveFromCartAsync_UnknownItem_ShouldReturnFalse()
    {
        Assert.False(await _cartService.RemoveFromCartAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ClearCartAsync_ShouldRemoveOnlyUsersItems()
    {
        var product = await AddProductAsync(10m);
        var userId = Guid.NewGuid();
        await _cartService.AddToCartAsync(userId, product.Id, 1);
        await _cartService.AddToCartAsync(Guid.NewGuid(), product.Id, 1);

        await _cartService.ClearCartAsync(userId);

        Assert.Equal(1, await _context.CartItems.CountAsync());
    }

    [Fact]
    public async Task UpdateOrderStatusAsync_Shipped_ShouldSetShippedAt()
    {
        var order = new Order { OrderNumber = "ORD-1", UserId = Guid.NewGuid() };
        _context.Orders.Add(order);
        await _context.SaveChangesAsync();

        var result = await _orderService.UpdateOrderStatusAsync(order.Id, OrderStatus.Shipped);

        Assert.Equal("Shipped", result.Status);
        Assert.NotNull((await _context.Orders.FindAsync(order.Id))!.ShippedAt);
    }

    [Fact]
    public async Task UpdateOrderStatusAsync_Delivered_ShouldSetDeliveredAt()
    {
        var order = new Order { OrderNumber = "ORD-2", UserId = Guid.NewGuid() };
        _context.Orders.Add(order);
        await _context.SaveChangesAsync();

        await _orderService.UpdateOrderStatusAsync(order.Id, OrderStatus.Delivered);

        Assert.NotNull((await _context.Orders.FindAsync(order.Id))!.DeliveredAt);
    }

    [Fact]
    public async Task UpdateOrderStatusAsync_UnknownOrder_ShouldThrow()
    {
        await Assert.ThrowsAsync<Exception>(() =>
            _orderService.UpdateOrderStatusAsync(Guid.NewGuid(), OrderStatus.Shipped));
    }

    [Fact]
    public async Task GetOrderByIdAsync_UnknownOrder_ShouldThrow()
    {
        await Assert.ThrowsAsync<Exception>(() => _orderService.GetOrderByIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task AdminService_GetDashboardAsync_ShouldSumRevenue()
    {
        _context.Orders.Add(new Order { OrderNumber = "A", UserId = Guid.NewGuid(), TotalAmount = 100m });
        _context.Orders.Add(new Order { OrderNumber = "B", UserId = Guid.NewGuid(), TotalAmount = 50m });
        await _context.SaveChangesAsync();

        var dashboard = await new AdminService(_context).GetDashboardAsync();

        Assert.Equal(2, dashboard.TotalOrders);
        Assert.Equal(150m, dashboard.TotalRevenue);
    }
}
