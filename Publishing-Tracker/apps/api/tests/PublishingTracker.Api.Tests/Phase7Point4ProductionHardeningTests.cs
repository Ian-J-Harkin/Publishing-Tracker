using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using PublishingTracker.Api.Endpoints;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Infrastructure.Authentication;
using PublishingTracker.Infrastructure.Persistence;
using Xunit;

namespace PublishingTracker.Api.Tests;

// ── Step 7.4: shared, database-backed SSO code stores ──────────────────

internal sealed class ManualTimeProvider : TimeProvider
{
    public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => Now;
}

public sealed class DbSsoCodeStoreTests : IDisposable
{
    private readonly string _dbName = Guid.NewGuid().ToString();
    private readonly PublishingTrackerDbContext _context;
    private static readonly AuthResponse Response = new() { Token = "t", Email = "e@example.com", FirstName = "A", LastName = "B" };

    public DbSsoCodeStoreTests()
    {
        _context = NewContext();
    }

    private PublishingTrackerDbContext NewContext() =>
        new(new DbContextOptionsBuilder<PublishingTrackerDbContext>().UseInMemoryDatabase(_dbName).Options);

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public void Code_RedeemsOnceWithEquivalentPayload()
    {
        var store = new DbSsoCodeStore(_context);
        var code = store.Issue(Response);

        Assert.True(store.TryRedeem(code, out var first));
        Assert.Equal(Response.Token, first!.Token);
        Assert.Equal(Response.Email, first.Email);
        Assert.False(store.TryRedeem(code, out _));
    }

    [Fact]
    public void Code_IsUrlSafeAndUnique()
    {
        var store = new DbSsoCodeStore(_context);
        var a = store.Issue(Response);
        var b = store.Issue(Response);

        Assert.NotEqual(a, b);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a);
    }

    [Fact]
    public void ExpiredCode_IsRejected()
    {
        var clock = new ManualTimeProvider();
        var store = new DbSsoCodeStore(_context, clock);
        var code = store.Issue(Response);

        clock.Now += TimeSpan.FromSeconds(61);

        Assert.False(store.TryRedeem(code, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    public void UnknownCode_IsRejected(string code) =>
        Assert.False(new DbSsoCodeStore(_context).TryRedeem(code, out _));

    [Fact]
    public void PersistsAcrossSeparateDbContextInstances_SharingTheSameDatabase()
    {
        // Simulates two API instances behind a load balancer, sharing one database.
        using var issuerContext = NewContext();
        var code = new DbSsoCodeStore(issuerContext).Issue(Response);

        using var redeemerContext = NewContext();
        Assert.True(new DbSsoCodeStore(redeemerContext).TryRedeem(code, out var response));
        Assert.Equal(Response.Token, response!.Token);
    }
}

public sealed class DbSsoLinkIntentStoreTests : IDisposable
{
    private readonly string _dbName = Guid.NewGuid().ToString();
    private readonly PublishingTrackerDbContext _context;

    public DbSsoLinkIntentStoreTests()
    {
        _context = NewContext();
    }

    private PublishingTrackerDbContext NewContext() =>
        new(new DbContextOptionsBuilder<PublishingTrackerDbContext>().UseInMemoryDatabase(_dbName).Options);

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    [Fact]
    public void Code_RedeemsOnceToTheIssuedUserId()
    {
        var store = new DbSsoLinkIntentStore(_context);
        var code = store.Issue(42);

        Assert.True(store.TryRedeem(code, out var userId));
        Assert.Equal(42, userId);
        Assert.False(store.TryRedeem(code, out _));
    }

    [Fact]
    public void ExpiredCode_IsRejected()
    {
        var clock = new ManualTimeProvider();
        var store = new DbSsoLinkIntentStore(_context, clock);
        var code = store.Issue(1);

        clock.Now += TimeSpan.FromSeconds(61);

        Assert.False(store.TryRedeem(code, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    public void UnknownCode_IsRejected(string code) =>
        Assert.False(new DbSsoLinkIntentStore(_context).TryRedeem(code, out _));

    [Fact]
    public void PersistsAcrossSeparateDbContextInstances_SharingTheSameDatabase()
    {
        using var issuerContext = NewContext();
        var code = new DbSsoLinkIntentStore(issuerContext).Issue(7);

        using var redeemerContext = NewContext();
        Assert.True(new DbSsoLinkIntentStore(redeemerContext).TryRedeem(code, out var userId));
        Assert.Equal(7, userId);
    }
}

// ── Step 7.4: rate limiting on the unauthenticated SSO entry points ────

public sealed class SsoRateLimitingTests : IClassFixture<SsoTestWebAppFactory>
{
    private readonly SsoTestWebAppFactory _factory;

    public SsoRateLimitingTests(SsoTestWebAppFactory factory) => _factory = factory;

    [Fact]
    public async Task Exchange_ExceedingTheLimit_Returns429()
    {
        // The policy permits 10 requests/minute per client IP; the in-process test client shares one IP.
        var client = _factory.CreateClient();
        HttpResponseMessage? last = null;
        for (var i = 0; i < 11; i++)
            last = await client.PostAsJsonAsync("/api/auth/sso/exchange", new SsoExchangeRequest("bogus"));

        Assert.Equal(HttpStatusCode.TooManyRequests, last!.StatusCode);
    }
}
