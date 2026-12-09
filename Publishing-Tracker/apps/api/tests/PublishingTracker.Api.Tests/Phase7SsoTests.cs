using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PublishingTracker.Api.Endpoints;
using PublishingTracker.Api.Sso;
using PublishingTracker.Application.Auth.Queries;
using PublishingTracker.Application.Auth.Sso;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Application.Interfaces;
using PublishingTracker.Domain.Entities;
using PublishingTracker.Infrastructure.Authentication;
using PublishingTracker.Infrastructure.Persistence;
using Xunit;

namespace PublishingTracker.Api.Tests;

// ── FederatedLoginCommand ─────────────────────────────────────────────

public sealed class FederatedLoginCommandTests : IDisposable
{
    private const string Issuer = "https://accounts.google.com";
    private static readonly FederatedLoginPolicy Trusted = new(AllowEmailLinking: true, AllowSignup: true);
    private static readonly FederatedLoginPolicy Untrusted = new(AllowEmailLinking: false, AllowSignup: true);

    private readonly PublishingTrackerDbContext _context;
    private readonly FederatedLoginCommandHandler _handler;

    public FederatedLoginCommandTests()
    {
        var options = new DbContextOptionsBuilder<PublishingTrackerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _context = new PublishingTrackerDbContext(options);

        var tokens = new Mock<ITokenService>();
        tokens.Setup(t => t.CreateToken(It.IsAny<User>())).Returns<User>(u => $"jwt-for-{u.Email}");
        _handler = new FederatedLoginCommandHandler(_context, new QueryExecutor(), tokens.Object, NullLogger<FederatedLoginCommandHandler>.Instance);
    }

    public void Dispose()
    {
        _context.Database.EnsureDeleted();
        _context.Dispose();
    }

    private static ExternalIdentity Identity(string sub = "sub-1", string? email = "jane@example.com", bool verified = true) =>
        new(Issuer, sub, email, verified, "Jane", "Doe");

    private Task<PublishingTracker.Domain.Result<AuthResponse>> Send(ExternalIdentity identity, FederatedLoginPolicy policy) =>
        _handler.Handle(new FederatedLoginCommand("google", identity, policy), CancellationToken.None);

