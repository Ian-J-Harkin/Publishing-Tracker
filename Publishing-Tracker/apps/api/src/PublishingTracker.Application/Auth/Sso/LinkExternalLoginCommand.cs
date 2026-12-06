using MediatR;
using Microsoft.Extensions.Logging;
using PublishingTracker.Application.Common.Interfaces;
using PublishingTracker.Domain;
using PublishingTracker.Domain.Entities;

namespace PublishingTracker.Application.Auth.Sso;

/// <summary>Links an external identity to an already signed-in user (Step 7.3, profile page).</summary>
public sealed record LinkExternalLoginCommand(int UserId, string Provider, ExternalIdentity Identity)
    : IRequest<Result>;

public static class LinkExternalLoginErrors
{
    public const string InvalidIdentity = "sso_failed";
    public const string LinkedElsewhere = "linked_elsewhere";
}

public sealed class LinkExternalLoginCommandHandler : IRequestHandler<LinkExternalLoginCommand, Result>
{
    private readonly IApplicationDbContext _context;
    private readonly IQueryExecutor _queries;
    private readonly ILogger<LinkExternalLoginCommandHandler> _logger;

    public LinkExternalLoginCommandHandler(
        IApplicationDbContext context, IQueryExecutor queries, ILogger<LinkExternalLoginCommandHandler> logger)
    {
        _context = context;
        _queries = queries;
        _logger = logger;
    }

    public async Task<Result> Handle(LinkExternalLoginCommand request, CancellationToken cancellationToken)
    {
        var identity = request.Identity;
        if (string.IsNullOrWhiteSpace(identity.Issuer) || string.IsNullOrWhiteSpace(identity.Subject))
            return Result.Failure(LinkExternalLoginErrors.InvalidIdentity);

        var user = await _queries.FirstOrDefaultAsync(_context.Users.Where(u => u.Id == request.UserId), cancellationToken);
        if (user is null)
            return Result.Failure(LinkExternalLoginErrors.InvalidIdentity);

        var existingLink = await _queries.FirstOrDefaultAsync(
            _context.UserExternalLogins.Where(l => l.Issuer == identity.Issuer && l.Subject == identity.Subject),
            cancellationToken);

        if (existingLink is not null)
        {
            // Already linked to this same account: treat as a no-op success, not an error.
            if (existingLink.UserId == request.UserId)
            {
                existingLink.RecordLogin();
                await _context.SaveChangesAsync(cancellationToken);
                return Result.Success();
            }

            // Linked to a different account: refuse rather than silently moving the link.
            return Result.Failure(LinkExternalLoginErrors.LinkedElsewhere);
        }

        _context.Add(UserExternalLogin.Create(user, request.Provider, identity.Issuer, identity.Subject, EmailNormalizer.Normalize(identity.Email)));
        await _context.SaveChangesAsync(cancellationToken);
        _logger.LogInformation(
            "SSO audit: provider linked from profile page. Event={Event} UserId={UserId} Provider={Provider} Issuer={Issuer}",
            "SsoProfileLink", request.UserId, request.Provider, identity.Issuer);
        return Result.Success();
    }
}
