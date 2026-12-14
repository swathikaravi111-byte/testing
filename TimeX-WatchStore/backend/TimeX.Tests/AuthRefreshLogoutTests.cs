using Xunit;
using Moq;
using TimeX.Business.Services;
using TimeX.Data;
using TimeX.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace TimeX.Tests;

public class AuthRefreshLogoutTests
{
    private readonly TimeXDbContext _context;
    private readonly AuthService _authService;

    public AuthRefreshLogoutTests()
    {
        var options = new DbContextOptionsBuilder<TimeXDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _context = new TimeXDbContext(options);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["JwtSettings:Secret"] = "test-secret-key-that-is-at-least-32-bytes-long!",
                ["JwtSettings:Issuer"] = "TimeX",
                ["JwtSettings:Audience"] = "TimeX"
            })
            .Build();
        _authService = new AuthService(_context, config);
    }

    private async Task<User> AddUser(string? refreshToken = null, DateTime? expiry = null, bool active = true)
    {
        var user = new User
        {
            Email = "u@example.com",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("Password@123"),
            FirstName = "A",
            LastName = "B",
            IsActive = active,
            RefreshToken = refreshToken,
            RefreshTokenExpiryTime = expiry
        };
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task RegisterAsync_WithoutConfiguredSecret_FailsBecauseFallbackKeyTooShort()
    {
        // Documents a bug: the hard-coded fallback secret is shorter than HS256 requires.
        var svc = new AuthService(_context, new ConfigurationBuilder().Build());

        var result = await svc.RegisterAsync(new RegisterRequest { Email = "n@example.com", Password = "Password@123", FirstName = "N", LastName = "O" });

        Assert.False(result.IsSuccess);
        Assert.Contains("Registration failed", result.Message);
    }

    [Fact]
    public async Task LoginAsync_InactiveUser_ShouldFail()
    {
        await AddUser(active: false);

        var result = await _authService.LoginAsync(new LoginRequest { Email = "u@example.com", Password = "Password@123" });

        Assert.False(result.IsSuccess);
        Assert.Contains("inactive", result.Message);
        Assert.Null(result.Token);
    }

    [Fact]
    public async Task LoginAsync_UnknownEmail_ShouldFail()
    {
        var result = await _authService.LoginAsync(new LoginRequest { Email = "nobody@example.com", Password = "x" });

        Assert.False(result.IsSuccess);
        Assert.Equal("Invalid email or password", result.Message);
    }

    [Fact]
    public async Task RefreshTokenAsync_ValidToken_ShouldRotateToken()
    {
        await AddUser("old-token", DateTime.UtcNow.AddDays(1));

        var result = await _authService.RefreshTokenAsync("old-token");

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Token);
        Assert.NotEqual("old-token", result.RefreshToken);
        Assert.Null(await _context.Users.FirstOrDefaultAsync(u => u.RefreshToken == "old-token"));
    }

    [Fact]
    public async Task RefreshTokenAsync_ExpiredToken_ShouldFail()
    {
        await AddUser("expired", DateTime.UtcNow.AddMinutes(-1));

        var result = await _authService.RefreshTokenAsync("expired");

        Assert.False(result.IsSuccess);
        Assert.Contains("expired", result.Message);
    }

    [Fact]
    public async Task RefreshTokenAsync_UnknownToken_ShouldFail()
    {
        await AddUser("real", DateTime.UtcNow.AddDays(1));

        var result = await _authService.RefreshTokenAsync("fake");

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task LogoutAsync_ExistingUser_ClearsRefreshToken()
    {
        var user = await AddUser("tok", DateTime.UtcNow.AddDays(1));

        Assert.True(await _authService.LogoutAsync(user.Id));

        var stored = await _context.Users.FindAsync(user.Id);
        Assert.Null(stored!.RefreshToken);
        Assert.Null(stored.RefreshTokenExpiryTime);
    }

    [Fact]
    public async Task LogoutAsync_UnknownUser_ReturnsFalse()
    {
        Assert.False(await _authService.LogoutAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task RefreshTokenAsync_InactiveUser_IsStillRefreshed()
    {
        // Documents a gap: refresh does not check IsActive, so a deactivated user keeps access.
        await AddUser("tok", DateTime.UtcNow.AddDays(1), active: false);

        var result = await _authService.RefreshTokenAsync("tok");

        Assert.True(result.IsSuccess);
    }
}
