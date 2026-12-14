using Xunit;
using TimeX.Business.Services;
using TimeX.Data;
using TimeX.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace TimeX.Tests;

public class UserInventoryChatbotTests
{
    private readonly TimeXDbContext _context;

    public UserInventoryChatbotTests()
    {
        var options = new DbContextOptionsBuilder<TimeXDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _context = new TimeXDbContext(options);
    }

    private async Task<User> AddUserAsync()
    {
        var user = new User
        {
            Email = "a@b.com", FirstName = "Ann", LastName = "Lee", PhoneNumber = "111",
            Address = "1 St", City = "Town", PostalCode = "1", Country = "US", PasswordHash = "x"
        };
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task GetUserProfile_UnknownUser_Throws()
    {
        var service = new UserService(_context);
        var ex = await Assert.ThrowsAsync<Exception>(() => service.GetUserProfileAsync(Guid.NewGuid()));
        Assert.Equal("User not found", ex.Message);
    }

    [Fact]
    public async Task UpdateUserProfile_OnlyChangesProvidedFields()
    {
        var user = await AddUserAsync();
        var service = new UserService(_context);

        var result = await service.UpdateUserProfileAsync(user.Id, new UpdateUserProfileDto { City = "Paris" });

        Assert.Equal("Paris", result.City);
        Assert.Equal("Ann", result.FirstName);
        Assert.Equal("1 St", result.Address);
        Assert.Equal("a@b.com", result.Email);
    }

    [Fact]
    public async Task UpdateUserProfile_UnknownUser_Throws()
    {
        var service = new UserService(_context);
        await Assert.ThrowsAsync<Exception>(() => service.UpdateUserProfileAsync(Guid.NewGuid(), new UpdateUserProfileDto()));
    }

    [Fact]
    public async Task Inventory_GetReturnsAvailableQuantity()
    {
        var productId = Guid.NewGuid();
        _context.Inventory.Add(new Inventory { ProductId = productId, Quantity = 10, ReservedQuantity = 3 });
        await _context.SaveChangesAsync();

        var dto = await new InventoryService(_context).GetInventoryAsync(productId);

        Assert.Equal(7, dto.AvailableQuantity);
    }

    [Fact]
    public async Task Inventory_GetMissing_Throws()
    {
        await Assert.ThrowsAsync<Exception>(() => new InventoryService(_context).GetInventoryAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task Inventory_UpdateMissing_ReturnsFalse()
    {
        Assert.False(await new InventoryService(_context).UpdateInventoryAsync(Guid.NewGuid(), 5));
    }

    [Fact]
    public async Task Inventory_UpdateExisting_SetsQuantity()
    {
        var productId = Guid.NewGuid();
        _context.Inventory.Add(new Inventory { ProductId = productId, Quantity = 10 });
        await _context.SaveChangesAsync();

        Assert.True(await new InventoryService(_context).UpdateInventoryAsync(productId, 4));
        Assert.Equal(4, (await _context.Inventory.FirstAsync(i => i.ProductId == productId)).Quantity);
    }

    [Theory]
    [InlineData("Can you RECOMMEND something", "recommend a watch")]
    [InlineData("what is the price?", "ranging from")]
    [InlineData("luxury please", "Rolex")]
    [InlineData("sports watch", "Tag Heuer")]
    [InlineData("hello", "perfect watch")]
    public async Task Chatbot_RepliesByKeywordAndPersists(string message, string expectedFragment)
    {
        var userId = Guid.NewGuid();
        var result = await new ChatbotService(_context).SendMessageAsync(userId, message);

        Assert.Contains(expectedFragment, result.Response, StringComparison.OrdinalIgnoreCase);
        var saved = await _context.ChatMessages.SingleAsync();
        Assert.Equal(userId, saved.UserId);
        Assert.Equal(message, saved.UserMessage);
    }

    [Fact]
    public async Task Chatbot_RecommendTakesPriorityOverPrice()
    {
        var result = await new ChatbotService(_context).SendMessageAsync(Guid.NewGuid(), "recommend by price");
        Assert.Contains("recommend", result.Response, StringComparison.OrdinalIgnoreCase);
    }
}
