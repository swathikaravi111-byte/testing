using Xunit;
using TimeX.Business.Services;
using TimeX.Data;
using TimeX.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace TimeX.Tests;

public class ReviewWishlistOrderTests
{
    private readonly TimeXDbContext _context;

    public ReviewWishlistOrderTests()
    {
        var options = new DbContextOptionsBuilder<TimeXDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        _context = new TimeXDbContext(options);
    }

    private async Task<Product> AddProductAsync()
    {
        var category = new Category { Name = "Luxury" };
        _context.Categories.Add(category);
        var product = new Product { Name = "Watch", CategoryId = category.Id, Price = 100, Sku = Guid.NewGuid().ToString(), Brand = "B", IsActive = true };
        _context.Products.Add(product);
        await _context.SaveChangesAsync();
        return product;
    }

    [Fact]
    public async Task CreateReview_UpdatesProductAverageAndCount()
    {
        var product = await AddProductAsync();
        var service = new ReviewService(_context);

        await service.CreateReviewAsync(new CreateReviewDto { ProductId = product.Id, UserId = Guid.NewGuid(), Rating = 5 });
        await service.CreateReviewAsync(new CreateReviewDto { ProductId = product.Id, UserId = Guid.NewGuid(), Rating = 2 });

        var updated = await _context.Products.FindAsync(product.Id);
        Assert.Equal(3.5m, updated!.AverageRating);
        Assert.Equal(2, updated.TotalReviews);
    }

    [Fact]
    public async Task UpdateReview_PartialUpdate_KeepsUnsetFieldsAndRecalculatesRating()
    {
        var product = await AddProductAsync();
        var service = new ReviewService(_context);
        var created = await service.CreateReviewAsync(new CreateReviewDto { ProductId = product.Id, UserId = Guid.NewGuid(), Rating = 5, Title = "T", Comment = "C" });

        var result = await service.UpdateReviewAsync(created.Id, new UpdateReviewDto { Rating = 1 });

        Assert.Equal(1, result.Rating);
        Assert.Equal("T", result.Title);
        Assert.Equal("C", result.Comment);
        Assert.Equal(1m, (await _context.Products.FindAsync(product.Id))!.AverageRating);
    }

    [Fact]
    public async Task UpdateReview_NotFound_Throws()
    {
        var service = new ReviewService(_context);
        await Assert.ThrowsAsync<Exception>(() => service.UpdateReviewAsync(Guid.NewGuid(), new UpdateReviewDto()));
    }

    [Fact]
    public async Task DeleteReview_LastReview_ResetsRatingToZero()
    {
        var product = await AddProductAsync();
        var service = new ReviewService(_context);
        var created = await service.CreateReviewAsync(new CreateReviewDto { ProductId = product.Id, UserId = Guid.NewGuid(), Rating = 4 });

        Assert.True(await service.DeleteReviewAsync(created.Id));

        var updated = await _context.Products.FindAsync(product.Id);
        Assert.Equal(0m, updated!.AverageRating);
        Assert.Equal(0, updated.TotalReviews);
    }

    [Fact]
    public async Task DeleteReview_Missing_ReturnsFalse()
    {
        Assert.False(await new ReviewService(_context).DeleteReviewAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task AddToWishlist_Twice_StoresSingleItem()
    {
        var product = await AddProductAsync();
        var userId = Guid.NewGuid();
        var service = new WishlistService(_context);

        await service.AddToWishlistAsync(userId, product.Id);
        await service.AddToWishlistAsync(userId, product.Id);

        Assert.Equal(1, await _context.WishlistItems.CountAsync());
        var wishlist = await service.GetWishlistAsync(userId);
        Assert.Single(wishlist.Items);
        Assert.Equal("Watch", wishlist.Items[0].ProductName);
    }

    [Fact]
    public async Task RemoveFromWishlist_OnlyRemovesThatUsersItem()
    {
        var product = await AddProductAsync();
        var user1 = Guid.NewGuid();
        var user2 = Guid.NewGuid();
        var service = new WishlistService(_context);
        await service.AddToWishlistAsync(user1, product.Id);
        await service.AddToWishlistAsync(user2, product.Id);

        await service.RemoveFromWishlistAsync(user1, product.Id);

        Assert.Empty((await service.GetWishlistAsync(user1)).Items);
        Assert.Single((await service.GetWishlistAsync(user2)).Items);
    }

    [Fact]
    public async Task CreateOrder_EmptyCart_Throws()
    {
        var service = new OrderService(_context);
        var ex = await Assert.ThrowsAsync<Exception>(() => service.CreateOrderAsync(Guid.NewGuid(), new CreateOrderDto()));
        Assert.Equal("Cart is empty", ex.Message);
    }

    [Fact]
    public async Task CreateOrder_ComputesTotalsReservesStockAndClearsCart()
    {
        var product = await AddProductAsync();
        var userId = Guid.NewGuid();
        _context.CartItems.Add(new CartItem { UserId = userId, ProductId = product.Id, Quantity = 3, UnitPrice = 50m });
        _context.Inventory.Add(new Inventory { ProductId = product.Id, Quantity = 10 });
        await _context.SaveChangesAsync();
        var service = new OrderService(_context);

        var order = await service.CreateOrderAsync(userId, new CreateOrderDto { ShippingAddress = "addr" });

        Assert.Equal(150m, order.TotalAmount);
        Assert.Equal(15m, order.TaxAmount);
        Assert.Equal(10m, order.ShippingCost);
        Assert.Equal("Pending", order.Status);
        Assert.Equal(3, (await _context.Inventory.FirstAsync()).ReservedQuantity);
        Assert.Empty(_context.CartItems.Where(c => c.UserId == userId));
    }

    [Fact]
    public async Task CreateOrder_ExplicitShippingCost_IsUsed()
    {
        var product = await AddProductAsync();
        var userId = Guid.NewGuid();
        _context.CartItems.Add(new CartItem { UserId = userId, ProductId = product.Id, Quantity = 1, UnitPrice = 20m });
        await _context.SaveChangesAsync();

        var order = await new OrderService(_context).CreateOrderAsync(userId, new CreateOrderDto { ShippingCost = 0m });

        Assert.Equal(0m, order.ShippingCost);
    }
}