    private async Task<User> SeedPasswordUser(string email, string role = "User")
    {
        var user = User.Create(email, "hash", "Existing", "User", role);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    private async Task<User> SeedSsoOnlyUser(string email, string role = "User")
    {
        var user = User.CreateExternal(email, "Existing", "User", role);
        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    [Fact]
    public async Task NewIdentity_CreatesSsoOnlyUserAndLink()
    {
        await SeedPasswordUser("someone-else@example.com");

        var result = await Send(Identity(), Untrusted);

        Assert.True(result.IsSuccess);
        Assert.Equal("jwt-for-jane@example.com", result.Value!.Token);
        var user = await _context.Users.Include(u => u.ExternalLogins).SingleAsync(u => u.Email == "jane@example.com");
        Assert.False(user.HasPassword);
        Assert.Equal("User", user.Role);
        Assert.Equal("Jane", user.FirstName);
        var link = Assert.Single(user.ExternalLogins);
        Assert.Equal((Issuer, "sub-1", "google"), (link.Issuer, link.Subject, link.Provider));
    }

    [Fact]
    public async Task FirstUserEver_BecomesAdmin()
    {
        var result = await Send(Identity(), Untrusted);

        Assert.True(result.IsSuccess);
        Assert.Equal("Admin", (await _context.Users.SingleAsync()).Role);
    }

    [Fact]
    public async Task ExistingLink_SignsInSameUser_EvenIfEmailChanged()
    {
        await Send(Identity(email: "jane@example.com"), Untrusted);

        var result = await Send(Identity(email: "jane.new@example.com"), Untrusted);

        Assert.True(result.IsSuccess);
        Assert.Equal("jane@example.com", result.Value!.Email);
        Assert.Equal(1, await _context.Users.CountAsync());
        Assert.Equal(1, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task VerifiedEmail_WithLinkingAllowed_PasswordAccount_IsRefused()
    {
        var existing = await SeedPasswordUser("jane@example.com");

        var result = await Send(Identity(verified: true), Trusted);

        Assert.False(result.IsSuccess);
        Assert.Equal(FederatedLoginErrors.EmailInUse, result.ErrorMessage);
        Assert.Equal(0, await _context.UserExternalLogins.CountAsync());
        Assert.Equal(1, await _context.Users.CountAsync());
        Assert.Null((await _context.Users.SingleAsync()).ExternalLogins.SingleOrDefault());
        Assert.Equal(existing.Id, (await _context.Users.SingleAsync()).Id);
    }

    [Fact]
    public async Task VerifiedEmail_WithLinkingAllowed_SsoOnlyAccount_Links()
    {
        var existing = await SeedSsoOnlyUser("jane@example.com");

        var result = await Send(Identity(verified: true), Trusted);

        Assert.True(result.IsSuccess);
        var link = await _context.UserExternalLogins.SingleAsync();
        Assert.Equal(existing.Id, link.UserId);
        Assert.Equal(1, await _context.Users.CountAsync());
    }

    [Fact]
    public async Task PreHijack_AttackerPasswordAccount_IsNotLinked()
    {
        // Attacker pre-registers a password account at the victim's email before the victim
        // ever signs in with Google. Even with linking allowed and a verified email, the
        // victim's SSO sign-in must never be merged into the attacker's account.
        var attackerAccount = await SeedPasswordUser("victim@example.com");

        var result = await Send(Identity(email: "victim@example.com", verified: true), Trusted);

        Assert.False(result.IsSuccess);
        Assert.Equal(FederatedLoginErrors.EmailInUse, result.ErrorMessage);
        Assert.Equal(0, await _context.UserExternalLogins.CountAsync());
        Assert.Equal(1, await _context.Users.CountAsync());
        Assert.Equal(attackerAccount.Id, (await _context.Users.SingleAsync()).Id);
    }

    [Fact]
    public async Task EmailMatch_IsCaseInsensitive()
    {
        var existing = await SeedSsoOnlyUser("jane@example.com");

        var result = await Send(Identity(email: "Jane@Example.com", verified: true), Trusted);

        Assert.True(result.IsSuccess);
        var link = await _context.UserExternalLogins.SingleAsync();
        Assert.Equal(existing.Id, link.UserId);
    }

    [Fact]
    public async Task DuplicateEmails_AreRefused()
    {
        // Two existing users sharing the same normalized email is a pre-existing data problem
        // (the unique index now prevents new instances of it); linking must refuse rather than
        // guess which one to join.
        _context.Users.Add(User.Create("jane@example.com", "hash", "First", "User", "User"));
        _context.Users.Add(User.CreateExternal("jane@example.com", "Second", "User", "User"));
        await _context.SaveChangesAsync();

        var result = await Send(Identity(verified: true), Trusted);

        Assert.False(result.IsSuccess);
        Assert.Equal(FederatedLoginErrors.EmailInUse, result.ErrorMessage);
        Assert.Equal(0, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task NewSsoUser_EmailIsStoredNormalised()
    {
        var result = await Send(Identity(email: "  Jane@Example.COM  "), Untrusted);

        Assert.True(result.IsSuccess);
        var user = await _context.Users.SingleAsync();
        Assert.Equal("jane@example.com", user.Email);
    }

    [Theory]
    [InlineData(true, false)]   // linking allowed but email unverified
    [InlineData(false, true)]   // verified but provider not trusted for linking
    public async Task EmailCollision_WithoutTrust_IsRefused(bool allowLinking, bool verified)
    {
        await SeedPasswordUser("jane@example.com");

        var result = await Send(Identity(verified: verified), new FederatedLoginPolicy(allowLinking, AllowSignup: true));

        Assert.False(result.IsSuccess);
        Assert.Equal(FederatedLoginErrors.EmailInUse, result.ErrorMessage);
        Assert.Equal(0, await _context.UserExternalLogins.CountAsync());
    }

    [Fact]
    public async Task MissingEmail_IsRefused()
    {
        var result = await Send(Identity(email: null), Trusted);

        Assert.False(result.IsSuccess);
        Assert.Equal(FederatedLoginErrors.EmailMissing, result.ErrorMessage);
    }

    [Fact]
    public async Task SignupDisabled_RefusesUnknownIdentity()
    {
        var result = await Send(Identity(), new FederatedLoginPolicy(AllowEmailLinking: true, AllowSignup: false));

        Assert.False(result.IsSuccess);
        Assert.Equal(FederatedLoginErrors.SignupDisabled, result.ErrorMessage);
        Assert.Equal(0, await _context.Users.CountAsync());
    }

    [Theory]
    [InlineData("", "sub")]
    [InlineData("https://issuer", "")]
    public async Task MissingIssuerOrSubject_IsRefused(string issuer, string subject)
    {
        var result = await Send(new ExternalIdentity(issuer, subject, "jane@example.com", true, null, null), Trusted);

        Assert.False(result.IsSuccess);
        Assert.Equal(FederatedLoginErrors.InvalidIdentity, result.ErrorMessage);
    }

    [Fact]
    public async Task PasswordLogin_ForSsoOnlyUser_FailsWithoutThrowing()
    {
        await Send(Identity(), Untrusted);
        var login = new LoginUserQueryHandler(_context, new QueryExecutor(), Mock.Of<ITokenService>());

        var result = await login.Handle(new LoginUserQuery("jane@example.com", "anything"), CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("Invalid email or password.", result.ErrorMessage);
    }
}

// ── InMemorySsoCodeStore ──────────────────────────────────────────────

public sealed class InMemorySsoCodeStoreTests
{
    private sealed class ManualTimeProvider : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly AuthResponse Response = new() { Token = "t", Email = "e@example.com" };

    [Fact]
    public void Code_RedeemsOnce()
    {
        var store = new InMemorySsoCodeStore();
        var code = store.Issue(Response);

        Assert.True(store.TryRedeem(code, out var first));
        Assert.Same(Response, first);
        Assert.False(store.TryRedeem(code, out _));
    }

    [Fact]
    public void Code_IsUrlSafeAndUnique()
    {
        var store = new InMemorySsoCodeStore();
        var a = store.Issue(Response);
        var b = store.Issue(Response);

        Assert.NotEqual(a, b);
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a);
    }

    [Fact]
    public void ExpiredCode_IsRejected()
    {
        var clock = new ManualTimeProvider();
        var store = new InMemorySsoCodeStore(clock, TimeSpan.FromSeconds(60));
        var code = store.Issue(Response);

        clock.Now += TimeSpan.FromSeconds(61);

        Assert.False(store.TryRedeem(code, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("unknown")]
    public void UnknownCode_IsRejected(string code) =>
        Assert.False(new InMemorySsoCodeStore().TryRedeem(code, out _));
}

// ── SsoOptions validation & claim mapping ─────────────────────────────

public sealed class SsoOptionsTests
{
    private static SsoOptions WithProvider(string key, string? callback = "https://ui.example.com/auth/sso/callback", string authority = "https://accounts.google.com") => new()
    {
        FrontendCallbackUrl = callback,
        Providers = { [key] = new SsoProviderOptions { Authority = authority, ClientId = "id", ClientSecret = "secret" } }
    };

    [Fact]
    public void NoProviders_IsValid() => Assert.Empty(new SsoOptions().Validate(isDevelopmentOrTesting: false));

    [Fact]
    public void ConfiguredProvider_IsValid() => Assert.Empty(WithProvider("google").Validate(false));

    [Theory]
    [InlineData("Google!")]
    [InlineData("a-key-that-is-definitely-longer-than-32-chars")]
    public void InvalidProviderKey_IsRejected(string key) => Assert.NotEmpty(WithProvider(key).Validate(false));

    [Fact]
    public void MissingCallback_IsRejected() => Assert.NotEmpty(WithProvider("google", callback: null).Validate(true));

    [Fact]
    public void HttpCallback_AllowedOnlyInDevelopment()
    {
        var options = WithProvider("google", callback: "http://localhost:5173/auth/sso/callback");
        Assert.Empty(options.Validate(isDevelopmentOrTesting: true));
        Assert.NotEmpty(options.Validate(isDevelopmentOrTesting: false));
    }

    [Fact]
    public void HttpAuthority_IsRejected() =>
        Assert.NotEmpty(WithProvider("google", authority: "http://accounts.google.com").Validate(true));

    [Fact]
    public void PartialProvider_IsRejected()
    {
        var options = new SsoOptions { Providers = { ["google"] = new SsoProviderOptions { ClientId = "id" } } };
        Assert.NotEmpty(options.Validate(true));
    }

    [Fact]
    public void EmptyProvider_IsDisabledNotInvalid()
    {
        var options = new SsoOptions { Providers = { ["google"] = new SsoProviderOptions { DisplayName = "Google" } } };
        Assert.Empty(options.Validate(false));
        Assert.Empty(options.EnabledProviders);
    }

    [Fact]
    public void ShippedAppSettings_GoogleEmailLinking_IsDisabled()
    {
        var json = System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var providers = doc.RootElement.GetProperty("Sso").GetProperty("Providers");

        foreach (var key in new[] { "google", "microsoft" })
            Assert.False(providers.GetProperty(key).GetProperty("AllowEmailLinking").GetBoolean());
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public void ClaimMapping_ReadsOidcClaims(string? emailVerified, bool expected)
    {
        var claims = new List<Claim>
        {
            new("sub", "abc", ClaimValueTypes.String, "https://accounts.google.com"),
            new("iss", "https://accounts.google.com"),
            new("email", "jane@example.com"),
            new("given_name", "Jane"),
            new("family_name", "Doe")
        };
        if (emailVerified is not null)
            claims.Add(new Claim("email_verified", emailVerified));

        var identity = SsoEndpoints.ToExternalIdentity(new ClaimsPrincipal(new ClaimsIdentity(claims, "test")));

        Assert.Equal("https://accounts.google.com", identity.Issuer);
        Assert.Equal("abc", identity.Subject);
        Assert.Equal("jane@example.com", identity.Email);
        Assert.Equal(expected, identity.EmailVerified);
        Assert.Equal(("Jane", "Doe"), (identity.GivenName, identity.FamilyName));
    }
}

// ── Endpoint integration ──────────────────────────────────────────────

public sealed class SsoTestWebAppFactory : TestWebAppFactory
{
    public const string CallbackUrl = "http://localhost:5173/auth/sso/callback";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Sso:FrontendCallbackUrl", CallbackUrl);
        builder.UseSetting("Sso:Providers:google:DisplayName", "Google");
        builder.UseSetting("Sso:Providers:google:Authority", "https://accounts.google.com");
        builder.UseSetting("Sso:Providers:google:ClientId", "test-client");
        builder.UseSetting("Sso:Providers:google:ClientSecret", "test-secret");
    }
}

public sealed class SsoEndpointsWithoutProvidersTests : IClassFixture<TestWebAppFactory>
{
    private readonly TestWebAppFactory _factory;

    public SsoEndpointsWithoutProvidersTests(TestWebAppFactory factory) => _factory = factory;

    [Fact]
    public async Task Providers_IsEmpty()
    {
        var providers = await _factory.CreateClient().GetFromJsonAsync<List<SsoProviderDto>>("/api/auth/sso/providers");
        Assert.NotNull(providers);
        Assert.Empty(providers);
    }

    [Fact]
    public async Task Login_UnknownProvider_Returns404()
    {
        var response = await _factory.CreateClient().GetAsync("/api/auth/sso/google/login");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

public sealed class SsoEndpointsTests : IClassFixture<SsoTestWebAppFactory>
{
    private readonly SsoTestWebAppFactory _factory;

    public SsoEndpointsTests(SsoTestWebAppFactory factory) => _factory = factory;

    private HttpClient NoRedirectClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [Fact]
    public async Task Providers_ListsConfiguredProvider()
    {
        var providers = await _factory.CreateClient().GetFromJsonAsync<List<SsoProviderDto>>("/api/auth/sso/providers");
        var provider = Assert.Single(providers!);
        Assert.Equal(("google", "Google"), (provider.Name, provider.DisplayName));
    }

    [Fact]
    public async Task Login_UnknownProvider_Returns404()
    {
        var response = await NoRedirectClient().GetAsync("/api/auth/sso/nope/login");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Complete_WithoutExternalCookie_RedirectsWithError()
    {
        var response = await NoRedirectClient().GetAsync("/api/auth/sso/google/complete");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"{SsoTestWebAppFactory.CallbackUrl}?error=sso_failed", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Exchange_UnknownCode_Returns400()
    {
        var response = await _factory.CreateClient().PostAsJsonAsync("/api/auth/sso/exchange", new SsoExchangeRequest("bogus"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Exchange_ValidCode_ReturnsWorkingJwt_AndCannotBeReplayed()
    {
        string code;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<PublishingTrackerDbContext>();
            var user = await db.Users.FirstOrDefaultAsync(u => u.Email == "sso-exchange@example.com");
            if (user is null)
            {
                user = User.CreateExternal("sso-exchange@example.com", "Sso", "User");
                var tenant = Tenant.Create("sso-exchange@example.com's Workspace");
                user.AssignTenant(tenant);
                db.Tenants.Add(tenant);
                db.Users.Add(user);
                await db.SaveChangesAsync();
            }

            var token = scope.ServiceProvider.GetRequiredService<ITokenService>().CreateToken(user);
            code = scope.ServiceProvider.GetRequiredService<ISsoCodeStore>()
                .Issue(new AuthResponse { Token = token, Email = user.Email, FirstName = user.FirstName, LastName = user.LastName });
        }

        var client = _factory.CreateClient();
        var exchange = await client.PostAsJsonAsync("/api/auth/sso/exchange", new SsoExchangeRequest(code));
        Assert.Equal(HttpStatusCode.OK, exchange.StatusCode);
        var auth = await exchange.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.Equal("sso-exchange@example.com", auth!.Email);

        var authed = _factory.CreateClient();
        authed.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);
        var me = await authed.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var replay = await client.PostAsJsonAsync("/api/auth/sso/exchange", new SsoExchangeRequest(code));
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
    }
}
