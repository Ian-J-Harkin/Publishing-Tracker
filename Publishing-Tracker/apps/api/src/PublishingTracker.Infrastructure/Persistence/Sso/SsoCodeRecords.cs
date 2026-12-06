namespace PublishingTracker.Infrastructure.Persistence.Sso;

/// <summary>
/// Backing row for <see cref="DbSsoCodeStore"/> (Step 7.4, shared code store). Infrastructure-only;
/// not a domain entity and not exposed through <c>IApplicationDbContext</c>.
/// </summary>
public class SsoLoginCodeRecord
{
    public string Code { get; set; } = string.Empty;
    public string ResponseJson { get; set; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>Backing row for <see cref="DbSsoLinkIntentStore"/> (Step 7.4, shared code store).</summary>
public class SsoLinkIntentCodeRecord
{
    public string Code { get; set; } = string.Empty;
    public int UserId { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}
