using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PublishingTracker.Application.Auth.Sso;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Application.Users.Commands;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Infrastructure.Authentication;
using PublishingTracker.Infrastructure.Persistence;
using Xunit;

namespace PublishingTracker.Api.Tests;

// ── Step 7.3: profile-page account linking ─────────────────────────────

internal sealed class FakeCurrentUserService : ICurrentUserService
{
    public int? UserId { get; set; }
    public int? TenantId { get; set; }
}

public sealed class LinkExternalLoginCommandTests : IDisposable
{
    private const string Issuer = "https://accounts.google.com";
    private readonly PublishingTrackerDbContext _context;
    private readonly LinkExternalLoginCommandHandler _handler;

    public LinkExternalLoginCommandTests()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new PublishingTrackerDbContext(options);
        _handler = new LinkExternalLoginCommandHandler(_context, new QueryExecutor(), NullLogger<LinkExternalLoginCommandHandler>.Instance);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private async Task<User> SeedUser(string email = "jane@example.com")
    {
        var user = User.Create(email, "hash", "Jane", "Doe");
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    private static ExternalIdentity Identity(string sub = "sub-1", string? email = "jane@example.com") =>
        new(Issuer, sub, email, EmailVerified: true, "Jane", "Doe");

    [Fact]
    public async Task NewIdentity_LinksToSignedInUser()
    {
        var user = await SeedUser();

        var result = await _handler.Handle(new LinkExternalLoginCommand(user.Id, "google", Identity()), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var link = await _context.UserExternalLogins.SingleAsync();
        Assert.Equal(user.Id, link.UserId);
        Assert.Equal("google", link.Provider);
    }

    [Fact]
    public async Task AlreadyLinkedToSameUser_IsNoOpSuccess()
    {
        var user = await SeedUser();
        await _handler.Handle(new LinkExternalLoginCommand(user.Id, "google", Identity()), CancellationToken.None);

        var result = await _handler.Handle(new LinkExternalLoginCommand(user.Id, "google", Identity()), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task AlreadyLinkedToAnotherUser_IsRefused()
    {
        var owner = await SeedUser("owner@example.com");
        await _handler.Handle(new LinkExternalLoginCommand(owner.Id, "google", Identity()), CancellationToken.None);
        var otherUser = await SeedUser("other@example.com");

        var result = await _handler.Handle(new LinkExternalLoginCommand(otherUser.Id, "google", Identity()), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(LinkExternalLoginErrors.LinkedElsewhere, result.ErrorMessage);
        Assert.Equal(1, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task MissingIssuerOrSubject_IsRefused()
    {
        var user = await SeedUser();

        var result = await _handler.Handle(
            new LinkExternalLoginCommand(user.Id, "google", new ExternalIdentity("", "sub", null, false, null, null)),
            CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(LinkExternalLoginErrors.InvalidIdentity, result.ErrorMessage);
    }

    [Fact]
    public async Task UnknownUser_IsRefused()
    {
        var result = await _handler.Handle(new LinkExternalLoginCommand(999, "google", Identity()), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }
}

public sealed class UnlinkExternalLoginCommandTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;
    private readonly FakeCurrentUserService _currentUser = new();

    public UnlinkExternalLoginCommandTests()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new PublishingTrackerDbContext(options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private UnlinkExternalLoginCommandHandler Handler() =>
        new(_context, new QueryExecutor(), _currentUser, NullLogger<UnlinkExternalLoginCommandHandler>.Instance);

    [Fact]
    public async Task WithPassword_UnlinkingOnlyProvider_Succeeds()
    {
        var user = User.Create("jane@example.com", "hash", "Jane", "Doe");
        _context.Users.Add(user);
        var link = UserExternalLogin.Create(user, "google", "iss", "sub", "jane@example.com");
        _context.Add(link);
        await _context.SaveChangesAsync();
        _currentUser.UserId = user.Id;

        var result = await Handler().Handle(new UnlinkExternalLoginCommand(link.Id), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task SsoOnlyUser_UnlinkingLastProvider_IsBlocked()
    {
        var user = User.CreateExternal("jane@example.com", "Jane", "Doe");
        _context.Users.Add(user);
        var link = UserExternalLogin.Create(user, "google", "iss", "sub", "jane@example.com");
        _context.Add(link);
        await _context.SaveChangesAsync();
        _currentUser.UserId = user.Id;

        var result = await Handler().Handle(new UnlinkExternalLoginCommand(link.Id), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(1, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task SsoOnlyUser_UnlinkingOneOfTwoProviders_Succeeds()
    {
        var user = User.CreateExternal("jane@example.com", "Jane", "Doe");
        _context.Users.Add(user);
        var google = UserExternalLogin.Create(user, "google", "iss-g", "sub-g", "jane@example.com");
        var microsoft = UserExternalLogin.Create(user, "microsoft", "iss-m", "sub-m", "jane@example.com");
        _context.Add(google);
        _context.Add(microsoft);
        await _context.SaveChangesAsync();
        _currentUser.UserId = user.Id;

        var result = await Handler().Handle(new UnlinkExternalLoginCommand(google.Id), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(1, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task UnlinkingAnotherUsersLink_IsRefused()
    {
        var owner = User.CreateExternal("owner@example.com", "Owner", "User");
        var attacker = User.Create("attacker@example.com", "hash", "Attacker", "User");
        _context.Users.Add(owner);
        _context.Users.Add(attacker);
        var link = UserExternalLogin.Create(owner, "google", "iss", "sub", "owner@example.com");
        _context.Add(link);
        await _context.SaveChangesAsync();
        _currentUser.UserId = attacker.Id;

        var result = await Handler().Handle(new UnlinkExternalLoginCommand(link.Id), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal(1, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task Unauthenticated_IsRefused()
    {
        var result = await Handler().Handle(new UnlinkExternalLoginCommand(1), CancellationToken.None);
        Assert.False(result.IsSuccess);
    }
}

public sealed class GetLinkedProvidersQueryTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;
    private readonly FakeCurrentUserService _currentUser = new();

    public GetLinkedProvidersQueryTests()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new PublishingTrackerDbContext(options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private GetLinkedProvidersQueryHandler Handler() =>
        new(_context, new QueryExecutor(), _currentUser);

    [Fact]
    public async Task ReturnsLinkedProvidersAndHasPassword()
    {
        var user = User.Create("jane@example.com", "hash", "Jane", "Doe");
        _context.Users.Add(user);
        _context.Add(UserExternalLogin.Create(user, "google", "iss", "sub", "jane@example.com"));
        await _context.SaveChangesAsync();
        _currentUser.UserId = user.Id;

        var result = await Handler().Handle(new GetLinkedProvidersQuery(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value!.HasPassword);
        var provider = Assert.Single(result.Value!.Providers);
        Assert.Equal("google", provider.Provider);
    }

    [Fact]
    public async Task SsoOnlyUser_ReportsNoPassword()
    {
        var user = User.CreateExternal("jane@example.com", "Jane", "Doe");
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        _currentUser.UserId = user.Id;

        var result = await Handler().Handle(new GetLinkedProvidersQuery(), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.HasPassword);
        Assert.Empty(result.Value!.Providers);
    }
}

public sealed class SetPasswordCommandTests : IDisposable
{
    private readonly PublishingTrackerDbContext _context;
    private readonly FakeCurrentUserService _currentUser = new();

    public SetPasswordCommandTests()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new PublishingTrackerDbContext(options);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private SetPasswordCommandHandler Handler() =>
        new(_context, new QueryExecutor(), _currentUser);

    [Fact]
    public async Task SsoOnlyUser_CanSetPassword()
    {
        var user = User.CreateExternal("jane@example.com", "Jane", "Doe");
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        _currentUser.UserId = user.Id;

        var result = await Handler().Handle(new SetPasswordCommand("NewPass123!"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        var updated = await _context.Users.SingleAsync();
        Assert.True(updated.HasPassword);
    }

    [Fact]
    public async Task UserWithExistingPassword_IsRefused()
    {
        var user = User.Create("jane@example.com", "hash", "Jane", "Doe");
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        _currentUser.UserId = user.Id;

        var result = await Handler().Handle(new SetPasswordCommand("NewPass123!"), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task EmptyPassword_IsRefused()
    {
        var user = User.CreateExternal("jane@example.com", "Jane", "Doe");
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        _currentUser.UserId = user.Id;

        var result = await Handler().Handle(new SetPasswordCommand("   "), CancellationToken.None);

        Assert.False(result.IsSuccess);
    }
}

public sealed class InMemorySsoLinkIntentStoreTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Code_RedeemsOnceToTheIssuedUserId()
    {
        var store = new InMemorySsoLinkIntentStore();
        var code = store.Issue(42);

        Assert.True(store.TryRedeem(code, out var userId));
        Assert.Equal(42, userId);
        Assert.False(store.TryRedeem(code, out _));
    }

    [Fact]
    public void ExpiredCode_IsRejected()
    {
        var clock = new ManualTimeProvider();
        var store = new InMemorySsoLinkIntentStore(clock, TimeSpan.FromSeconds(60));
        var code = store.Issue(1);

        clock.Now += TimeSpan.FromSeconds(61);

        Assert.False(store.TryRedeem(code, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    public void UnknownCode_IsRejected(string code) =>
        Assert.False(new InMemorySsoLinkIntentStore().TryRedeem(code, out _));
}
