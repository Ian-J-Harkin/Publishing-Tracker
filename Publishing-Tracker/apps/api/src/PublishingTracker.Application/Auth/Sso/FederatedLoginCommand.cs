using MediatR;
using Microsoft.Extensions.Logging;
using PublishingTracker.Application.Common.Dtos;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Application.Interfaces;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.Auth.Sso;

/// <summary>Claims taken from a validated OpenID Connect ID token.</summary>
public sealed record ExternalIdentity(
    string Issuer,
    string Subject,
    string? Email,
    bool EmailVerified,
    string? GivenName,
    string? FamilyName);

/// <summary>Per-provider linking policy, supplied from configuration by the API layer.</summary>
public sealed record FederatedLoginPolicy(bool AllowEmailLinking, bool AllowSignup);

/// <summary>Machine-readable failure codes, surfaced to the UI as <c>?error=</c>.</summary>
public static class FederatedLoginErrors
{
    public const string EmailMissing = "email_missing";
    public const string EmailInUse = "email_in_use";
    public const string SignupDisabled = "signup_disabled";
    public const string InvalidIdentity = "sso_failed";
}

public sealed record FederatedLoginCommand(string Provider, ExternalIdentity Identity, FederatedLoginPolicy Policy)
    : IRequest<Result<AuthResponse>>;

public sealed class FederatedLoginCommandHandler : IRequestHandler<FederatedLoginCommand, Result<AuthResponse>>
{
    private readonly IApplicationDbContext _context;
    private readonly IQueryExecutor _queries;
    private readonly ITokenService _tokenService;
    private readonly ILogger<FederatedLoginCommandHandler> _logger;

    public FederatedLoginCommandHandler(
        IApplicationDbContext context, IQueryExecutor queries, ITokenService tokenService, ILogger<FederatedLoginCommandHandler> logger)
    {
        _context = context;
        _queries = queries;
        _tokenService = tokenService;
        _logger = logger;
    }

    public async Task<Result<AuthResponse>> Handle(FederatedLoginCommand request, CancellationToken cancellationToken)
    {
        var identity = request.Identity;
        if (string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return Result<AuthResponse>.Failure(FederatedLoginErrors.InvalidIdentity);

        // 1. Existing link: (iss, sub) is the identity key.
        var link = await _queries.FirstOrDefaultAsync(
            _context.UserExternalLogins.Where(l => l.Issuer == identity.Issuer && l.Subject == identity.Subject),
            cancellationToken);
        if (link is not null)
        {
            var linkedUser = await _queries.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == link.UserId), cancellationToken);
            if (linkedUser is null)
                return Result<AuthResponse>.Failure(FederatedLoginErrors.InvalidIdentity);

            link.RecordLogin();
            await _context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation(
                "SSO audit: sign-in via existing link. Event={Event} UserId={UserId} Provider={Provider} Issuer={Issuer}",
                "SsoSignIn", linkedUser.Id, request.Provider, identity.Issuer);
            return Result<AuthResponse>.Success(BuildResponse(linkedUser));
        }

        var email = identity.Email?.Trim();
        if (string.IsNullOrWhiteSpace(email))
            return Result<AuthResponse>.Failure(FederatedLoginErrors.EmailMissing);

        var existingUser = await _queries.FirstOrDefaultAsync(_context.Users.Where(u => u.Email == email), cancellationToken);
        if (existingUser is not null)
        {
            // 2. Link by email only when the provider is trusted for it AND asserts the email is verified.
            if (!request.Policy.AllowEmailLinking || !identity.EmailVerified)
                return Result<AuthResponse>.Failure(FederatedLoginErrors.EmailInUse);

            _context.Add(UserExternalLogin.Create(existingUser, request.Provider, identity.Issuer, identity.Subject, email));
            await _context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation(
                "SSO audit: account linked by verified email. Event={Event} UserId={UserId} Provider={Provider} Issuer={Issuer}",
                "SsoAccountLinkedByEmail", existingUser.Id, request.Provider, identity.Issuer);
            return Result<AuthResponse>.Success(BuildResponse(existingUser));
        }

        // 4. New user.
        if (!request.Policy.AllowSignup)
            return Result<AuthResponse>.Failure(FederatedLoginErrors.SignupDisabled);

        var isFirstUser = !await _queries.AnyAsync(_context.Users, cancellationToken);
        var firstName = string.IsNullOrWhiteSpace(identity.GivenName) ? email.Split('@')[0] : identity.GivenName.Trim();
        var lastName = identity.FamilyName?.Trim() ?? string.Empty;

        var user = User.CreateExternal(email, firstName, lastName, isFirstUser ? "Admin" : "User");
        _context.Add(user);
        _context.Add(UserExternalLogin.Create(user, request.Provider, identity.Issuer, identity.Subject, email));
        await _context.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "SSO audit: new account sign-up. Event={Event} UserId={UserId} Provider={Provider} Issuer={Issuer} Role={Role}",
            "SsoSignUp", user.Id, request.Provider, identity.Issuer, user.Role);
        return Result<AuthResponse>.Success(BuildResponse(user));
    }

    private AuthResponse BuildResponse(User user) => new()
    {
        Token = _tokenService.CreateToken(user),
        Email = user.Email,
        FirstName = user.FirstName,
        LastName = user.LastName
    };
}
